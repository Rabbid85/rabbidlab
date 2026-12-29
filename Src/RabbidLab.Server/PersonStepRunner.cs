using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>one job running on one person, its steps share this</summary>
public sealed record PersonRun(PersonPlan Plan, PlanStage Stage, Dictionary<string, string> Values, PlanRunner Runner)
{
    public string User => Plan.User ?? throw new ToolProblem("There is no user to run this step on.");

    /// <summary>a value of the step with every {Field} filled in</summary>
    public string Value(PersonStep step, string key) => PersonSteps.Fill(step.Values.GetValueOrDefault(key), Values);
}

/// <summary>who it runs as, and the address they came from when they started it by hand</summary>
public sealed record PlanRunner(Who Who, string Name, string? Address);

public readonly record struct StepResult(string State, string Detail)
{
    public static StepResult Done(string detail) => new(PersonPlans.Done, detail);

    public static StepResult Skipped(string detail) => new(PersonPlans.Skipped, detail);

    public static StepResult Failed(string detail) => new(PersonPlans.Failed, detail);
}

/// <summary>runs one step with the same tools as the pages, so scope, rank, undo and the log all work the same</summary>
public sealed partial class PersonStepRunner(
    Roles roles,
    IDirectoryTools tools,
    IDirectoryActions actions,
    IOffboardDirectory directory,
    IHomeFolders homes,
    IPersonMail mail,
    Notes notes,
    Clients clients,
    DeviceGroups groups,
    DeviceJobs devices,
    PlanTimes times,
    ChangeJournal journal,
    ActivityLog log,
    ILogger<PersonStepRunner> logger)
{
    public async Task<StepResult> Run(PlanStep step, PersonRun run, CancellationToken stop)
    {
        try
        {
            return await Start(step, run, stop);
        }
        catch (LdapRefused e)
        {
            return StepResult.Failed($"Active Directory returned an error: {e.Message}.");
        }
        catch (Exception e) when (e is ToolProblem or DirectoryProblem)
        {
            return StepResult.Failed(e.Message);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return StepResult.Failed("It took too long to answer.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The step {Step} for {User} failed", step.Kind, run.Plan.User);
            return StepResult.Failed(e.Message);
        }
    }

    private Task<StepResult> Start(PlanStep step, PersonRun run, CancellationToken stop) => step.Kind switch
    {
        "create" => Create(step, run, stop),
        "enable" => Enable(step, run, true, stop),
        "disable" => Enable(step, run, false, stop),
        "password" => ResetPassword(step, run, stop),
        "expire" => SetExpiry(step, run, stop),
        "delete" => Delete(step, run, stop),
        "props" => SetProperties(step, run, stop),
        "manager" => SetManager(step, run, stop),
        "reports" => MoveReports(step, run, stop),
        "contact" => ClearContact(step, run, stop),
        "hide" => Hide(step, run, stop),
        "note" => AddNote(step, run, stop),
        "move" => Move(step, run, stop),
        "groups" => AddToGroups(step, run, stop),
        "ungroup" => RemoveFromGroups(step, run, stop),
        "home" => CreateHome(step, run, stop),
        "archive" => ArchiveHome(step, run, stop),
        "purge" => DeleteArchive(run, stop),
        "signout" => SignOut(run),
        "computers" => DisableComputers(step, run, stop),
        "email" => Email(step, run, stop),
        _ => throw new ToolProblem("This step is not supported."),
    };

    /// <summary>their permission to see users covers whatever a step has to look up</summary>
    public async Task<T> Read<T>(PlanRunner runner, Func<Task<T>> read)
    {
        Caller.Set(new Caller(runner.Who, Permissions.AdView, roles));
        ChangeNote.Set(null);
        return await read();
    }

    // every change gets its own line in the log and its own undo, like somebody did it by hand
    private async Task<T> Change<T>(PlanStep step, PersonRun run, Func<Task<T>> change, Action<T> record)
    {
        var kind = PersonSteps.Of(step.Kind);
        var note = new ChangeNote(journal, kind.Permission, kind.Confirm);
        Caller.Set(new Caller(run.Runner.Who, kind.Permission, roles));
        ChangeNote.Set(note);
        var result = await change();

        // writing the log is what puts it in the journal
        record(result);
        if (note.Kept is { } kept)
        {
            run.Stage.Changes.Add(kept.Id);
        }
        return result;
    }

    private Task Change(PlanStep step, PersonRun run, LogLine line, Func<Task> change)
    {
        async Task<bool> Work()
        {
            await change();
            return true;
        }

        return Change(step, run, Work, _ => Record(run, line));
    }

    private sealed record LogLine(string Action, string Title, string? More = null, string Result = "ok", string Area = "users");

    private void Record(PersonRun run, LogLine line)
    {
        var detail = line.More is null ? run.Stage.Name : $"{run.Stage.Name}. {line.More}";
        log.Record(run.Runner.Name, run.Runner.Address, line.Area, line.Action, line.Title, line.Result, detail);
    }

    private static LogLine Edited(string username, string? more = null) => new("ad.edit", $"Edited properties of {username}", more);

    private Task<AdUser> Person(PersonRun run, string username, CancellationToken stop) =>
        Read(run.Runner, () => tools.User(username, stop));

    // a field gives a logon name, a manager is kept as a dn
    private async Task<(string Dn, string Name)> Who(PersonRun run, string text, CancellationToken stop)
    {
        if (PersonSteps.IsDn(text))
        {
            return (text, Ldap.Name(text));
        }

        var person = await Person(run, text, stop);
        return (person.Dn, person.Name ?? person.Username);
    }
}
