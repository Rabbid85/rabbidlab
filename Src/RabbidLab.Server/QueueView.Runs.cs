namespace RabbidLab.Server;

public sealed partial class QueueView
{
    // whoever sees jobs sees every run, the rest only the ones on their computers
    private bool Shows(JobRun run) => seesJobs || (seesDevices && run.Everyone().Any(id => !hidden.Contains(id)));

    private List<JobRun> GoingRuns() => [.. history.Open().Where(run => run.State == JobRunner.Running && Shows(run))];

    // a job every 5 minutes would be hundreds of lines, so alike runs of one day share one
    private object LineOf(JobRun run)
    {
        if (run.State == JobRunner.Running || run.By != JobRunner.BySchedule || run.Again is not null)
        {
            return run.Id;
        }

        return (run.Job, run.State, run.Resolved is null, run.Retried is null, runner.DayOf(run));
    }

    /// <summary>every run on the same line as this one, itself too</summary>
    public List<JobRun> SameLine(JobRun run)
    {
        var line = LineOf(run);
        return [.. history.Of(run.Job).Where(other => LineOf(other).Equals(line))];
    }

    /// <summary>the runs on this one's line, each as a line of its own</summary>
    public List<QueueRow> EachRun(string id)
    {
        var run = history.Find(id);
        return run is null || !Shows(run) ? [] : [.. SameLine(run).Select(each => RunRow(each, 1) with { Times = 1 })];
    }

    // the history can be thousands of runs, so drop the old ones before building anything
    private IEnumerable<QueueRow> RunRows(DateTime since, int most)
    {
        var lines = history.All()
            .Where(Shows)
            .GroupBy(LineOf)
            .Select(line => (Newest: line.First(), Count: line.Count()))
            .ToList();
        var going = lines.Where(line => line.Newest.State == JobRunner.Running);
        var finished = lines
            .Where(line => line.Newest.State != JobRunner.Running && EndOf(line.Newest) >= since)
            .OrderByDescending(line => EndOf(line.Newest))
            .Take(most);
        return going.Concat(finished).Select(line => RunRow(line.Newest, line.Count));
    }

    private static DateTime EndOf(JobRun run) => run.Finished ?? run.Started;

    private QueueRow RunRow(JobRun run, int onThisLine)
    {
        var saved = jobs.Find(run.Job);
        var row = new QueueRow
        {
            Id = $"{FromRun}:{run.Id}",
            State = Running,
            Name = saved?.Name ?? run.Name ?? "A deleted job",
            Kind = run.Parts.FirstOrDefault()?.Kind ?? "",
            On = OnWords(run),
            By = run.By,
            At = EndOf(run),
            Started = run.Started,
            Job = saved?.Id,
            Erases = saved is null ? 0 : jobs.Erases(saved),
            Workflow = workflows.Find(WorkflowOf(run))?.Id,
            Times = TimesOf(run, onThisLine),
        };
        if (run.State == JobRunner.Running)
        {
            return GoingRow(row, run);
        }

        var repeats = MayRepeat(run);
        var isOpenFailure = run.State == JobRunner.Failed && run.Resolved is null && run.Retried is null;
        if (isOpenFailure)
        {
            return WithErrors(row, SentTo(run), run.FailedOn.Count, run.Problem) with
            {
                State = Failed,
                Detail = WhereItFailed(run),
                Again = run.Again,
                Can = Only(repeats ? "retry" : null, Manages(run) ? "resolve" : null),
            };
        }

        var (state, detail) = HowItEnded(run);
        return row with
        {
            State = state,
            Detail = detail,
            Can = Only(repeats ? "again" : null),
        };
    }

    private static (string State, string Detail) HowItEnded(JobRun run)
    {
        switch (run.State)
        {
            case JobRunner.Failed when run.Resolved is not null:
                return (Done, $"marked as resolved by {PersonName.Shown(run.Resolved)}");
            case JobRunner.Failed:
                return (Retried, run.Retried == JobRunner.ByRetry ? "automatically" : $"by {PersonName.Shown(run.Retried)}");
            case JobRunner.Stopped:
                return (Stopped, FirstLine(run.Problem).Replace("Stopped ", ""));
            case JobRunner.Skipped:
                return (Skipped, "the run before it was still going");
        }

        var off = run.OffOn.Count;
        var done = run.Of - run.FailedOn.Count - off;
        if (run.Of > 0 && done <= 0)
        {
            return (Skipped, AllOff(run.Of));
        }

        if (off == 0)
        {
            return (Done, "");
        }

        var someOff = off == 1 ? "1 was off" : $"{off} were off";
        return (Done, $"on {done} of {run.Of}, {someOff}");
    }

    private static string AllOff(int computers) => computers == 1 ? "the computer was off" : "every computer was off";

    // the run keeps its own count, old runs drop out of the history
    private static int TimesOf(JobRun run, int onThisLine) =>
        run.By == JobRunner.BySchedule ? Math.Max(run.Times, onThisLine) : onThisLine;

    private static string WhereItFailed(JobRun run)
    {
        if (run.FailedOn.Count > 0 && run.Of > 1)
        {
            return $"on {run.FailedOn.Count} of {run.Of}";
        }

        var failed = run.Steps.Find(step => step.State == JobRunner.Failed);
        return failed is null || run.Steps.Count == 1 ? "" : $"at {failed.Title}";
    }

    private static string FirstLine(string? text) => text?.Split('\n')[0].Trim().TrimEnd('.') ?? "";

    private string OnWords(JobRun run)
    {
        if (run.Of == 0)
        {
            return Jobs.UsesComputers(run.Parts) ? "No computers" : "This server";
        }

        var computers = run.Everyone().ToList();
        return run.Of == 1 && computers.Count == 1 && !hidden.Contains(computers[0]) ? NameOf(computers[0]) : Computers(run.Of);
    }

