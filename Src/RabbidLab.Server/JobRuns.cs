using System.Collections.Concurrent;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>How one step of a run went. Device is the Devices job its computers ran it in.</summary>
public sealed class RunStep
{
    /// <summary>How many steps it is in the Devices job it was sent with: a software group is several.</summary>
    public int Parts { get; set; }

    public string Title { get; set; } = "";
    public string Kind { get; set; } = "";
    public string State { get; set; } = JobRunner.Waiting;
    public string? Note { get; set; }
    public string? Device { get; set; }
    public DateTime? Started { get; set; }
    public DateTime? Finished { get; set; }
}

/// <summary>One run of a job: its steps as they were when it started, the step it is on, and how it went on its computers.</summary>
public sealed class JobRun
{
    public string Id { get; set; } = "";
    public string Job { get; set; } = "";

    /// <summary>The name of what ran, for steps that are not a saved job (an Imaging setup).</summary>
    public string? Name { get; set; }
    public string By { get; set; } = "";
    public DateTime Started { get; set; }
    public DateTime? Finished { get; set; }
    public string State { get; set; } = JobRunner.Running;

    /// <summary>0 for a run, 1 and up when a failed run is tried again.</summary>
    public int Try { get; set; }

    /// <summary>The step it is on.</summary>
    public int At { get; set; }
    public List<JobPart> Parts { get; set; } = [];
    public List<RunStep> Steps { get; set; } = [];

    /// <summary>The computers the next step goes to: all of them at first, then the ones every step so far completed on.</summary>
    public List<string> Clients { get; set; } = [];
    public List<string> FailedOn { get; set; } = [];
    public List<string> OffOn { get; set; } = [];

    /// <summary>A computer a step failed on takes the steps after it all the same.</summary>
    public bool GoOn { get; set; }

    /// <summary>How many computers it started with.</summary>
    public int Of { get; set; }
    public string? Problem { get; set; }

    /// <summary>When a failed run with a try left is tried again.</summary>
    public DateTime? Again { get; set; }

    /// <summary>How many times the job has ended this way that day, this run included. Only the newest runs are kept.</summary>
    public int Times { get; set; }

    /// <summary>Who marked this failed run as resolved.</summary>
    public string? Resolved { get; set; }

    /// <summary>Who ran this failed run again. The new run says how it went.</summary>
    public string? Retried { get; set; }

    /// <summary>Every computer it went to.</summary>
    public IEnumerable<string> Everyone() => Clients.Union(FailedOn).Union(OffOn);
}

/// <summary>Each job's runs, newest first, kept in JobRuns\(job id).json: the newest 100, for up to 90 days.</summary>
public sealed class JobHistory(DataFolder folder, TimeProvider clock)
{
    public const int Keep = 100;
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(90);

    private readonly string dir = Path.Combine(folder.Path, "JobRuns");
    private readonly Lock gate = new();
    private Dictionary<string, List<JobRun>>? byJob;

    public IReadOnlyList<JobRun> Of(string job)
    {
        lock (gate)
        {
            return [.. Loaded().GetValueOrDefault(job) ?? []];
        }
    }

    public JobRun? Find(string run)
    {
        lock (gate)
        {
            return Loaded().Values.SelectMany(runs => runs).FirstOrDefault(r => r.Id == run);
        }
    }

    /// <summary>Every job's runs, each newest first.</summary>
    public IReadOnlyList<JobRun> All()
    {
        lock (gate)
        {
            return [.. Loaded().Values.SelectMany(runs => runs)];
        }
    }

    /// <summary>Every run that hasn't finished, and every failed one waiting to be tried again.</summary>
    public IReadOnlyList<JobRun> Open()
    {
        lock (gate)
        {
            return [.. Loaded().Values.SelectMany(runs => runs).Where(r => r.State == JobRunner.Running || r.Again is not null)];
        }
    }

    /// <summary>A job's newest finished run, and the one under way when there is one.</summary>
    public (JobRun? Last, JobRun? Going) Latest(string job)
    {
        lock (gate)
        {
            var runs = Loaded().GetValueOrDefault(job) ?? [];
            var last = runs.FirstOrDefault(r => r.State is JobRunner.Done or JobRunner.Failed);
            var going = runs.FirstOrDefault(r => r.State == JobRunner.Running);
            return (last, going);
        }
    }

    /// <summary>Keeps a new run, first in its job's list. The oldest finished runs past what's kept go.</summary>
    public void Add(JobRun run)
    {
        lock (gate)
        {
            var all = Loaded();
            if (!all.TryGetValue(run.Job, out var runs))
            {
                runs = [];
                all[run.Job] = runs;
            }
            runs.Insert(0, run);
            var tooOld = clock.GetUtcNow().UtcDateTime - KeepFor;
            var finished = runs.Where(r => r.State != JobRunner.Running).ToList();
            foreach (var old in finished.Where((r, i) => r.Started < tooOld || i >= Keep))
            {
                runs.Remove(old);
            }
            Write(run.Job, runs);
        }
    }

    /// <summary>Writes a run's job's list again, after the run changed.</summary>
    public void Save(JobRun run)
    {
        lock (gate)
        {
            if (Loaded().TryGetValue(run.Job, out var runs))
            {
                Write(run.Job, runs);
            }
        }
    }

