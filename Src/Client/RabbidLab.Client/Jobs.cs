using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>scripts and actions from the server. They run as SYSTEM one after another, and Group Policy can turn them off</summary>
internal static class Jobs
{
    private const int LongestStep = 240;
    private const int MostReportTries = 20;
    private static readonly object Gate = new();
    private static readonly Queue<TakenJob> Waiting = new();
    private static bool isWorking;

    /// <summary>if a job runs or waits, an update would stop the service underneath it</summary>
    public static bool Busy
    {
        get
        {
            lock (Gate)
            {
                return isWorking;
            }
        }
    }

    /// <summary>deletes scripts a crash or a power cut left behind. Only when the service starts, nothing runs then</summary>
    public static void Sweep()
    {
        try
        {
            foreach (var file in Directory.GetFiles(Folder.Jobs))
            {
                Delete(file);
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // no folder, nothing to delete
        }
    }

    /// <summary>takes the jobs that wait for this computer and starts on them. False when the server had no answer</summary>
    public static async Task<bool> Take(ServerApi api, string key, CancellationToken stop)
    {
        var (_, answer) = await api.Post<JobsAnswer>("api/clients/jobs/take", new Nothing(), key, stop).ConfigureAwait(false);
        if (answer?.Jobs is null)
        {
            return false;
        }

        lock (Gate)
        {
            foreach (var job in answer.Jobs)
            {
                Waiting.Enqueue(job);
            }

            if (isWorking || Waiting.Count == 0)
            {
                return true;
            }

            isWorking = true;
        }

        _ = Task.Run(() => Work(stop));
        return true;
    }

    private static async Task Work(CancellationToken stop)
    {
        while (Next(stop) is { } job)
        {
            var watch = Stopwatch.StartNew();
            var report = Run(job, stop);
            var isDone = report.Problem is null && report.Steps.TrueForAll(step => step.Exit == 0);
            Logbook.Job(isDone, watch.Elapsed.TotalSeconds);

            // whatever it changed should show in a minute, not tomorrow
            InventorySender.Soon();
            await Send(report, stop).ConfigureAwait(false);
        }
    }

    private static TakenJob? Next(CancellationToken stop)
    {
        lock (Gate)
        {
            if (Waiting.Count > 0 && !stop.IsCancellationRequested)
            {
                return Waiting.Dequeue();
            }

            isWorking = false;
            return null;
        }
    }

    private static JobReport Run(TakenJob job, CancellationToken stop)
    {
        var report = new JobReport { Id = job.Id };
        try
        {
            if (Settings.Read().Scripts)
            {
                RunSteps(job, report, stop);
            }
            else
            {
                report.Refused = true;
                report.Problem = $"Scripts and actions are disabled by Group Policy on {Machine.Name}.";
            }
        }
        catch (Exception e)
        {
            report.Problem = $"The client on {Machine.Name} could not run the job: {Errors.MessageOf(e)}.";
        }

        return report;
    }

    private static void RunSteps(TakenJob job, JobReport report, CancellationToken stop)
    {
        foreach (var step in job.Steps ?? new List<TakenStep>())
        {
            var result = RunStep($"{job.Id}-{report.Steps.Count + 1}", step, stop);
            report.Steps.Add(result);
            if (stop.IsCancellationRequested || (result.Exit != 0 && !step.GoOn))
            {
                return;
            }
        }
    }

    private static StepReport RunStep(string name, TakenStep step, CancellationToken stop)
    {
        var isPowerShell = step.Language == "powershell";
        if (!isPowerShell && step.Language != "cmd")
        {
            return new StepReport { Output = "This client version does not support this script type. Update the client." };
        }

        var output = new JobOutput();
        var report = new StepReport();
        var watch = Stopwatch.StartNew();
        var path = Path.Combine(Folder.Jobs, name + (isPowerShell ? ".ps1" : ".cmd"));
        try
        {
            // Windows PowerShell only reads UTF-8 when it starts with the mark
            Directory.CreateDirectory(Folder.Jobs);
            var encoding = isPowerShell ? new UTF8Encoding(encoderShouldEmitUTF8Identifier: true) : Encoding.Default;
            File.WriteAllText(path, step.Text ?? "", encoding);

            var script = new ScriptProcess
            {
                Program = isPowerShell ? WindowsTool.PowerShell : Path.Combine(WindowsTool.System32, "cmd.exe"),
                Arguments = isPowerShell
                    ? $"-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{path}\""
                    : $"/d /c \"\"{path}\"\"",
                Encoding = Encoding.GetEncoding((int) GetOEMCP()),
                Limit = TimeSpan.FromMinutes(Math.Min(Math.Max(step.Minutes, 1), LongestStep)),
                OnLine = output.Add,
            };
            script.Run(stop);
            if (script.WasStopped)
            {
                output.Add(stop.IsCancellationRequested
                    ? "[Stopped: the Rabbid Lab Client service is stopping.]"
                    : $"[Stopped: the script exceeded the {script.Limit.TotalMinutes:0}-minute time limit.]");
            }

            report.Exit = script.ExitCode;
            report.TimedOut = script.WasStopped;
        }
        catch (Exception e) when (Errors.IsNoAccess(e) || e is Win32Exception or InvalidOperationException)
        {
            output.Add($"[Could not start the script on {Machine.Name}: {e.Message.Trim()}]");
        }
        finally
        {
            Delete(path);
        }

        report.Output = output.ToString();
        report.Seconds = Math.Round(watch.Elapsed.TotalSeconds, 1);
        return report;
    }

    private static void Delete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // still open in what was stopped, the next start of the service gets it
        }
    }

    // for ten minutes, the server could be updating
    private static async Task Send(JobReport report, CancellationToken stop)
    {
        for (var attempt = 1; attempt <= MostReportTries && !stop.IsCancellationRequested; attempt++)
        {
            try
            {
                if (await IsSent(report, stop).ConfigureAwait(false))
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(30), stop).ConfigureAwait(false);
            }
            catch (TaskCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
        }
    }

    // true as well when there's nobody to send it to anymore
    private static async Task<bool> IsSent(JobReport report, CancellationToken stop)
    {
        try
        {
            var settings = Settings.Read();
            var identity = Identity.Load();
            if (settings.Server is null || identity is null)
            {
                return true;
            }

            using var api = new ServerApi(settings.Server, settings.Fingerprint, TimeSpan.FromSeconds(60));
            return await Post(api, report, identity.Key, stop).ConfigureAwait(false) < 500;
        }
        catch (Exception)
        {
            // nothing may get out of here, or no job ever runs again
            return false;
        }
    }

    // a server that finds it too large would never hear the job is over, so then it gets less of the output
    private static async Task<int> Post(ServerApi api, JobReport report, string key, CancellationToken stop)
    {
        const int least = 1000;
        var longest = report.Steps.Select(step => step.Output.Length).DefaultIfEmpty().Max();
        while (true)
        {
            var (code, _) = await api.Post<Nothing>("api/clients/jobs/done", report, key, stop).ConfigureAwait(false);
            if (code != HttpStatusCode.RequestEntityTooLarge || longest < least)
            {
                return (int) code;
            }

            longest /= 2;
            report.Steps.ForEach(step => step.Output = JobOutput.Shorten(step.Output, longest));
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();
}