    private List<JobTarget> TargetsOf(string? device)
    {
        if (device is null)
        {
            return [];
        }

        return devices.Read(all => all.FirstOrDefault(sent => sent.Id == device)?.Targets.ToList()) ?? [];
    }

    private IEnumerable<(string Device, JobTarget Target)> SentTo(JobRun run) =>
        run.Steps
            .Select(step => step.Device)
            .OfType<string>()
            .Distinct()
            .SelectMany(device => TargetsOf(device).Select(target => (device, target)));

    // whoever can't read what computers wrote gets the run's own words
    private QueueRow WithErrors(QueueRow row, IEnumerable<(string Device, JobTarget Target)> sent, int failed, string? why)
    {
        List<QueueError> errors = [];
        if (seesDevices)
        {
            errors.AddRange(sent
                .Where(x => DeviceJobs.HasFailed(x.Target.State) && !hidden.Contains(x.Target.Client))
                .GroupBy(x => x.Target.Client)
                .Select(answers => answers.Last())
                .OrderBy(x => x.Target.Computer, StringComparer.OrdinalIgnoreCase)
                .Take(MostErrors)
                .Select(x => new QueueError(x.Target.Computer, devices.Wrong(x.Device, x.Target))));
        }

        if (errors.Count > 0)
        {
            return row with { Errors = errors, MoreErrors = Math.Max(0, failed - errors.Count) };
        }

        return why is null ? row : row with { Errors = [new QueueError(null, why)] };
    }

    // where a run is, in computers
    private sealed record Going(int Of, int Queued, int Ended, int Failed, List<string> Waiting);

    private Going GoingOf(JobRun run)
    {
        if (IsInstalling(run))
        {
            var its = installs.Of(run.Id);
            return new Going(
                its.Count,
                its.Count(install => install.State == Installs.Waiting),
                its.Count(install => !Installs.Going(install)),
                its.Count(install => install.State == Installs.Failed),
                []);
        }

        var targets = TargetsOf(DeviceOf(run));
        var waiting = targets.Where(target => target.State == DeviceJobs.Waiting).Select(target => target.Client).ToList();
        return new Going(
            targets.Count,
            waiting.Count,
            targets.Count(target => !DeviceJobs.IsOpen(target.State)),
            targets.Count(target => DeviceJobs.HasFailed(target.State)),
            waiting);
    }

    private static string? DeviceOf(JobRun run) => run.At < run.Steps.Count ? run.Steps[run.At].Device : null;

    private static bool IsInstalling(JobRun run) =>
        DeviceOf(run) is not null && run.Parts[run.At].Kind == Jobs.Reimage;

    private static bool WaitsForScan(JobRun run) =>
        run.At == 0 && run.Steps.FirstOrDefault()?.Note == JobRunner.WaitingForScan;

    private QueueRow GoingRow(QueueRow row, JobRun run)
    {
        var mayStop = Manages(run);
        var going = GoingOf(run);
        var offline = "";
        if (going.Queued > 0 && runner.Progress(run).Doing == 0)
        {
            offline = going.Waiting.Count > 0 ? Offline(going.Waiting) : Offline(going.Queued);
        }

        var nothingStarted = run.At == 0 && going.Of > 0 && going.Queued == going.Of;
        if (nothingStarted || (going.Of == 0 && WaitsForScan(run)))
        {
            var why = nothingStarted ? "sent, not started yet" : "after the scan that is running";
            return row with
            {
                State = Queued,
                Detail = offline.Length > 0 ? offline : why,
                Can = Only(mayStop ? "cancel" : null),
            };
        }

        var far = going.Of > 1 ? HowFar(going.Ended - going.Failed, going.Failed, going.Queued, going.Of) : offline;
        return row with
        {
            Detail = Join(StepWords(run, far.Length == 0), far),
            Can = Only(mayStop ? "stop" : null),
        };
    }

    private static string StepWords(JobRun run, bool withTitle)
    {
        var all = run.Steps.Count;
        if (all == 1)
        {
            return "";
        }

        // steps that went out together count as one
        var device = DeviceOf(run);
        var last = device is null ? run.At : run.Steps.FindLastIndex(step => step.Device == device);
        if (last > run.At)
        {
            return $"steps {run.At + 1} to {last + 1} of {all}";
        }

        var words = $"step {Math.Min(run.At + 1, all)} of {all}";
        return withTitle && run.At < all ? $"{words}: {run.Steps[run.At].Title}" : words;
    }

    private QueueRow? NextRow(Job job)
    {
        if (JobSchedule.NextUtc(job, clock) is not { } next)
        {
            return null;
        }

        string? leaveOut = null;
        if (Access.Can(context, Permissions.JobsManage))
        {
            leaveOut = JobSchedule.Repeats(job.When) ? "skip" : "cancel";
        }

        return new QueueRow
        {
            Id = $"{FromJob}:{job.Id}",
            State = Scheduled,
            Name = job.Name,
            Kind = job.Steps.FirstOrDefault()?.Kind ?? "",
            On = Jobs.UsesComputers(job) ? jobs.Where(job) : "This server",
            By = JobRunner.BySchedule,
            At = next,
            Job = job.Id,
            Erases = jobs.Erases(job),
            Schedule = new
            {
                when = job.When,
                at = job.At,
                date = job.Date,
                day = job.Day,
                monthDay = job.MonthDay,
                ends = job.Ends,
                until = job.Until,
                times = job.Times,
            },
            Can = Only(MayChange(job) ? "now" : null, leaveOut),
        };
    }
}
