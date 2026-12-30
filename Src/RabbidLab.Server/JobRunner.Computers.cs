namespace RabbidLab.Server;

public sealed partial class JobRunner
{
    /// <summary>a restart is 5 minutes off when its step ends, plus time to boot</summary>
    public static readonly TimeSpan AfterRestart = TimeSpan.FromMinutes(8);

    /// <summary>computers busy with the current step, and the ones it waits for that are off</summary>
    public (int Doing, int Off) Progress(JobRun run)
    {
        if (run.At >= run.Steps.Count || run.Steps[run.At].Device is not { } device)
        {
            return (0, 0);
        }

        if (run.Parts[run.At].Kind == Jobs.Reimage)
        {
            var going = installs.Of(run.Id).Where(Installs.Going).ToList();
            var notYet = going.Count(install => install.State == Installs.Waiting && !commands.Listening(install.Client!));
            return (going.Count - notYet, notYet);
        }

        var answers = AnswersFor(device);
        var waiting = answers.Where(answer => answer.State == DeviceJobs.Waiting).ToList();
        var off = waiting.Count(answer => !commands.Listening(answer.Client));
        var running = answers.Count(answer => answer.State == DeviceJobs.Running);
        return (running + waiting.Count - off, off);
    }

    // everything up to a restart goes out in one go, so the computer doesn't wait for us between steps
    private bool StepOnComputers(JobRun run)
    {
        var first = run.At;
        var end = first;
        while (end < run.Parts.Count && GoesToComputers(run.Parts[end]))
        {
            end++;
            if (run.Parts[end - 1].Kind == Jobs.Restart)
            {
                break;
            }
        }

        if (run.Steps[first].Device is not null)
        {
            return HearFromComputers(run, first, end);
        }

        return !JustRestarted(run) && SendToComputers(run, first, end);
    }

    private static bool GoesToComputers(JobPart part) => part.Kind != Jobs.Reimage && Jobs.RunsOnComputers(part.Kind);

    private bool JustRestarted(JobRun run)
    {
        if (run.At == 0 || run.Parts[run.At - 1].Kind != Jobs.Restart)
        {
            return false;
        }

        return Utc < run.Steps[run.At - 1].Finished + AfterRestart;
    }

    private bool SendToComputers(JobRun run, int first, int end)
    {
        if (run.Clients.Count == 0)
        {
            foreach (var step in run.Steps[first..end])
            {
                step.State = Skipped;
                step.Note = "No computers were left to run it on.";
            }

            run.At = end;
            history.Save(run);
            return true;
        }

        List<JobStep> steps = [];
        for (var i = first; i < end; i++)
        {
            var step = run.Steps[i];
            if (WhatComputersRun(run.Parts[i]) is not { } made)
            {
                step.State = Failed;
                step.Note = WhyNotSent(run.Parts[i], step.Title);
                foreach (var before in run.Steps[first..i])
                {
                    before.State = Skipped;
                    before.Note = "Not run: a step sent with it could not run.";
                }

                StopAfterFailure(run);
                return true;
            }

            step.Parts = made.Count;
            steps.AddRange(made);
        }

        foreach (var step in steps)
        {
            step.GoOn = run.GoOn;
        }

        var computers = ApprovedOf(run);
        var name = NameOf(run);
        var sent = devices.Add(new NewDeviceJob(Starter(run), DeviceJobs.ByJob, name, steps, TimeToTake(run)), computers);
        foreach (var step in run.Steps[first..end])
        {
            step.State = Running;
            step.Device = sent.Id;
            step.Started = Utc;
        }

        history.Save(run);

        var kind = IsWorkflow(run.Job) ? "workflow" : "job";
        var what = end - first == 1 ? run.Steps[first].Title : $"{end - first} steps";
        log.Record(
            Scheduler,
            null,
            "clients",
            "jobs.steps",
            $"The {kind} {name} sent {what} to {Workflows.Computers(computers)}",
            "ok",
            $"Run {run.Id}, Devices job {sent.Id}, SHA-256 {DeviceActions.Fingerprint(steps)}",
            target: Workflows.Computers(computers));
        return false;
    }

    private List<Client> ApprovedOf(JobRun run) =>
        [.. run.Clients.Select(clients.Find).OfType<Client>().Where(client => client.Approved is not null)];

    private string NameOf(JobRun run) => jobs.Find(run.Job)?.Name ?? run.Name ?? "Job";

    private static string Starter(JobRun run) => ByPerson(run.By) ? run.By : Scheduler;

    // not in memory after a server restart, then they get the usual time
    private TimeSpan TimeToTake(JobRun run) => timeToTake.GetValueOrDefault(run.Id, DevicesApi.Life);

    private string? WhyNotSent(JobPart part, string title)
    {
        if (part.Kind == Jobs.RunScript && scripts.Find(part.Pick) is { } script)
        {
            return ScriptOptions.Problem(script, part.Set);
        }

        if (part.Kind == Jobs.InstallGroup && softwareGroups.Find(part.Pick) is { } group)
        {
            return $"The software group {group.Name} has no packages left, so the job did not run it.";
        }

        return $"{title} was deleted, so the job did not run it.";
    }

