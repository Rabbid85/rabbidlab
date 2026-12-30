namespace RabbidLab.Server;

public sealed partial class QueueView
{
    /// <summary>true when it ran on a computer they may see</summary>
    public bool Shows(DeviceJob job) => job.Targets.Exists(target => !hidden.Contains(target.Client));

    public static string TitleOf(DeviceJob job)
    {
        if (job.Kind != DeviceJobs.Script)
        {
            return job.Title;
        }

        return job.Title == "A script typed in" ? "Run an ad hoc script" : $"Run script: {job.Title}";
    }

    /// <summary>the permission to run it by hand, null when it can't be run again from here</summary>
    public static string? NeedOf(DeviceJob job)
    {
        switch (job.Kind)
        {
            case DeviceJobs.Script:
                return job.Script is null ? Permissions.ScriptsEdit : Permissions.ScriptsRun;
            case DeviceJobs.Install:
                return Permissions.SeatsInstalls;
            case DeviceJobs.Restart or DeviceJobs.Shutdown or DeviceJobs.SignOut or DeviceJobs.Lock:
            case DeviceJobs.Updates or DeviceJobs.Printer or DeviceJobs.Check or DeviceJobs.Message or DeviceJobs.GpUpdate:
                return Permissions.SeatsActions;
            default:
                return null;
        }
    }

    /// <summary>why their roles can't run this script on one of these</summary>
    public string? WhyNot(DeviceJob job, List<Client> computers)
    {
        if (job.Kind != DeviceJobs.Script || job.Script is null)
        {
            return null;
        }

        if (Get<DeviceScripts>().Find(job.Script) is not { } script)
        {
            return "That script no longer exists.";
        }

        var groups = Get<DeviceGroups>();
        var roles = Get<Roles>();
        var who = Who.Of(context.User);
        var outOfReach = computers.Find(client => !roles.RunsScript(who, script, groups.Chain(client)));
        return outOfReach is null ? null : $"Your roles cannot run {script.Name} on {outOfReach.Computer}.";
    }

    /// <summary>a script runs as it is now, unless it had options and we'd have to guess them</summary>
    public IReadOnlyList<JobStep> StepsOf(DeviceJob job)
    {
        if (job.Kind == DeviceJobs.Script && Get<DeviceScripts>().Find(job.Script) is { Options.Count: 0 } script)
        {
            return [ScriptOptions.Step(script)];
        }

        return job.Steps;
    }

    // null when it only ran on computers they may not see
    private QueueRow? DeviceRow(DeviceJob job)
    {
        var targets = job.Targets.Where(target => !hidden.Contains(target.Client)).ToList();
        if (targets.Count == 0)
        {
            return null;
        }

        var row = new QueueRow
        {
            Id = $"{FromDevices}:{job.Id}",
            State = Running,
            Name = TitleOf(job),
            Kind = job.Kind,
            On = targets.Count == 1 ? targets[0].Computer : Computers(targets.Count),
            By = job.By,
            At = job.At,
            Started = job.At,
            Workflow = workflows.Find(job.Workflow)?.Id,
        };
        return targets.Exists(target => DeviceJobs.IsOpen(target.State))
            ? GoingRow(row, targets)
            : FinishedRow(row, job, targets);
    }

    private QueueRow GoingRow(QueueRow row, List<JobTarget> targets)
    {
        var waiting = targets.Where(target => target.State == DeviceJobs.Waiting).Select(target => target.Client).ToList();
        if (waiting.Count == targets.Count)
        {
            var allOff = !waiting.Exists(commands.Listening);
            return row with
            {
                State = Queued,
                Detail = allOff ? Offline(waiting) : "sent, not started yet",
                Can = ["cancel"],
            };
        }

        var done = targets.Count(target => target.State == DeviceJobs.Done);
        var failed = targets.Count(target => DeviceJobs.HasFailed(target.State));
        return row with
        {
            Detail = targets.Count > 1 ? HowFar(done, failed, waiting.Count, targets.Count) : "",
            Can = Only(waiting.Count > 0 ? "stop" : null),
        };
    }

    private QueueRow FinishedRow(QueueRow row, DeviceJob job, List<JobTarget> targets)
    {
        var mayRepeat = NeedOf(job) is { } need && Access.Can(context, need);
        var ended = row with
        {
            At = targets.Max(target => target.Finished) ?? job.At,
            Can = Only(mayRepeat ? "again" : null),
        };

        var failed = targets.Count(target => DeviceJobs.HasFailed(target.State));
        if (failed > 0)
        {
            if (job.Resolved is not null)
            {
                return ended with { State = Done, Detail = $"marked as resolved by {PersonName.Shown(job.Resolved)}" };
            }

            if (job.Retried is not null)
            {
                return ended with { State = Retried, Detail = $"by {PersonName.Shown(job.Retried)}" };
            }

            return WithErrors(ended, targets.Select(target => (job.Id, target)), failed, null) with
            {
                State = Failed,
                Detail = targets.Count > 1 ? $"on {failed} of {targets.Count}" : "",
                Can = Only(mayRepeat ? "retry" : null, "resolve"),
            };
        }

        var done = targets.Count(target => target.State == DeviceJobs.Done);
        if (done > 0)
        {
            return ended with { State = Done, Detail = done == targets.Count ? "" : $"on {done} of {targets.Count}" };
        }

        return targets.Exists(target => target.State == DeviceJobs.Expired)
            ? ended with { State = Skipped, Detail = AllOff(targets.Count) }
            : ended with { State = Stopped, Detail = "cancelled before it started" };
    }
}
