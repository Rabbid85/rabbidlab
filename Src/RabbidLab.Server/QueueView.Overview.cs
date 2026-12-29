namespace RabbidLab.Server;

public sealed partial class QueueView
{
    /// <summary>running or queued, for the number in the sidebar</summary>
    public int CountOpen()
    {
        var count = GoingRuns().Count;
        if (seesDevices)
        {
            count += ByHand().Count(job => job.Targets.Exists(IsOpenAndSeen));
        }

        return count;
    }

    private bool IsOpenAndSeen(JobTarget target) => DeviceJobs.IsOpen(target.State) && !hidden.Contains(target.Client);

    /// <summary>the next few that run by themselves</summary>
    public List<QueueRow> UpNext()
    {
        List<QueueRow> rows = [];
        if (seesJobs)
        {
            rows.AddRange(jobs.All().Select(NextRow).OfType<QueueRow>());
        }

        if (seesPeople)
        {
            rows.AddRange(PersonRows().Where(row => row.State == Scheduled));
        }

        return [.. rows.OrderBy(row => row.At).Take(MostNext)];
    }

    /// <summary>what's running, oldest first, nothing that no computer has started</summary>
    public List<QueueNow> RunningNow()
    {
        List<(DateTime At, QueueNow Job)> all = [.. GoingRuns().Select(run => (run.Started, Counted(run)))];
        if (seesDevices)
        {
            foreach (var job in ByHand().Where(job => job.Targets.Exists(IsOpenAndSeen)))
            {
                var states = job.Targets.Where(target => !hidden.Contains(target.Client)).Select(target => StateOf(target, true));
                all.Add((job.At, Counted($"{FromDevices}:{job.Id}", TitleOf(job), states)));
            }
        }

        if (seesPeople)
        {
            foreach (var plan in Plans())
            {
                all.AddRange(plan.Stages.Where(stage => stage.State == PersonPlans.Running).Select(stage => (
                    stage.Ran ?? stage.At,
                    new QueueNow { Id = IdOf(plan, stage), Name = $"{stage.Name}: {plan.Name}", Running = 1 })));
            }
        }

        return
        [
            .. all.Where(running => running.Job.Done + running.Job.Running + running.Job.Failed > 0)
                .OrderBy(running => running.At)
                .Select(running => running.Job),
        ];
    }

    private QueueNow Counted(JobRun run)
    {
        var id = $"{FromRun}:{run.Id}";
        var name = jobs.Find(run.Job)?.Name ?? run.Name ?? "A deleted job";
        var states = StatesOf(run);
        if (states.Count > 0)
        {
            return Counted(id, name, states.Values);
        }

        // on this server, a scan or a wake-up
        return WaitsForScan(run)
            ? new QueueNow { Id = id, Name = name, Queued = 1 }
            : new QueueNow { Id = id, Name = name, Running = 1 };
    }

    private static QueueNow Counted(string id, string name, IEnumerable<string> states)
    {
        var counts = states.CountBy(state => state).ToDictionary();
        return new QueueNow
        {
            Id = id,
            Name = name,
            Done = counts.GetValueOrDefault(Done),
            Running = counts.GetValueOrDefault(Running),
            Queued = counts.GetValueOrDefault(Queued),
            Failed = counts.GetValueOrDefault(Failed),
        };
    }

    // done with this step isn't done with the job, unless it's the last one
    private static string StateOf(JobTarget target, bool isLast)
    {
        if (DeviceJobs.HasFailed(target.State))
        {
            return Failed;
        }

        return target.State switch
        {
            DeviceJobs.Waiting => Queued,
            DeviceJobs.Running => Running,
            DeviceJobs.Done => isLast ? Done : Running,
            _ => Skipped,
        };
    }

    private static string StateOf(Install install, bool isLast)
    {
        return install.State switch
        {
            Installs.Failed => Failed,
            Installs.Waiting => Queued,
            _ => isLast && !Installs.Going(install) ? Done : Running,
        };
    }

