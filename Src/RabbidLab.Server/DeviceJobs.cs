using System.Collections.Concurrent;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>runs things on computers. A job waits until the client asks for work, goes out once, and the client reports back</summary>
public sealed class DeviceJobs(DataFolder folder, TimeProvider clock, ClientCommands commands)
{
    public const string Script = "script";
    public const string Restart = "restart";
    public const string Updates = "updates";
    public const string Workflow = "workflow";
    public const string Printer = "printer";
    public const string Check = "check";
    public const string Lock = "lock";
    public const string SignOut = "signout";
    public const string Shutdown = "shutdown";
    public const string Message = "message";
    public const string Client = "client";
    public const string GpUpdate = "gpupdate";
    public const string Install = "install";

    /// <summary>from Automation, counted apart so a job every 5 minutes doesn't push out what people ran</summary>
    public const string ByJob = "job";

    public const string Waiting = "waiting";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Refused = "refused";
    public const string NoAnswer = "noanswer";
    public const string Cancelled = "cancelled";
    public const string Expired = "expired";

    public static bool IsOpen(string state) => state is Waiting or Running;

    public static bool HasFailed(string state) => state is Failed or Refused or NoAnswer;

    /// <summary>each computer's own secret goes here, whoever reads the job only sees this</summary>
    public const string SecretMark = "%RABBIDLAB-SECRET%";

    /// <summary>finished jobs to keep, of each of the two sorts</summary>
    public const int Keep = 200;
    public const int MaxOutput = 64 * 1024;

    private const int MaxProblem = 300;

    private const string NeverReported = "The computer started the job but never reported a result. "
        + "It may have restarted or lost its connection to the server.";

    /// <summary>extra time on top of the steps before we give up on an answer</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);

    private readonly string directory = Path.Combine(folder.Path, "Jobs");
    private readonly Lock gate = new();
    private readonly HashSet<string> waitingClients = [];

    // the output never changes after the answer, so one read is enough
    private readonly ConcurrentDictionary<(string Job, string Client), string> errorLines = new();

    // newest first
    private List<DeviceJob>? jobs;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>over on one computer, good or bad</summary>
    public event Action<DeviceJob, JobTarget>? Ended;

    /// <summary>newest first, nothing changes while you look</summary>
    public T Read<T>(Func<IReadOnlyList<DeviceJob>, T> read)
    {
        lock (gate)
        {
            return read(Loaded());
        }
    }

    public DeviceJob Add(NewDeviceJob wanted, IEnumerable<Client> computers)
    {
        var job = new DeviceJob
        {
            Id = Ids.New(),
            At = Now,
            By = wanted.By,
            Kind = wanted.Kind,
            Title = wanted.Title,
            Script = wanted.Script,
            Workflow = wanted.Workflow,
            Expires = Now + wanted.Life,
            Steps = [.. wanted.Steps],
            Targets = [.. computers.DistinctBy(client => client.Id).Select(client => new JobTarget
            {
                Client = client.Id,
                Computer = client.Computer,
                Secret = wanted.Secrets?.GetValueOrDefault(client.Id),
            })],
        };

        lock (gate)
        {
            Loaded().Insert(0, job);
            Save(job);
            DropOld(job.Kind == ByJob);
            CountWaiting();
        }

        foreach (var target in job.Targets)
        {
            commands.Ring(target.Client);
        }

        return job;
    }

    /// <summary>is there work for this computer</summary>
    public bool Waits(string client)
    {
        lock (gate)
        {
            Loaded();
            return waitingClients.Contains(client);
        }
    }

    /// <summary>everything waiting for this computer, oldest first, handed out once</summary>
    public IReadOnlyList<TakenJob> Take(string client)
    {
        List<(DeviceJob, JobTarget)> ended = [];
        List<TakenJob> taken = [];

        lock (gate)
        {
            foreach (var job in Loaded().AsEnumerable().Reverse())
            {
                var target = job.Targets.FirstOrDefault(target => target.Client == client && target.State == Waiting);
                if (target is null)
                {
                    continue;
                }

                if (job.Expires <= Now)
                {
                    End(target, Expired);
                    ended.Add((job, target));
                }
                else
                {
                    target.State = Running;
                    target.Sent = Now;
                    taken.Add(new TakenJob(job.Id, StepsFor(job, target)));
                }

                Save(job);
            }

            CountWaiting();
        }

        Announce(ended);
        return taken;
    }

