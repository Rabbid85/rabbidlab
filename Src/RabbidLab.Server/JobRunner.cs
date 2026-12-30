using System.Collections.Concurrent;

namespace RabbidLab.Server;

/// <summary>steps to run that aren't a saved job, like an Imaging setup or the jobs of a workflow</summary>
public sealed record StepsToRun(string Id, string Name, List<JobPart> Steps);

/// <summary>takes each run through its steps, one after the other</summary>
public sealed partial class JobRunner(
    Jobs jobs,
    JobHistory history,
    DeviceScripts scripts,
    DeviceApps apps,
    DeviceJobs devices,
    Clients clients,
    ClientCommands commands,
    NetworkScan network,
    Waker waker,
    ActivityLog log,
    TimeProvider clock,
    ILogger<JobRunner> logger,
    SoftwareGroups softwareGroups,
    SetupStore setups,
    Images images,
    Installs installs,
    BootMedia media)
{
    // state of a run, and of each step
    public const string Waiting = "waiting";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
    public const string Stopped = "stopped"; // runs only, someone stopped it

    // who started it when it wasn't a person
    public const string BySchedule = "Schedule";
    public const string ByRetry = "Try again";
    public const string ByWorkflow = "Workflow";

    /// <summary>a run is over for good, no retry coming</summary>
    public event Action<JobRun, string>? Ended;

    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    // the name the activity log gets for runs no person started
    private const string Scheduler = "Jobs";

    private readonly Lock moving = new();
    private readonly Lock ticking = new();
    private readonly ConcurrentDictionary<string, TimeSpan> timeToTake = new(); // by run
    private readonly SemaphoreSlim poke = new(0);

    private DateTime Utc => clock.GetUtcNow().UtcDateTime;

    private static bool ByPerson(string by) => by is not (BySchedule or ByRetry or ByWorkflow);

    private static bool IsWorkflow(string job) => job.StartsWith(Workflows.RunPrefix, StringComparison.Ordinal);

    public JobRun RunNow(Job job, string by) => Start(new NewRun(job, by));

    public JobRun RunSteps(StepsToRun wanted, IReadOnlyCollection<string> computers, string by)
    {
        var job = new Job
        {
            Id = wanted.Id,
            Name = wanted.Name,
            Steps = wanted.Steps,
            When = JobSchedule.Now,
        };
        return Start(new NewRun(job, by) { Only = computers });
    }

    /// <summary>run it again, on just these computers or on all it had</summary>
    public JobRun RunAgain(JobRun run, IReadOnlyCollection<string>? only, string by)
    {
        if (run.Again is not null)
        {
            run.Again = null;
            history.Save(run);
        }

        if (jobs.Find(run.Job) is { } job)
        {
            return Start(new NewRun(job, by) { Only = only });
        }

        return RunSteps(new StepsToRun(run.Job, run.Name ?? "Job", run.Parts), only ?? [.. run.Everyone()], by);
    }

    /// <summary>a newer run took over from this failed one</summary>
    public void Retried(JobRun run, string by)
    {
        run.Retried = by;
        run.Again = null;
        history.Save(run);
    }

    public void Resolve(JobRun run, string by)
    {
        run.Resolved = by;
        run.Again = null;
        history.Save(run);
    }

    /// <summary>stop a run, a computer already on a step finishes that one</summary>
    public string? Stop(string id, string by)
    {
        lock (moving)
        {
            if (history.Find(id) is not { State: Running } run)
            {
                return "This run has already finished.";
            }

            var going = installs.Of(run.Id).Where(Installs.Going).ToList();
            if (going.Find(install => install.State != Installs.Waiting) is { } busy)
            {
                return $"Windows is being installed on {busy.Computer}, so this run cannot be stopped.";
            }

            var device = run.At < run.Steps.Count ? run.Steps[run.At].Device : null;
            var notStarted = NotStarted(device);
            foreach (var step in run.Steps.Where(step => step.State is Waiting or Running))
            {
                step.End(Skipped, Utc, $"Stopped by {PersonName.Shown(by)}.");
            }

            run.State = Stopped;
            run.Finished = Utc;
            run.Problem = $"Stopped by {PersonName.Shown(by)}.";
            run.At = run.Steps.Count;
            run.OffOn = [.. run.OffOn.Union(notStarted)];
            run.Clients = [.. run.Clients.Except(notStarted)];
            Forget(run);
            history.Save(run);

            if (device is not null)
            {
                devices.Cancel(device);
            }

            foreach (var install in going)
            {
                installs.Leave(install.Id, "It was cancelled.");
            }

            return null;
        }
    }

    private List<string> NotStarted(string? device) =>
        [.. AnswersFor(device).Where(answer => answer.State == DeviceJobs.Waiting).Select(answer => answer.Client)];

    // a copy, the real one changes while we look
    private sealed record Answer(string Client, string Computer, string State, string? Problem, List<StepOutcome> Steps);

    private List<Answer> AnswersFor(string? device)
    {
        if (device is null)
        {
            return [];
        }

        return devices.Read(all => all.FirstOrDefault(sent => sent.Id == device)?.Targets
            .Select(target => new Answer(target.Client, target.Computer, target.State, target.Problem, [.. target.Steps]))
            .ToList()) ?? [];
    }

    private void Forget(JobRun run)
    {
        timeToTake.TryRemove(run.Id, out _);
        NoLongerHere(run);
    }

    /// <summary>one round, the worker does this every half minute</summary>
    public void Tick()
    {
        // two ticks at once would start the same job twice
        lock (ticking)
        {
            foreach (var quiet in installs.Sweep().Where(install => install.New))
            {
                var what = $"Could not install Windows on {quiet.Computer}";
                log.Record(quiet.By, null, "clients", "imaging.install", what, "failed", quiet.Problem, target: quiet.Computer);
            }

            MoveOnAll();
            StartDueJobs();
            RetryFailedRuns();
        }
    }

    /// <summary>wake the worker, something reported back</summary>
    public void Poke()
    {
        if (poke.CurrentCount == 0)
        {
            poke.Release();
        }
    }

    public Task<bool> Rest(TimeSpan most, CancellationToken stop) => poke.WaitAsync(most, stop);

    private void StartDueJobs()
    {
        var now = clock.GetLocalNow().DateTime;
        var since = JobSchedule.DueSince(clock);
        foreach (var job in jobs.All().Where(job => job.On && job.When != JobSchedule.Now))
        {
            if (JobSchedule.Due(job, now, since) is not { } due)
            {
                continue;
            }

            var slot = JobSchedule.Slot(due);
            if (job.LastSlot == slot)
            {
                continue;
            }

            if (job.Skips.Contains(slot))
            {
                jobs.Passed(job.Id, slot);
                continue;
            }

            if (job.Busy == Jobs.Skip && IsGoing(job))
            {
                jobs.Passed(job.Id, slot);
                RecordSkipped(job);
                continue;
            }

            jobs.Started(job.Id, slot);
            Start(new NewRun(job, BySchedule) { Due = due });
        }
    }

    private void RetryFailedRuns()
    {
        foreach (var failed in history.Open().Where(run => run.Again <= Utc))
        {
            failed.Again = null;
            history.Save(failed);

            if (jobs.Find(failed.Job) is not { On: true } job)
            {
                continue;
            }

            Start(new NewRun(job, ByRetry)
            {
                Try = failed.Try + 1,
                Only = failed.FailedOn.Count > 0 ? failed.FailedOn : null,
            });
            Retried(failed, ByRetry);
        }
    }

    // Only is just these computers, null is all of the job's
    private sealed record NewRun(Job Job, string By)
    {
        public DateTime? Due { get; init; }
        public int Try { get; init; }
        public IReadOnlyCollection<string>? Only { get; init; }
    }

    private JobRun Start(NewRun wanted)
    {
        var job = wanted.Job;
        var usesComputers = Jobs.UsesComputers(job);
        List<Client> computers = usesComputers
            ? [.. jobs.Targets(job).Where(client => wanted.Only is null || wanted.Only.Contains(client.Id))]
            : [];
        var parts = job.Steps.SelectMany(WithSetupSteps).ToList();
        var run = new JobRun
        {
            Id = Ids.New(),
            Job = job.Id,
            Name = job.Name,
            By = wanted.By,
            Started = Utc,
            Try = wanted.Try,
            GoOn = job.Fails == Jobs.GoOn,
            Parts = [.. parts.Select(part => part.Copy())],
            Steps = [.. parts.Select(part => new RunStep { Title = jobs.Title(part), Kind = part.Kind })],
            Clients = [.. computers.Select(client => client.Id)],
            Of = computers.Count,
        };

        if (usesComputers && computers.Count == 0)
        {
            run.State = Failed;
            run.Finished = Utc;
            run.Problem = WhyNoComputers(job);
        }

        history.Add(run);

        // a workflow writes its own line
        if (ByPerson(wanted.By) && !IsWorkflow(job.Id))
        {
            var where = usesComputers ? Workflows.Computers(computers) : "this server";
            var outcome = run.State == Failed ? "failed" : "ok";
            var detail = run.Problem ?? $"Run {run.Id}";
            log.Record(wanted.By, null, "clients", "job.run", $"Ran the job {job.Name} on {where}", outcome, detail);
        }

        if (run.State == Failed)
        {
            AfterEnd(job, run);
            return run;
        }

        timeToTake[run.Id] = TimeToTake(job, wanted.Due ?? clock.GetLocalNow().DateTime);
        MoveOn(run.Id);
        return run;
    }

    // the setup's own steps run in the new Windows, right after the reimage
    private IEnumerable<JobPart> WithSetupSteps(JobPart step)
    {
        if (step.Kind == Jobs.Reimage && setups.Find(step.Pick) is { } setup)
        {
            return [step, .. setups.Steps(setup)];
        }

        return [step];
    }

    private string WhyNoComputers(Job job)
    {
        if (job.If != RunsOn.Always)
        {
            return "None of its computers match now.";
        }

        if (RunsOn.Everywhere(job))
        {
            return "No approved computers are in Devices.";
        }

        return jobs.GroupsOf(job).Count > 0
            ? $"No approved computers are in {jobs.Where(job)}."
            : "None of its computers are in Devices any more.";
    }

    // how long a computer that's off gets to pick up the steps
    private static TimeSpan TimeToTake(Job job, DateTime due)
    {
        if (job.Offline == Jobs.Skip)
        {
            return DevicesApi.Soon;
        }

        if (!JobSchedule.Repeats(job.When) || JobSchedule.Next(job, due) is not { } next)
        {
            return DevicesApi.Life;
        }

        // gone before the next run is due, or they'd pile up
        var least = TimeSpan.FromMinutes(4);
        var untilNext = next - due - TimeSpan.FromMinutes(1);
        if (untilNext < least)
        {
            return least;
        }

        return untilNext > DevicesApi.Life ? DevicesApi.Life : untilNext;
    }

    private void MoveOnAll()
    {
        foreach (var run in history.Open().Where(run => run.State == Running))
        {
            try
            {
                MoveOn(run.Id);
            }
            catch (Exception e)
            {
                // one broken run can't hold up the rest
                logger.LogWarning(e, "A job run could not go on");
            }
        }
    }

    // goes on until a step has to wait for something
    private void MoveOn(string id)
    {
        lock (moving)
        {
            while (history.Find(id) is { State: Running } run)
            {
                if (run.At >= run.Steps.Count)
                {
                    Finish(run);
                    return;
                }

                if (!TakeStep(run))
                {
                    return;
                }
            }
        }
    }

    // true when the run can go on
    private bool TakeStep(JobRun run)
    {
        var kind = run.Parts[run.At].Kind;
        if (kind == Jobs.Reimage)
        {
            return StepReimage(run);
        }

        return Jobs.RunsOnComputers(kind) ? StepOnComputers(run) : StepOnServer(run);
    }

    private void StopAfterFailure(JobRun run)
    {
        foreach (var step in run.Steps.Where(step => step.State == Waiting))
        {
            step.State = Skipped;
            step.Note = "Not run: a step before it failed.";
        }

        run.At = run.Steps.Count;
        history.Save(run);
    }

    private void Finish(JobRun run)
    {
        var failedStep = run.Steps.Find(step => step.State == Failed);
        run.State = failedStep is not null || run.FailedOn.Count > 0 ? Failed : Done;
        run.Finished = Utc;
        run.Problem ??= failedStep?.Note;
        run.Times = 1 + TimesBefore(run);
        Forget(run);
        history.Save(run);

        var job = jobs.Find(run.Job);
        if (job is not null)
        {
            AfterEnd(job, run);
        }
        else if (run.State == Failed && run.Name is not null)
        {
            // not a saved job, so no retry, just the alert
            log.Record(Scheduler, null, "clients", "job.failed", $"{run.Name} failed", "failed", run.Problem, target: run.Name);
        }

        if (run.Again is null && (job?.Name ?? run.Name) is { } name)
        {
            Ended?.Invoke(run, name);
        }
    }

    private int TimesBefore(JobRun run)
    {
        var day = DayOf(run);
        var before = history.Of(run.Job)
            .FirstOrDefault(other => other.Id != run.Id && other.State == run.State && other.By == run.By && DayOf(other) == day);
        return before?.Times ?? 0;
    }

    /// <summary>the day it ended on, on this server's clock</summary>
    public DateTime DayOf(JobRun run) => clock.LocalTimeZone.ToLocal(run.Finished ?? run.Started).Date;

    private void AfterEnd(Job job, JobRun run)
    {
        if (run.State != Failed)
        {
            return;
        }

        if (run.Try < job.Retry)
        {
            run.Again = Utc + RetryAfter;
            history.Save(run);

            var retry = $"The job {job.Name} failed and tries again in {RetryAfter.TotalMinutes:0} minutes";
            log.Record(Scheduler, null, "clients", "job.retry", retry, "warning", run.Problem, target: job.Name);
            return;
        }

        // only job.failed sends the alert
        var action = job.Alert ? "job.failed" : "job.problem";
        var kind = IsWorkflow(job.Id) ? "workflow" : "job";
        log.Record(Scheduler, null, "clients", action, $"The {kind} {job.Name} failed", "failed", run.Problem, target: job.Name);
    }

    // so the job's runs show why nothing ran at that time
    private void RecordSkipped(Job job)
    {
        history.Add(new JobRun
        {
            Id = Ids.New(),
            Job = job.Id,
            Name = job.Name,
            By = BySchedule,
            Started = Utc,
            Finished = Utc,
            State = Skipped,
            Problem = "Not run: the run before it was still going.",
            Parts = [.. job.Steps],
            Steps = [.. job.Steps.Select(step => new RunStep { Title = jobs.Title(step), Kind = step.Kind, State = Skipped })],
        });
    }

    // a run that only waits for computers that are off doesn't count
    private bool IsGoing(Job job)
    {
        foreach (var run in history.Of(job.Id).Where(run => run.State == Running && run.At < run.Steps.Count))
        {
            var onServer = !Jobs.RunsOnComputers(run.Parts[run.At].Kind);
            if (onServer || run.Steps[run.At].Device is null || Progress(run).Doing > 0)
            {
                return true;
            }
        }

        return false;
    }
}