    private Dictionary<string, List<JobRun>> Loaded()
    {
        if (byJob is not null)
        {
            return byJob;
        }
        byJob = [];
        if (!Directory.Exists(dir))
        {
            return byJob;
        }
        var tooOld = clock.GetUtcNow().UtcDateTime - KeepFor;
        foreach (var path in Directory.GetFiles(dir, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<List<JobRun>>(File.ReadAllBytes(path), JsonStyle.Compact) is { } runs)
                {
                    // A deleted job gets no new runs to push its old ones out, so its file goes once they are all too old.
                    if (runs.All(r => r.Started < tooOld))
                    {
                        File.Delete(path);
                        continue;
                    }
                    byJob[Path.GetFileNameWithoutExtension(path)] = [.. runs.OrderByDescending(r => r.Started)];
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                // A file that can't be read isn't listed.
            }
        }
        return byJob;
    }

    private void Write(string job, List<JobRun> runs)
    {
        Directory.CreateDirectory(dir);
        var path = FileOf(job);
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(runs, JsonStyle.Compact));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    private string FileOf(string job) => Path.Combine(dir, job + ".json");
}

/// <summary>Runs jobs. A run goes through its steps in order. Steps that run on computers go out together as one Devices job (DeviceJobs), and the run waits until every
/// computer has run them, failed, or was off for as long as it had to take them. A scan or a wake-up runs on this server. A step that fails stops the run, and a computer
/// a step failed on gets no more steps.</summary>
public sealed class JobRunner(Jobs jobs, JobHistory history, DeviceScripts scripts, DeviceApps apps, DeviceJobs devices, Clients clients, ClientCommands commands,
    NetworkScan network, Waker waker, ActivityLog log, TimeProvider clock, ILogger<JobRunner> logger, SoftwareGroups swgroups, SetupStore setups, Images images, Installs installs, BootMedia media)
{
    // A run's state, and each step's.
    public const string Waiting = "waiting";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
    public const string Stopped = "stopped"; // a run someone stopped

    // Who started a run, when no person did. A person's run carries their name.
    public const string BySchedule = "Schedule";
    public const string ByRetry = "Try again";
    public const string ByWorkflow = "Workflow";

    /// <summary>A run ended for good, with the name of what ran: done, or failed with no try left.</summary>
    public event Action<JobRun, string>? Ended;

    /// <summary>A failed run is tried again this long after it ended.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    /// <summary>How long the steps after a restart wait: its 5 minutes, and time for the computer to start again.</summary>
    public static readonly TimeSpan AfterRestart = TimeSpan.FromMinutes(8);

    /// <summary>A computer that restarted into the imaging tool and whose old client checks in this long after did not get there.</summary>
    public static readonly TimeSpan CameBack = TimeSpan.FromMinutes(5);

    /// <summary>What the activity log and Devices show as having started a run the schedule began.</summary>
    private const string Scheduler = "Jobs";

    private readonly Lock moving = new(); // one run is moved on at a time
    private readonly HashSet<string> onServer = []; // runs with a scan or wake-up under way in this process
    private readonly ConcurrentDictionary<string, TimeSpan> lives = new(); // how long the computers of a run have to take its steps
    private readonly SemaphoreSlim poke = new(0);

    private DateTime Utc => clock.GetUtcNow().UtcDateTime;

    private static bool ByPerson(string by) => by is not (BySchedule or ByRetry or ByWorkflow);

    /// <summary>Runs a job now, for a person. Returns the run, or why it didn't start.</summary>
    public (JobRun? Run, string? Problem) RunNow(Job job, string by) => Start(job, by, null, 0, null);

    /// <summary>Runs steps that are not a saved job (an Imaging setup, the jobs of a workflow) on these computers, now. Its runs are kept under id, by name.</summary>
    public (JobRun? Run, string? Problem) RunSteps(string id, string name, List<JobPart> steps, IReadOnlyCollection<string> computers, string by) =>
        Start(new Job { Id = id, Name = name, Steps = steps, When = JobSchedule.Now }, by, null, 0, computers);

    /// <summary>Runs a finished run again, for a person: the job as it is now, or the same steps when it isn't a saved job. On these computers only, or on all of its own.</summary>
    public (JobRun? Run, string? Problem) RunAgain(JobRun run, IReadOnlyCollection<string>? only, string by)
    {
        if (run.Again is not null)
        {
            run.Again = null;
            history.Save(run);
        }
        return jobs.Find(run.Job) is { } job ? Start(job, by, null, 0, only) : RunSteps(run.Job, run.Name ?? "Job", run.Parts, [.. only ?? run.Everyone()], by);
    }

    /// <summary>Marks a failed run as run again.</summary>
    public void Retried(JobRun run, string by)
    {
        run.Retried = by;
        run.Again = null;
        history.Save(run);
    }

    /// <summary>Marks a failed run as resolved. It isn't tried again.</summary>
    public void Resolve(JobRun run, string by)
    {
        run.Resolved = by;
        run.Again = null;
        history.Save(run);
    }

    /// <summary>Ends a run for a person: no more steps go out, and computers that have not started the step it is on don't. Why it can't be stopped, or null when it was.</summary>
    public string? Stop(string runId, string by)
    {
        lock (moving)
        {
            if (history.Find(runId) is not { State: Running } run)
            {
                return "This run has already finished.";
            }
            if (installs.Of(run.Id).FirstOrDefault(i => Installs.Going(i) && i.State != Installs.Waiting) is { } busy)
            {
                return $"Windows is being installed on {busy.Computer}, so this run cannot be stopped.";
            }
            var device = run.At < run.Steps.Count ? run.Steps[run.At].Device : null;
            var notStarted = device is null ? [] : devices.Read(all => all.FirstOrDefault(d => d.Id == device)?.Targets.Where(t => t.State == DeviceJobs.Waiting).Select(t => t.Client).ToList()) ?? [];
            foreach (var step in run.Steps.Where(s => s.State is Waiting or Running))
            {
                (step.State, step.Finished, step.Note) = (Skipped, Utc, $"Stopped by {by}.");
            }
            (run.State, run.Finished, run.Problem, run.At) = (Stopped, Utc, $"Stopped by {by}.", run.Steps.Count);
            run.OffOn = [.. run.OffOn.Union(notStarted)];
            run.Clients = [.. run.Clients.Except(notStarted)];
            lives.TryRemove(run.Id, out _);
            history.Save(run);
            if (device is not null)
            {
                devices.Cancel(device);
            }
            foreach (var i in installs.Of(run.Id).Where(Installs.Going))
            {
                installs.Leave(i.Id, "It was cancelled.");
            }
            return null;
        }
    }

    private readonly Lock ticking = new();

    /// <summary>Every half minute: runs under way go on, jobs whose time has come start, and failed runs due to be tried again are.</summary>
    public void Tick()
    {
        // two ticks at once would start the same job twice
        lock (ticking)
        {
            foreach (var quiet in installs.Sweep().Where(i => i.New))
            {
                log.Record(quiet.By, null, "clients", "imaging.install", $"Could not install Windows on {quiet.Computer}", "failed", quiet.Problem);
            }
            MoveOnAll();
            StartDueJobs();
            RetryFailedRuns();
        }
    }

    /// <summary>Wakes the worker early, because a computer reported back.</summary>
    public void Poke()
    {
        if (poke.CurrentCount == 0)
        {
            poke.Release();
        }
    }

    /// <summary>Waits until poked, or this long.</summary>
    public Task<bool> Rest(TimeSpan most, CancellationToken stop) => poke.WaitAsync(most, stop);

    /// <summary>How many computers of a run are taking its current steps now, and how many it waits for that are off.</summary>
    public (int Doing, int Off) Progress(JobRun run)
    {
        if (run.At >= run.Steps.Count || run.Steps[run.At].Device is not { } device)
        {
            return (0, 0);
        }
        if (run.Parts[run.At].Kind == Jobs.Reimage)
        {
            var going = installs.Of(run.Id).Where(Installs.Going).ToList();
            var notYet = going.Count(i => i.State == Installs.Waiting && !commands.Listening(i.Client!));
            return (going.Count - notYet, notYet);
        }
        return devices.Read(all =>
        {
            var sent = all.FirstOrDefault(d => d.Id == device);
            if (sent is null)
            {
                return (0, 0);
            }
            var doing = sent.Targets.Count(t => t.State == DeviceJobs.Running || (t.State == DeviceJobs.Waiting && commands.Listening(t.Client)));
            var off = sent.Targets.Count(t => t.State == DeviceJobs.Waiting && !commands.Listening(t.Client));
            return (doing, off);
        });
    }

    private void StartDueJobs()
    {
        var now = clock.GetLocalNow().DateTime;
        foreach (var job in jobs.All().Where(j => j.On && j.When != JobSchedule.Now))
        {
            if (JobSchedule.Due(job, now) is not { } due || job.LastSlot == JobSchedule.Slot(due))
            {
                continue;
            }
            if (job.Skips.Contains(JobSchedule.Slot(due)))
            {
                jobs.Passed(job.Id, JobSchedule.Slot(due));
                continue;
            }
            if (job.Busy == Jobs.Skip && IsGoing(job))
            {
                jobs.Passed(job.Id, JobSchedule.Slot(due));
                RecordSkipped(job);
                continue;
            }
            jobs.Started(job.Id, JobSchedule.Slot(due));
            Start(job, BySchedule, due, 0, null);
        }
    }

    private void RetryFailedRuns()
    {
        foreach (var failed in history.Open().Where(r => r.Again <= Utc))
        {
            failed.Again = null;
            history.Save(failed);
            if (jobs.Find(failed.Job) is { On: true } job)
            {
                var only = failed.FailedOn.Count > 0 ? failed.FailedOn : null;
                if (Start(job, ByRetry, null, failed.Try + 1, only).Run is not null)
                {
                    Retried(failed, ByRetry);
                }
            }
        }
    }

    // Starts a run: on the job's computers (only some of them when a failed run is tried again), from its first step.
    private (JobRun? Run, string? Problem) Start(Job job, string by, DateTime? due, int attempt, IReadOnlyCollection<string>? only)
    {
        var computers = Jobs.UsesComputers(job) ? jobs.Targets(job).Where(c => only is null || only.Contains(c.Id)).ToList() : [];
        // A Reimage step is followed by its setup's steps, which run in the new Windows.
        var parts = job.Steps.SelectMany(s => s.Kind == Jobs.Reimage && setups.Find(s.Pick) is { } setup ? [s, .. setups.Steps(setup)] : new[] { s }).ToList();
        var run = new JobRun
        {
            Id = Ids.New(),
            Job = job.Id,
            Name = job.Name,
            By = by,
            Started = Utc,
            Try = attempt,
            GoOn = job.Fails == Jobs.GoOn,
            Parts = [.. parts.Select(s => new JobPart { Kind = s.Kind, Pick = s.Pick, Scan = s.Scan, Set = s.Set })],
            Steps = [.. parts.Select(s => new RunStep { Title = jobs.Title(s), Kind = s.Kind })],
            Clients = [.. computers.Select(c => c.Id)],
            Of = computers.Count,
        };
        if (Jobs.UsesComputers(job) && computers.Count == 0)
        {
            run.State = Failed;
            run.Finished = Utc;
            run.Problem = job.If != RunsOn.Always ? "None of its computers match now." : RunsOn.Everywhere(job) ? "No approved computers are in Devices."
                : jobs.GroupsOf(job).Count > 0 ? $"No approved computers are in {jobs.Where(job)}." : "None of its computers are in Devices any more.";
        }
        history.Add(run);
        if (ByPerson(by) && !job.Id.StartsWith(Workflows.RunPrefix)) // a workflow's own log line says it
        {
            var where = Jobs.UsesComputers(job) ? $"on {Workflows.Computers(computers)}" : "on this server";
            log.Record(by, null, "clients", "job.run", $"Ran the job {job.Name} {where}", run.State == Failed ? "failed" : "ok", run.Problem ?? $"Run {run.Id}");
        }
        if (run.State == Failed)
        {
            AfterEnd(job, run);
            return (run, null);
        }
        lives[run.Id] = TimeToTake(job, due ?? clock.GetLocalNow().DateTime);
        MoveOn(run.Id);
        return (run, null);
    }

    // How long a computer that is off has to take a run's steps: up to a minute before the next run is due, and never more than a day. A few minutes when off computers skip it.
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
        var untilNext = next - due - TimeSpan.FromMinutes(1);
        if (untilNext > DevicesApi.Life)
        {
            return DevicesApi.Life;
        }
        return untilNext < TimeSpan.FromMinutes(4) ? TimeSpan.FromMinutes(4) : untilNext;
    }

    private void MoveOnAll()
    {
        foreach (var run in history.Open().Where(r => r.State == Running))
        {
            try
            {
                MoveOn(run.Id);
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "A job run could not go on");
            }
        }
    }

    // Takes a run as far as it can go now: through every step that is finished, to one that has to wait.
    private void MoveOn(string runId)
    {
        lock (moving)
        {
            while (history.Find(runId) is { State: Running } run)
            {
                if (run.At >= run.Steps.Count)
                {
                    Finish(run);
                    return;
                }
                var kind = run.Parts[run.At].Kind;
                var wentOn = kind == Jobs.Reimage ? StepReimage(run) : Jobs.RunsOnComputers(kind) ? StepOnComputers(run) : StepOnServer(run);
                if (!wentOn)
                {
                    return;
                }
            }
        }
    }

    // --- Steps on computers ---

    // The step a run is on, and the computer steps right after it, go out together, up to and with a restart, or up to a Reimage step. True when the run can go on to its next step.
    private bool StepOnComputers(JobRun run)
    {
        var first = run.At;
        var end = first;
        while (end < run.Parts.Count && run.Parts[end].Kind != Jobs.Reimage && Jobs.RunsOnComputers(run.Parts[end].Kind))
        {
            end++;
            if (run.Parts[end - 1].Kind == Jobs.Restart)
            {
                break;
            }
        }
        if (run.Steps[first].Device is null)
        {
            return !JustRestarted(run) && SendToComputers(run, first, end);
        }
        return HeardFromComputers(run, first, end);
    }

    // The steps after a restart wait for it: the restart is 5 minutes away when its step ends, so they go out once the computers have had time to start again.
    private bool JustRestarted(JobRun run) =>
        run.At > 0 && run.Parts[run.At - 1].Kind == Jobs.Restart && run.Steps[run.At - 1].Finished is { } restarted && Utc < restarted + AfterRestart;

    // Queues the steps from first to end for the run's computers. True when there was nothing to send, so the run goes on.
    private bool SendToComputers(JobRun run, int first, int end)
    {
        if (run.Clients.Count == 0)
        {
            for (var i = first; i < end; i++)
            {
                run.Steps[i].State = Skipped;
                run.Steps[i].Note = "No computers were left to run it on.";
            }
            run.At = end;
            history.Save(run);
            return true;
        }
        List<JobStep> steps = [];
        for (var i = first; i < end; i++)
        {
            var made = WhatComputersRun(run.Parts[i]);
            if (made is null)
            {
                run.Steps[i].State = Failed;
                run.Steps[i].Note = run.Parts[i].Kind == Jobs.RunScript && scripts.Find(run.Parts[i].Pick) is { } unset
                    ? ScriptOptions.Problem(unset, run.Parts[i].Set)
                    : run.Parts[i].Kind == Jobs.InstallGroup && swgroups.Find(run.Parts[i].Pick) is { } empty
                    ? $"The software group {empty.Name} has no packages left, so the job did not run it." : $"{run.Steps[i].Title} was deleted, so the job did not run it.";
                StopAfterFailure(run);
                return true;
            }
            run.Steps[i].Parts = made.Count;
            steps.AddRange(made);
        }
        steps.ForEach(s => s.GoOn = run.GoOn);
        var computers = run.Clients.Select(clients.Find).OfType<Client>().Where(c => c.Approved is not null).ToList();
        var name = jobs.Find(run.Job)?.Name ?? run.Name ?? "Job";
        var by = ByPerson(run.By) ? run.By : Scheduler;
        var timeToTake = lives.TryGetValue(run.Id, out var life) ? life : DevicesApi.Life;
        var sent = devices.Add(new NewDeviceJob(by, DeviceJobs.ByJob, name, steps, timeToTake), computers);
        for (var i = first; i < end; i++)
        {
            run.Steps[i].State = Running;
            run.Steps[i].Device = sent.Id;
            run.Steps[i].Started = Utc;
        }
        history.Save(run);
        var what = end - first == 1 ? run.Steps[first].Title : $"{end - first} steps";
        log.Record(Scheduler, null, "clients", "jobs.steps", $"The {(run.Job.StartsWith(Workflows.RunPrefix) ? "workflow" : "job")} {name} sent {what} to {Workflows.Computers(computers)}", "ok",
            $"Run {run.Id}, Devices job {sent.Id}, SHA-256 {DeviceActions.Fingerprint(steps)}");
        return false;
    }

    /// <summary>How long a step may run on a computer before it is stopped, in minutes. Null when it runs until it is done, or can't run at all.</summary>
    public int? Minutes(JobPart step) => step.Kind == Jobs.Wake ? 0 : WhatComputersRun(step)?.Sum(s => s.Minutes);

    // What a computer runs for a step; null when its script, app or software group was deleted, or the group has no packages left.
    private List<JobStep>? WhatComputersRun(JobPart step)
    {
        switch (step.Kind)
        {
            case Jobs.RunScript:
                return scripts.Find(step.Pick) is { } script && ScriptOptions.Problem(script, step.Set) is null ? [ScriptOptions.Step(script, step.Set)] : null;
            case Jobs.Install:
                return apps.Find(step.Pick) is { } app ? [DeviceApps.Step(app)] : null;
            case Jobs.InstallGroup:
                var packages = swgroups.Find(step.Pick)?.Apps.Select(apps.Find).OfType<DeviceApp>().Select(DeviceApps.Step).ToList();
                return packages is { Count: > 0 } ? packages : null;
            case Jobs.Message:
                return [DeviceActions.Message(step.Pick ?? "")];
            case Jobs.Restart:
                return [step.Pick == Jobs.Always ? DeviceActions.Restart() : DeviceActions.RestartIfNeeded()];
            case Jobs.Updates:
                return [UpdateScripts.Install()];
            case Jobs.Shutdown:
                return [DeviceActions.Shutdown()];
            case Jobs.GpUpdate:
                return [DeviceActions.GpUpdate()];
            case Jobs.BitLocker:
                return [SetupActions.BitLocker()];
            case Jobs.PowerPlan:
                return [SetupActions.PowerPlan(step.Pick)];
            case Jobs.RemoveApps:
                return [SetupActions.RemoveApps(step.Pick)];
            default:
                return null;
        }
    }

    // Reads how the steps went on each computer. False while a computer is still to run them, true once the run can go on.
    private bool HeardFromComputers(JobRun run, int first, int end)
    {
        var device = run.Steps[first].Device;
        var outcome = devices.Read(all => all.FirstOrDefault(d => d.Id == device) is { } sent ? sent.Targets.Select(t => (t.Client, t.Computer, t.State, t.Problem, Steps: t.Steps.Select(s => s.Exit == 0 && !s.TimedOut).ToList())).ToList() : null);
        // A Devices job dropped from the history has nothing more to say.
        outcome ??= [];
        if (outcome.Any(t => t.State is DeviceJobs.Waiting or DeviceJobs.Running))
        {
            return false;
        }

        var done = outcome.Where(t => t.State == DeviceJobs.Done).ToList();
        var failed = outcome.Where(t => t.State is DeviceJobs.Failed or DeviceJobs.Refused or DeviceJobs.NoAnswer).ToList();
        var off = outcome.Where(t => t.State is DeviceJobs.Expired or DeviceJobs.Cancelled).ToList();
        var going = run.GoOn ? outcome.Where(t => t.State is DeviceJobs.Done or DeviceJobs.Failed).ToList() : done;
        run.Clients = [.. going.Select(t => t.Client)];
        run.FailedOn = [.. run.FailedOn.Union(failed.Select(t => t.Client))];
        run.OffOn = [.. run.OffOn.Union(off.Select(t => t.Client))];

        var note = $"Completed on {done.Count} of {outcome.Count}.";
        if (failed.Count > 0)
        {
            var more = failed.Count > 1 ? $" (and {failed.Count - 1} more)" : "";
            note += $" {failed[0].Computer}: {failed[0].Problem ?? "it failed"}{more}";
            run.Problem ??= $"{failed[0].Computer}: {failed[0].Problem ?? "it failed"}";
        }
        if (off.Count > 0)
        {
            note += off.Count == 1 ? $" {off[0].Computer} was off." : $" {off.Count} were off.";
        }
        var state = failed.Count > 0 ? Failed : done.Count > 0 || outcome.Count == 0 ? Done : Skipped;
        var ran = outcome.Select(t => t.Steps).ToList();
        for (int i = first, at = 0; i < end; at += run.Steps[i].Parts, i++)
        {
            run.Steps[i].State = StateOf(ran, at, run.Steps[i].Parts) ?? state;
            run.Steps[i].Finished = Utc;
        }
        (run.Steps[first..end].Find(s => s.State == Failed) ?? run.Steps[first]).Note = note;
        run.At = end;
        // The steps after these have no computers left.
        if (going.Count == 0 && outcome.Count > 0)
        {
            StopAfterFailure(run);
            return true;
        }
        history.Save(run);
        return true;
    }

    // How one of the steps sent together went, from what each computer reported for its part. Null when no computer reported anything.
    private static string? StateOf(List<List<bool>> ran, int at, int parts)
    {
        if (parts == 0 || ran.All(r => r.Count == 0))
        {
            return null;
        }
        var its = ran.Select(r => r.Skip(at).Take(parts).ToList()).ToList();
        return its.Any(r => r.Contains(false)) ? Failed : its.Any(r => r.Count == parts) ? Done : Skipped;
    }

    // --- Reimaging ---

    // Windows installed again on the run's computers: the step in the old Windows, which restarts into the imaging tool, then what that says, until the new Windows' client connects.
    // The steps after it run only on the computers that came back. True when the run can go on.
    private bool StepReimage(JobRun run) => run.Steps[run.At].Device is null ? !JustRestarted(run) && SendReimage(run) : HeardFromReimage(run);

    private bool SendReimage(JobRun run)
    {
        var (step, part) = (run.Steps[run.At], run.Parts[run.At]);
        var setup = setups.Find(part.Pick);
        var image = images.Find(setup?.Image);
        var boot = media.Ready(null);
        List<Client> on = [];
        List<string> not = [];
        var busy = installs.Busy();
        foreach (var c in run.Clients.Select(clients.Find).OfType<Client>().Where(c => c.Approved is not null))
        {
            if ((Installs.Never(c) ?? (busy.Contains(c.Id) ? $"Windows is already being installed on {c.Computer}" : null)) is { } why)
            {
                not.Add(why);
                run.OffOn.Add(c.Id);
            }
            else
            {
                on.Add(c);
            }
        }
        var problem = setup is null ? "The setup was deleted."
            : image is null ? $"The setup {setup.Name} has no image to install."
            : !File.Exists(image.File) ? $"The image {image.Name} is not in {Path.GetDirectoryName(image.File)} any more."
            : boot is not { WimHash.Length: > 0 } ? "The boot image has not been made for this version yet. Download it under Imaging, Boot media, then run the job again."
            : on.Count == 0 ? $"{(not.Count == 0 ? "No computers were left to reimage" : string.Join(". ", not.Take(3)))}." : null;
        if (problem is not null)
        {
            (step.State, step.Started, step.Finished, step.Note) = (Failed, Utc, Utc, $"{problem} Nothing was changed.");
            StopAfterFailure(run);
            return true;
        }

        var by = ByPerson(run.By) ? run.By : Scheduler;
        var ticket = Installs.NewTicket();
        var tokens = on.ToDictionary(c => c.Id, c => installs.Begin(new Install
        {
            Computer = c.Computer.Split('.')[0], Client = c.Id, Setup = setup!.Id, SetupName = setup.Name, Image = image!.Id, Run = run.Id, Ticket = ticket, By = by, Address = c.Address,
        }));
        var name = jobs.Find(run.Job)?.Name ?? run.Name ?? "Job";
        var install = Installs.Step(setup!.Name, image!.Size, boot!.Servers, ticket, boot.WimHash, part.Set);
        var timeToTake = lives.TryGetValue(run.Id, out var life) ? life : DevicesApi.Life;
        var sent = devices.Add(new NewDeviceJob(by, DeviceJobs.ByJob, name, [install], timeToTake) { Secrets = tokens }, on);
        (step.State, step.Device, step.Started, step.Parts) = (Running, sent.Id, Utc, 1);
        step.Note = not.Count == 0 ? null : $"{string.Join(". ", not.Take(3))}.";
        run.Problem ??= step.Note;
        run.Clients = [.. on.Select(c => c.Id)];
        history.Save(run);
        log.Record(by, null, "clients", "imaging.reimage", $"The job {name} is reimaging {Workflows.Computers(on)} with {setup.Name}", "ok", $"Run {run.Id}, Devices job {sent.Id}, image {image.Name}");
        return false;
    }

    // False while a computer is still under way, true once every one is done or was given up on.
    private bool HeardFromReimage(JobRun run)
    {
        var step = run.Steps[run.At];
        var sent = devices.Read(all => all.FirstOrDefault(d => d.Id == step.Device)?.Targets.ToDictionary(t => t.Client, t => (t.State, t.Problem, t.Steps.FirstOrDefault()?.Exit))) ?? [];
        foreach (var i in installs.Of(run.Id).Where(Installs.Going))
        {
            var target = sent.GetValueOrDefault(i.Client!);
            if (i.State == Installs.Waiting)
            {
                switch (target.State)
                {
                    case DeviceJobs.Done:
                        installs.Restarted(i.Id);
                        break;
                    case DeviceJobs.Expired or DeviceJobs.Cancelled:
                        installs.Leave(i.Id, target.State == DeviceJobs.Expired ? "It was off." : "It was cancelled.");
                        break;
                    case DeviceJobs.Failed when target.Exit == Installs.WasSignedIn:
                        installs.Leave(i.Id, Said(step.Device!, i.Client!) ?? "Someone is signed in.");
                        break;
                    case DeviceJobs.Failed or DeviceJobs.Refused or DeviceJobs.NoAnswer:
                        installs.Fail(i.Id, Said(step.Device!, i.Client!) ?? target.Problem ?? "It could not start. Nothing was changed.");
                        break;
                }
            }
            else if (i.State == Installs.Restarting && clients.Find(i.Client!) is { } old && old.LastSeen > i.Heard + CameBack)
            {
                installs.Fail(i.Id, "It started its old Windows again and not the imaging tool. Nothing was changed.");
            }
        }

        var all = installs.Of(run.Id);
        var done = all.Where(i => i.State == Installs.Done).ToList();
        var failed = all.Where(i => i.State == Installs.Failed).ToList();
        var skipped = all.Where(i => i.State == Installs.Skipped).ToList();
        var going = all.Where(Installs.Going).ToList();
        var note = all.Count > 1 || going.Count == 0 ? $"Windows was installed on {done.Count} of {all.Count}." : "";
        foreach (var i in failed.Concat(skipped).Take(3))
        {
            note += $" {i.Computer}: {i.Problem}";
        }
        if (failed.Count + skipped.Count > 3)
        {
            note += $" And {failed.Count + skipped.Count - 3} more.";
        }
        if (going.Count > 0)
        {
            note += string.Concat(going.Take(5).Select(i => $" {i.Computer} is {Installs.Doing(i)}."));
            if (step.Note != note.Trim())
            {
                step.Note = note.Trim();
                history.Save(run);
            }
            return false;
        }

        run.Clients = [.. done.Select(i => i.Client!)];
        run.FailedOn = [.. run.FailedOn.Union(failed.Select(i => i.Client!))];
        run.OffOn = [.. run.OffOn.Union(skipped.Select(i => i.Client!))];
        run.Problem ??= failed.Count > 0 ? $"{failed[0].Computer}: {failed[0].Problem}" : null;
        (step.State, step.Finished, step.Note) = (failed.Count > 0 ? Failed : done.Count > 0 ? Done : Skipped, Utc, note.Trim());
        run.At++;
        if (done.Count == 0)
        {
            StopAfterFailure(run);
            return true;
        }
        history.Save(run);
        return true;
    }

    // The last line a computer's step wrote: why it stopped.
    private string? Said(string device, string client) =>
        devices.Output(device, client)?.FirstOrDefault()?.Trim().Split('\n').LastOrDefault()?.Trim() is { Length: > 0 } last ? last : null;

    // --- Steps on this server ---

    internal const string WaitingForScan = "Waiting for the scan running now to finish.";

    // A scan or a wake-up. True when the run can go on to its next step. A scan waits its turn while another one runs.
    private bool StepOnServer(JobRun run)
    {
        var step = run.Steps[run.At];
        if (step.State == Waiting && run.Parts[run.At].Kind == Jobs.Scan && network.Busy)
        {
            if (step.Note != WaitingForScan)
            {
                step.Note = WaitingForScan;
                history.Save(run);
            }
            return false;
        }
        if (step.State == Waiting)
        {
            step.State = Running;
            step.Started = Utc;
            if (run.Parts[run.At].Kind == Jobs.Scan)
            {
                StartScan(run, step);
            }
            else
            {
                StartWake(run);
            }
            if (step.State == Failed)
            {
                StopAfterFailure(run);
                return true;
            }
            history.Save(run);
            return false;
        }

        bool mine;
        lock (onServer)
        {
            mine = onServer.Contains(run.Id);
        }
        var scanGoing = run.Parts[run.At].Kind == Jobs.Scan && network.Busy;
        if (mine && step.State == Running && (scanGoing || run.Parts[run.At].Kind == Jobs.Wake))
        {
            return false;
        }
        if (!mine && step.State == Running)
        {
            step.State = Failed;
            step.Note = $"{Product.Title} restarted while this step ran.";
        }
        else if (step.State == Running && run.Parts[run.At].Kind == Jobs.Scan)
        {
            step.State = Done;
            step.Note = $"The scan finished: {(network.LastFound == 1 ? "1 device" : $"{network.LastFound} devices")} answered. What it found is on the Network page.";
        }
        lock (onServer)
        {
            onServer.Remove(run.Id);
        }
        step.Finished ??= Utc;
        if (step.State == Failed)
        {
            StopAfterFailure(run);
            return true;
        }
        run.At++;
        history.Save(run);
        return true;
    }

    private void StartScan(JobRun run, RunStep step)
    {
        var scan = run.Parts[run.At].Scan;
        if (ScanSteps.Problem(scan) is { } problem)
        {
            step.State = Failed;
            step.Note = problem;
            return;
        }
        step.Note = null;
        if (!network.Start(ByPerson(run.By) ? run.By : Scheduler, ScanSteps.Ranges(scan!), ScanSteps.Options(scan!)))
        {
            // Another scan started a moment ago: this one waits for it.
            step.State = Waiting;
            step.Started = null;
            step.Note = WaitingForScan;
            return;
        }
        lock (onServer)
        {
            onServer.Add(run.Id);
        }
    }

    private void StartWake(JobRun run)
    {
        var computers = run.Clients.Select(clients.Find).OfType<Client>().ToList();
        lock (onServer)
        {
            onServer.Add(run.Id);
        }
        _ = Task.Run(() => Wake(run.Id, computers));
    }

    // Sends the wake-up, at most Waker.Most computers at a time, and puts how it went on the step. It never stops the run:
    // computers that are on already take the next steps, and the ones that are off take them if they come back in time.
    private async Task Wake(string runId, List<Client> computers)
    {
        string note;
        try
        {
            List<WakeResult> results = [];
            foreach (var some in computers.Chunk(Waker.Most))
            {
                results.AddRange(await waker.Wake(some, CancellationToken.None));
            }
            var sent = results.Count(r => r.Problem is null);
            note = computers.Count == 0 ? "No computers to wake." : $"A wake-up was sent to {sent} of {computers.Count}.";
            if (results.FirstOrDefault(r => r.Problem is not null) is { } notSent)
            {
                note += $" {notSent.Computer}: {notSent.Problem}";
            }
        }
        catch (Exception e)
        {
            note = $"The wake-up could not be sent: {e.Message}";
        }
        lock (moving)
        {
            if (history.Find(runId) is { } run && run.At < run.Steps.Count)
            {
                run.Steps[run.At].State = Done;
                run.Steps[run.At].Note = note;
                run.Steps[run.At].Finished = Utc;
            }
        }
        Poke();
    }

    // --- The end of a run ---

    // A step failed: the steps after it don't run.
    private void StopAfterFailure(JobRun run)
    {
        foreach (var step in run.Steps.Where(s => s.State == Waiting))
        {
            step.State = Skipped;
            step.Note = "Not run: a step before it failed.";
        }
        run.At = run.Steps.Count;
        history.Save(run);
    }

    private void Finish(JobRun run)
    {
        var failed = run.Steps.Any(s => s.State == Failed) || run.FailedOn.Count > 0;
        run.State = failed ? Failed : Done;
        run.Finished = Utc;
        run.Problem ??= run.Steps.FirstOrDefault(s => s.State == Failed)?.Note;
        run.Times = 1 + (history.Of(run.Job).FirstOrDefault(r => r.Id != run.Id && r.State == run.State && r.By == run.By && DayOf(r) == DayOf(run))?.Times ?? 0);
        lives.TryRemove(run.Id, out _);
        history.Save(run);
        if (jobs.Find(run.Job) is { } job)
        {
            AfterEnd(job, run);
        }
        else if (run.State == Failed && run.Name is not null)
        {
            // Steps that are not a saved job (an Imaging setup): no retries, and the failure sends the alert A job fails.
            log.Record(Scheduler, null, "clients", "job.failed", $"{run.Name} failed", "failed", run.Problem);
        }
        if (run.Again is null && (jobs.Find(run.Job)?.Name ?? run.Name) is { } name)
        {
            Ended?.Invoke(run, name);
        }
    }

    /// <summary>The day a run ended, or started when it hasn't, on this server's clock.</summary>
    public DateTime DayOf(JobRun run) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(run.Finished ?? run.Started, DateTimeKind.Utc), clock.LocalTimeZone).Date;

    // A failed run is tried again when it has a try left. When it hasn't, the failure goes in the activity log, which sends the alert A job fails if the job says to.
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
            log.Record(Scheduler, null, "clients", "job.retry", $"The job {job.Name} failed and tries again in {RetryAfter.TotalMinutes:0} minutes", "warning", run.Problem);
            return;
        }
        log.Record(Scheduler, null, "clients", job.Alert ? "job.failed" : "job.problem", $"The {(job.Id.StartsWith(Workflows.RunPrefix) ? "workflow" : "job")} {job.Name} failed", "failed", run.Problem);
    }

    // The schedule passed over a due time because the run before was still going: kept as a skipped run, so the job's runs show it.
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
            Steps = [.. job.Steps.Select(s => new RunStep { Title = jobs.Title(s), Kind = s.Kind, State = Skipped })],
        });
    }

    // Whether a job has a run doing something now: a step on this server, or computers that are online taking its steps. A run that only waits for computers that are off isn't.
    private bool IsGoing(Job job)
    {
        foreach (var run in history.Of(job.Id).Where(r => r.State == Running && r.At < r.Steps.Count))
        {
            var onComputers = Jobs.RunsOnComputers(run.Parts[run.At].Kind);
            if (!onComputers || run.Steps[run.At].Device is null || Progress(run).Doing > 0)
            {
                return true;
            }
        }
        return false;
    }

}

/// <summary>Moves jobs on every half minute, and as soon as a computer reports back.</summary>
public sealed class JobsWorker(JobRunner runner, DeviceJobs devices, NetworkScan network, ILogger<JobsWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        devices.Ended += (_, _) => runner.Poke();
        network.Ended += runner.Poke;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                devices.Sweep();
                runner.Tick();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Running jobs failed");
            }
            try
            {
                await runner.Rest(TimeSpan.FromSeconds(30), stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