    // by computer
    private Dictionary<string, string> StatesOf(JobRun run)
    {
        Dictionary<string, string> states = [];
        if (IsInstalling(run))
        {
            var isLast = run.At == run.Steps.Count - 1;
            foreach (var install in installs.Of(run.Id))
            {
                states[install.Client ?? install.Id] = StateOf(install, isLast);
            }
        }
        else if (DeviceOf(run) is { } device)
        {
            var isLast = run.Steps[^1].Device == device;
            foreach (var target in TargetsOf(device))
            {
                states[target.Client] = StateOf(target, isLast);
            }
        }

        foreach (var client in run.FailedOn)
        {
            states[client] = Failed;
        }

        return states;
    }

    /// <summary>everything open by what it does, also what hasn't started yet</summary>
    public List<QueueWork> Work()
    {
        List<QueueWork> work = [];
        if (seesDevices)
        {
            foreach (var job in ByHand().Where(job => job.Targets.Exists(target => DeviceJobs.IsOpen(target.State))))
            {
                var states = job.Targets.Select(target => (target.Client, StateOf(target, true)));
                work.Add(WorkOf(job.Kind, job.Script, states));
            }
        }

        foreach (var run in GoingRuns())
        {
            var states = StatesOf(run).Select(state => (state.Key, state.Value)).ToList();
            var parts = run.Parts.Select(part => (part.Kind, Script: part.Kind == Jobs.RunScript ? part.Pick : null)).Distinct();
            work.AddRange(parts.Select(part => WorkOf(part.Kind, part.Script, states)));
        }

        return [.. work.Where(some => some.Left.Count > 0)];
    }

    private QueueWork WorkOf(string kind, string? script, IEnumerable<(string Client, string State)> states)
    {
        var seen = states.Where(computer => !hidden.Contains(computer.Client)).ToList();
        return new QueueWork
        {
            Kind = kind,
            Pick = script,
            Done = seen.Count(computer => computer.State == Done),
            Of = seen.Count,
            Running = seen.Exists(computer => computer.State == Running),
            Left = [.. seen.Where(computer => computer.State is Running or Queued).Select(computer => computer.Client)],
        };
    }

    /// <summary>computers where the last go of something failed and nobody has dealt with it</summary>
    public HashSet<string> FailedOn()
    {
        HashSet<string> failed = [];
        var ended = history.All().Where(run => run.State is JobRunner.Done or JobRunner.Failed && Shows(run));
        foreach (var runs in ended.GroupBy(run => run.Job))
        {
            HashSet<string> newerRun = [];
            foreach (var run in runs)
            {
                var isOpen = run.Resolved is null && run.Retried is null;
                foreach (var client in run.FailedOn.Union(run.Clients).Where(newerRun.Add))
                {
                    if (isOpen && run.FailedOn.Contains(client))
                    {
                        failed.Add(client);
                    }
                }
            }
        }

        if (seesDevices)
        {
            failed.UnionWith(FailedByHand());
        }

        failed.ExceptWith(hidden);
        return failed;
    }

    private IEnumerable<string> FailedByHand() =>
        ByHand()
            .OrderByDescending(job => job.At)
            .SelectMany(job => job.Targets
                .Where(target => DeviceJobs.HasFailed(target.State) || target.State == DeviceJobs.Done)
                .Select(target => (Job: job, Target: target)))
            .DistinctBy(x => (x.Target.Client, x.Job.Kind, SameThing(x.Job)))
            .Where(x => DeviceJobs.HasFailed(x.Target.State) && x.Job.Resolved is null && x.Job.Retried is null)
            .Select(x => x.Target.Client);

    // no way to tell if two typed-in scripts are the same thing, so each counts by itself
    private static string SameThing(DeviceJob job) => job.Kind == DeviceJobs.Script ? job.Script ?? job.Id : job.Title;
}
