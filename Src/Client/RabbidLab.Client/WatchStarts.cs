using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>checks every program that starts, and once what's running already when the list changes</summary>
internal static class WatchStarts
{
    private const int MostWaiting = 4000;
    private const int LastSystemId = 4;

    // somebody ended it, and may do that again
    private static readonly TimeSpan AfterStopped = TimeSpan.FromSeconds(15);

    private static readonly AutoResetEvent Changed = new(false);
    private static readonly BlockingCollection<StartedProgram> Waiting = new(MostWaiting);

    public static void LookAgain() => Changed.Set();

    /// <summary>Windows only tells administrators and SYSTEM what starts</summary>
    public static void Listen(CancellationToken stop)
    {
        ProcessStarts? starts = null;
        var stamp = "";
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var now = Watch.Now;
                if (starts is not null && (starts.HaveStopped || !now.LooksAtStarts))
                {
                    if (starts.HaveStopped)
                    {
                        stop.WaitHandle.WaitOne(AfterStopped);
                    }

                    starts.Dispose();
                    starts = null;
                    stamp = "";
                    continue;
                }

                if (now.LooksAtStarts)
                {
                    starts ??= new ProcessStarts(started => Waiting.TryAdd(started), LookAgain);
                    if (stamp != now.Stamp)
                    {
                        stamp = now.Stamp;
                        AddRunning();
                    }
                }

                WaitHandle.WaitAny(new[] { stop.WaitHandle, Changed });
            }
        }
        finally
        {
            starts?.Dispose();
        }
    }

    public static void Check(CancellationToken stop)
    {
        foreach (var started in Waiting.GetConsumingEnumerable(stop))
        {
            try
            {
                Check(started);
            }
            catch (Exception e) when (e
                is Win32Exception
                or IOException
                or UnauthorizedAccessException
                or InvalidOperationException
                or ArgumentException)
            {
                // it's gone already or Windows won't say, the next one
            }
        }
    }

    private static void AddRunning()
    {
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                Waiting.TryAdd(new StartedProgram { Id = process.Id, Name = process.ProcessName + ".exe", WasRunning = true });
            }
        }
    }

    private static void Check(StartedProgram started)
    {
        var now = Watch.Now;
        if (!now.LooksAtStarts || started.Id <= LastSystemId || started.Id == Watch.OwnId)
        {
            return;
        }

        using var process = RunningProcess.Open(started.Id, toEnd: true);
        var path = process.Path;
        if (Watch.IsOwnProgram(path))
        {
            return;
        }

        var file = new WatchedFile(path is null ? started.Name : Path.GetFileName(path), path, now.Need);
        var command = now.NeedsCommands ? process.CommandLine : null;
        var shortCommand = WatchReports.ShortCommand(command);
        foreach (var program in now.AtStart)
        {
            if (file.Find(program, command) is not { } way || program.Allows(path ?? file.Name, () => file.Hash, shortCommand))
            {
                continue;
            }

            var report = new SeenReport
            {
                Program = program.Id,
                How = started.WasRunning ? SeenReport.Running : SeenReport.Started,
                Path = path ?? file.Name,
                Command = shortCommand,
                By = way.By,
                Value = way.Value,
            };
            Stop(program, process, file, report);
            if (!report.Ended && StartedAt(started.Id) is { } startedAt)
            {
                report.ProcessId = started.Id;
                report.StartedAt = startedAt;
            }

            report.User = process.Owner ?? AccountNames.Of(started.Sid);
            WatchReports.Add(report);

            // one program on the list is enough to say it
            return;
        }
    }

    // ends it first, the rest takes longer
    private static void Stop(WatchProgram program, RunningProcess process, WatchedFile file, SeenReport report)
    {
        if (program.End)
        {
            report.EndProblem = process.End(file.Name);
            report.Ended = report.EndProblem is null;
        }

        report.Blocked = program.Block && NetBlock.BySighting(program.Name);

        // now there's time to see if the file itself fits too, that says more than its command
        if (report.By == WatchWay.Command && file.Find(program) is { } byFile)
        {
            report.By = byFile.By;
            report.Value = byFile.Value;
        }

        report.Hash = file.Hash;
        report.FileBlocked = report.By != WatchWay.Command
            && !RunningProcess.IsNeeded(file.Name)
            && Watch.BlockFile(program, file);
    }

    private static string? StartedAt(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return Watch.StartedAt(process);
        }
        catch (ArgumentException)
        {
            // it's closed already
            return null;
        }
    }
}
