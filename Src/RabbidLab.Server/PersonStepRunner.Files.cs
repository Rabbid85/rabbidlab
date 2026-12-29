namespace RabbidLab.Server;

// home folders, their computers, and email
public sealed partial class PersonStepRunner
{
    private async Task<StepResult> CreateHome(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = await Person(run, run.User, stop);
        if (user.More?.Sid is not { } sid)
        {
            throw new ToolProblem("The user's SID could not be read, so the folder cannot be given to them.");
        }

        var folder = await homes.Create(run.Value(step, "path"), sid, stop);
        Record(run, new LogLine("ad.home.create", $"Created the home folder of {run.User}", folder));
        var onDrive = run.Value(step, "drive") is { Length: > 0 } drive ? $" on {drive}" : "";
        return StepResult.Done($"Created {folder}. Set it as the home folder{onDrive} in the user's Profile tab.");
    }

    private async Task<StepResult> ArchiveHome(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = await Person(run, run.User, stop);
        if (user.More?.HomeFolder is not { Length: > 0 } home)
        {
            return StepResult.Skipped($"{run.Plan.Name} has no home folder set.");
        }

        if (run.Value(step, "to") is not { Length: > 0 } share)
        {
            throw new ToolProblem("No archive share was entered.");
        }

        var folder = await homes.Move(home, share, stop);
        run.Plan.Archived = folder;
        Record(run, new LogLine("ad.home.archive", $"Moved the home folder of {run.User} to {folder}"));
        return StepResult.Done($"Moved {home} to {folder}.");
    }

    private async Task<StepResult> DeleteArchive(PersonRun run, CancellationToken stop)
    {
        if (run.Plan.Archived is not { } folder)
        {
            return StepResult.Skipped("The home folder was not moved to the archive share, so there is nothing to delete.");
        }

        await homes.Delete(folder, stop);
        Record(run, new LogLine("ad.home.delete", $"Deleted the archived home folder of {run.User}", folder));
        return StepResult.Done($"Deleted {folder}.");
    }

    private Task<StepResult> SignOut(PersonRun run)
    {
        var user = run.User;
        var signedIn = clients.SignedIn(user);
        if (signedIn.Count == 0)
        {
            return Task.FromResult(StepResult.Skipped($"{run.Plan.Name} is not signed in to any computer in Devices."));
        }

        // the same limit as signing somebody out from Devices
        var allowed = signedIn.FindAll(client => CanSignOut(run.Runner.Who, client));
        var refused = signedIn.Count - allowed.Count;
        if (allowed.Count == 0)
        {
            return Task.FromResult(StepResult.Failed(OutOfReach(run, refused)));
        }

        var names = string.Join(", ", allowed.Select(client => client.Computer));
        var steps = new[] { DeviceActions.SignOutUser(user) };
        devices.Add(new NewDeviceJob(run.Runner.Name, DeviceJobs.SignOut, $"Sign out {user}", steps, TimeSpan.FromHours(1)), allowed);
        Record(run, new LogLine("jobs.signout", $"Signed {user} out of {names}", Area: "clients"));

        var said = $"Signing out of {names}. This is in the Queue.";
        return Task.FromResult(refused == 0 ? StepResult.Done(said) : StepResult.Failed($"{said} {OutOfReach(run, refused)}"));
    }

    private bool CanSignOut(Who who, Client client) =>
        roles.Works(who, Permissions.SeatsActions, groups.Chain(client), DeviceGroups.Needs(Permissions.SeatsActions));

    // without names, they may not be allowed to know about those computers
    private static string OutOfReach(PersonRun run, int count)
    {
        var them = count == 1 ? "it" : "them";
        return $"{run.Plan.Name} is signed in to {PlainText.Count(count, "computer", "computers")} that the roles of "
            + $"{run.Runner.Name} do not cover. Someone with access to {them} can retry this.";
    }

    private async Task<StepResult> DisableComputers(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var user = await Person(run, run.User, stop);
        var computers = await Read(run.Runner, () => directory.ManagedComputers(user.Dn, stop));
        if (computers.Count == 0)
        {
            return StepResult.Skipped($"No computers have {run.Plan.Name} as Managed by.");
        }

        foreach (var computer in computers)
        {
            var name = (computer.Username ?? computer.Name).TrimEnd('$');
            var line = new LogLine("ad.computer.disable", $"Disabled the computer {name} in AD");
            await Change(step, run, line, () => tools.EnableComputer(name, false, stop));
        }
        return StepResult.Done($"Disabled {string.Join(", ", computers.Select(computer => computer.Name))}.");
    }

    private async Task<StepResult> Email(PlanStep step, PersonRun run, CancellationToken stop)
    {
        var to = run.Value(step, "to");
        if (to.Length == 0)
        {
            return StepResult.Skipped($"{run.Plan.Name} has no manager to email.");
        }

        var name = PersonSteps.Shown(to);
        var isReport = step.Values.GetValueOrDefault("about") == PersonSteps.Finished;
        if (await AddressOf(to, run, stop) is not { } address)
        {
            var problem = $"{name} has no email address in Active Directory.";
            return isReport ? StepResult.Skipped(problem) : StepResult.Failed(problem);
        }

        var problemSending = await mail.Send(address, isReport ? ReportOf(run) : Message(step, run), stop);
        if (problemSending is not null)
        {
            return StepResult.Failed($"Could not email {name}: {problemSending}");
        }
        return StepResult.Done(to == address ? $"Emailed {address}." : $"Emailed {name} at {address}.");
    }

    private async Task<string?> AddressOf(string to, PersonRun run, CancellationToken stop)
    {
        if (to.Contains('@'))
        {
            return to;
        }
        return await Read(run.Runner, () => PersonSteps.IsDn(to) ? directory.MailAt(to, stop) : directory.MailOf(to, stop));
    }

    private static MailNote Message(PlanStep step, PersonRun run)
    {
        var subject = run.Value(step, "subject");
        var text = run.Value(step, "text");
        return new MailNote(subject, "note", [("Message", text.Length > 0 ? text : subject)]);
    }

    // what this job did and what comes next, for the manager
    private MailNote ReportOf(PersonRun run)
    {
        var plan = run.Plan;
        var done = run.Stage.Steps.Where(step => step.State == PersonPlans.Done).Select(step => PersonSteps.Of(step.Kind).Label).ToList();
        var next = plan.Stages.Find(stage => stage.N > run.Stage.N && stage.State == PersonPlans.Scheduled);
        var subject = plan.Leaving ? $"{plan.Name} has been offboarded" : $"{run.Stage.Name}: {plan.Name}";
        return new MailNote(subject, "note",
        [
            ("User", $"{plan.Name} ({plan.User})"),
            ("Done", done.Count > 0 ? string.Join("; ", done) : "Nothing else was changed"),
            ("Next", next is null ? "Nothing else is scheduled." : $"{next.Name} on {times.Long(next.At)}"),
            ("By", run.Runner.Name),
        ]);
    }
}