    /// <summary>false when we never gave that computer this job</summary>
    public bool Finish(string client, JobReport report)
    {
        DeviceJob? job;
        JobTarget? target;

        lock (gate)
        {
            job = Loaded().FirstOrDefault(job => job.Id == report.Id);
            target = job?.Targets.FirstOrDefault(target => target.Client == client && target.State == Running);
            if (job is null || target is null)
            {
                return false;
            }

            var steps = (report.Steps ?? []).OfType<StepReport>().Take(job.Steps.Count).ToList();
            var isDone = steps.Count == job.Steps.Count && !steps.Exists(HasFailed);
            var state = isDone ? Done : Failed;
            if (report.Refused)
            {
                state = Refused;
            }

            target.Steps = [.. steps.Select(step => new StepOutcome
            {
                Exit = step.Exit,
                Seconds = Math.Max(0, step.Seconds),
                TimedOut = step.TimedOut,
            })];
            End(target, state, Cut(report.Problem, MaxProblem) ?? (state == Failed ? WhatFailed(job, steps) : null));

            SaveOutput(job.Id, client, steps);
            Save(job);
        }

        Announce([(job, target)]);
        return true;
    }

    /// <summary>what each step wrote, null when there's nothing</summary>
    public IReadOnlyList<string>? Output(string job, string client)
    {
        if (!IsId(job) || !IsId(client))
        {
            return null;
        }

        try
        {
            var path = OutputFile(job, client);
            return File.Exists(path) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(path), JsonStyle.Compact) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>one line on what went wrong, from the output if it wrote anything</summary>
    public string Wrong(string job, JobTarget target)
    {
        var failed = target.Steps.FindIndex(step => step.TimedOut || step.Exit != 0);
        var line = failed < 0
            ? ""
            : errorLines.GetOrAdd((job, target.Client), _ => LineOf(Output(job, target.Client)?.ElementAtOrDefault(failed)));
        return line.Length > 0 ? line : target.Problem ?? "It failed.";
    }

    /// <summary>the last line, or the one above PowerShell's "At line:1 char:1"</summary>
    public static string LineOf(string? output)
    {
        var lines = (output ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var place = Array.FindIndex(
            lines,
            line => line.StartsWith("At ", StringComparison.Ordinal) && line.Contains(" char:", StringComparison.Ordinal));
        return Cut(place > 0 ? lines[place - 1] : lines.LastOrDefault(), MaxProblem) ?? "";
    }

    /// <summary>too late for whoever already has it. Gives back how many it was called off for</summary>
    public int Cancel(string id, IReadOnlySet<string>? leaveAlone = null)
    {
        var ended = Close(job => job.Id == id, target => leaveAlone?.Contains(target.Client) != true, null);
        Announce(ended);
        return ended.Count;
    }

    /// <summary>the computer is gone, so is its work. Nobody gets told</summary>
    public void Forget(string client) =>
        Close(_ => true, target => target.Client == client, "The computer was removed from Devices.");

    public void Resolve(string id, string by) => Mark(id, job => job.Resolved = by);

    public void Retried(string id, string by) => Mark(id, job => job.Retried = by);

    /// <summary>gives up on whatever took too long</summary>
    public void Sweep()
    {
        List<(DeviceJob, JobTarget)> ended = [];

        lock (gate)
        {
            foreach (var job in Loaded())
            {
                var before = ended.Count;
                var longest = TimeSpan.FromMinutes(job.Steps.Sum(step => step.Minutes)) + Grace;

                foreach (var target in job.Targets)
                {
                    if (target.State == Waiting && job.Expires <= Now)
                    {
                        End(target, Expired);
                        ended.Add((job, target));
                    }
                    else if (target.State == Running && target.Sent + longest <= Now)
                    {
                        End(target, NoAnswer, NeverReported);
                        ended.Add((job, target));
                    }
                }

                if (ended.Count > before)
                {
                    Save(job);
                }
            }

            CountWaiting();
        }

        Announce(ended);
    }

    // outside the lock, whoever listens reads the jobs again
    private void Announce(List<(DeviceJob Job, JobTarget Target)> ended)
    {
        foreach (var (job, target) in ended)
        {
            Ended?.Invoke(job, target);
        }
    }

    private void End(JobTarget target, string state, string? problem = null)
    {
        target.State = state;
        target.Finished = Now;
        target.Problem = problem;
    }

    private static List<JobStep> StepsFor(DeviceJob job, JobTarget target)
    {
        if (target.Secret is null)
        {
            return job.Steps;
        }

        return [.. job.Steps.Select(step =>
        {
            var own = step.Copy();
            own.Text = step.Text.Replace(SecretMark, target.Secret);
            return own;
        })];
    }

    private static bool HasFailed(StepReport step) => step.TimedOut || step.Exit != 0;

    private static string WhatFailed(DeviceJob job, List<StepReport> steps)
    {
        var first = steps.FindIndex(HasFailed);
        if (first < 0)
        {
            return "The job stopped before all steps completed.";
        }

        var step = job.Steps[first];
        var problem = steps[first].TimedOut
            ? $"{step.Title} timed out after {step.Minutes} minutes."
            : $"{step.Title} failed with exit code {steps[first].Exit?.ToString() ?? "unknown"}.";

        var others = steps.Count(HasFailed) - 1;
        return others switch
        {
            0 => problem,
            1 => $"{problem} 1 more step failed too.",
            _ => $"{problem} {others} more steps failed too.",
        };
    }

    private void Mark(string id, Action<DeviceJob> change)
    {
        lock (gate)
        {
            if (Loaded().FirstOrDefault(job => job.Id == id) is { } job)
            {
                change(job);
                Save(job);
            }
        }
    }

    private List<(DeviceJob, JobTarget)> Close(Func<DeviceJob, bool> isJob, Func<JobTarget, bool> isTarget, string? problem)
    {
        List<(DeviceJob, JobTarget)> closed = [];

        lock (gate)
        {
            foreach (var job in Loaded().Where(isJob))
            {
                var targets = job.Targets.Where(target => target.State == Waiting && isTarget(target)).ToList();
                if (targets.Count == 0)
                {
                    continue;
                }

                foreach (var target in targets)
                {
                    End(target, Cancelled, problem);
                    closed.Add((job, target));
                }

                Save(job);
            }

            CountWaiting();
        }

        return closed;
    }

    private List<DeviceJob> Loaded()
    {
        if (jobs is not null)
        {
            return jobs;
        }

        var files = Directory.Exists(directory) ? Directory.GetFiles(directory, "*.json") : [];
        jobs = [.. files.Select(ReadJob).OfType<DeviceJob>().OrderByDescending(job => job.At)];
        CountWaiting();
        return jobs;
    }

    private static DeviceJob? ReadJob(string path)
    {
        try
        {
            var job = JsonSerializer.Deserialize<DeviceJob>(File.ReadAllBytes(path), JsonStyle.Compact);
            return job is { Id.Length: > 0 } ? job : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // one broken file, the rest still counts
            return null;
        }
    }

    private void CountWaiting()
    {
        waitingClients.Clear();
        foreach (var job in Loaded().Where(job => job.Expires > Now))
        {
            waitingClients.UnionWith(job.Targets.Where(target => target.State == Waiting).Select(target => target.Client));
        }
    }

    // not the ones still going, a computer that's off would never get its job
    private void DropOld(bool fromAutomation)
    {
        var old = Loaded()
            .Where(job => (job.Kind == ByJob) == fromAutomation)
            .Skip(Keep)
            .Where(job => !job.Targets.Exists(target => IsOpen(target.State)))
            .ToList();

        foreach (var job in old)
        {
            Loaded().Remove(job);
            Erase(job);
        }
    }

    private void Save(DeviceJob job)
    {
        foreach (var target in job.Targets.Where(target => target.State != Waiting))
        {
            target.Secret = null;
        }

        Directory.CreateDirectory(directory);
        var path = JobFile(job.Id);
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(job, JsonStyle.Compact));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private void SaveOutput(string job, string client, List<StepReport> steps)
    {
        Directory.CreateDirectory(directory);
        var output = steps.Select(step => Cut(step.Output, MaxOutput) ?? "").ToList();
        File.WriteAllBytes(OutputFile(job, client), JsonSerializer.SerializeToUtf8Bytes(output, JsonStyle.Compact));
    }

    private void Erase(DeviceJob job)
    {
        foreach (var target in job.Targets)
        {
            errorLines.TryRemove((job.Id, target.Client), out _);
        }

        try
        {
            File.Delete(JobFile(job.Id));
            foreach (var target in job.Targets)
            {
                File.Delete(OutputFile(job.Id, target.Client));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // stays on disk, no harm done
        }
    }

    // goes into a file name, and it comes from a browser
    private static bool IsId(string id) => id.Length is > 0 and <= 64 && id.All(char.IsAsciiLetterOrDigit);

    private string JobFile(string job) => Path.Combine(directory, job + ".json");

    private string OutputFile(string job, string client) => Path.Combine(directory, $"{job}-{client}.out");

    // the middle goes, the error is mostly at the end
    private static string? Cut(string? text, int longest)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= longest)
        {
            return string.IsNullOrEmpty(text) ? null : text;
        }

        var start = text[..(longest / 4)];
        var end = text[^(longest - longest / 4)..];
        return $"{start}\r\n\r\n[... output truncated ...]\r\n\r\n{end}";
    }
}