    /// <summary>minutes a step may take on a computer, null when it can't run at all</summary>
    public int? Minutes(JobPart step) => step.Kind == Jobs.Wake ? 0 : WhatComputersRun(step)?.Sum(made => made.Minutes);

    // null when what it needs is gone
    private List<JobStep>? WhatComputersRun(JobPart part)
    {
        switch (part.Kind)
        {
            case Jobs.RunScript:
                var script = scripts.Find(part.Pick);
                if (script is null || ScriptOptions.Problem(script, part.Set) is not null)
                {
                    return null;
                }

                return [ScriptOptions.Step(script, part.Set)];
            case Jobs.Install:
                return apps.Find(part.Pick) is { } app ? [DeviceApps.Step(app)] : null;
            case Jobs.InstallGroup:
                var packages = (softwareGroups.Find(part.Pick)?.Apps ?? []).Select(apps.Find).OfType<DeviceApp>();
                List<JobStep> installSteps = [.. packages.Select(DeviceApps.Step)];
                return installSteps.Count > 0 ? installSteps : null;
            case Jobs.Message:
                return [DeviceActions.Message(part.Pick ?? "")];
            case Jobs.Restart:
                return [part.Pick == Jobs.Always ? DeviceActions.Restart() : DeviceActions.RestartIfNeeded()];
            case Jobs.Updates:
                return [UpdateScripts.Install()];
            case Jobs.Shutdown:
                return [DeviceActions.Shutdown()];
            case Jobs.GpUpdate:
                return [DeviceActions.GpUpdate()];
            case Jobs.BitLocker:
                return [SetupActions.BitLocker()];
            case Jobs.PowerPlan:
                return [SetupActions.PowerPlan(part.Pick)];
            case Jobs.RemoveApps:
                return [SetupActions.RemoveApps(part.Pick)];
            default:
                return null;
        }
    }

    // false until every computer has answered or run out of time
    private bool HearFromComputers(JobRun run, int first, int end)
    {
        // empty when the Devices job is gone from the history, nothing more to wait for then
        var answers = AnswersFor(run.Steps[first].Device);
        if (answers.Exists(answer => DeviceJobs.IsOpen(answer.State)))
        {
            return false;
        }

        var done = answers.Where(answer => answer.State == DeviceJobs.Done).ToList();
        var failed = answers.Where(answer => DeviceJobs.HasFailed(answer.State)).ToList();
        var off = answers.Where(answer => answer.State is DeviceJobs.Expired or DeviceJobs.Cancelled).ToList();
        var goingOn = run.GoOn
            ? answers.Where(answer => answer.State is DeviceJobs.Done or DeviceJobs.Failed).ToList()
            : done;

        run.Clients = [.. goingOn.Select(answer => answer.Client)];
        run.FailedOn = [.. run.FailedOn.Union(failed.Select(answer => answer.Client))];
        run.OffOn = [.. run.OffOn.Union(off.Select(answer => answer.Client))];

        var note = $"Completed on {done.Count} of {answers.Count}.";
        if (failed.Count > 0)
        {
            var problem = $"{failed[0].Computer}: {failed[0].Problem ?? "it failed"}";
            run.Problem ??= problem;
            note += $" {problem}";
            if (failed.Count > 1)
            {
                note += $" (and {failed.Count - 1} more)";
            }
        }

        if (off.Count > 0)
        {
            note += off.Count == 1 ? $" {off[0].Computer} was off." : $" {off.Count} were off.";
        }

        var overall = Outcome(failed.Count, done.Count, answers.Count);
        var steps = run.Steps[first..end];
        var from = 0;
        foreach (var step in steps)
        {
            step.State = OutcomeOf(answers, from, step.Parts) ?? overall;
            step.Finished = Utc;
            from += step.Parts;
        }

        var noted = steps.Find(step => step.State == Failed) ?? steps[0];
        noted.Note = note;

        run.At = end;
        if (goingOn.Count == 0 && answers.Count > 0)
        {
            StopAfterFailure(run);
            return true;
        }

        history.Save(run);
        return true;
    }

    private static string Outcome(int failed, int done, int all)
    {
        if (failed > 0)
        {
            return Failed;
        }

        return done > 0 || all == 0 ? Done : Skipped;
    }

    // steps go out together, so each one only looks at its own part of the answers
    private static string? OutcomeOf(List<Answer> answers, int from, int count)
    {
        if (count == 0 || answers.All(answer => answer.Steps.Count == 0))
        {
            return null;
        }

        var parts = answers.Select(answer => answer.Steps.Skip(from).Take(count).ToList()).ToList();
        if (parts.Any(part => part.Any(step => step.Exit != 0 || step.TimedOut)))
        {
            return Failed;
        }

        return parts.Any(part => part.Count == count) ? Done : Skipped;
    }
}
