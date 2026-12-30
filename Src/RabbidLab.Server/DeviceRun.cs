namespace RabbidLab.Server;

/// <summary>Script is one from the library, Text one they typed. Count answers "this affects 40 computers"</summary>
public sealed record RunForm(
    string? Kind,
    List<string>? Clients,
    string? Script = null,
    string? Language = null,
    string? Text = null,
    int? Minutes = null,
    int? Count = null,
    PrinterForm? Printer = null,
    List<string>? Apps = null,
    int? Timer = null,
    Dictionary<string, List<string>>? Set = null);

/// <summary>turns what somebody picked in the console into steps for a computer</summary>
public sealed class DeviceRun(HttpContext context, RunForm form)
{
    /// <summary>Logged goes in the activity log, with the computers filled in</summary>
    public sealed record Work(string Title, IReadOnlyList<JobStep> Steps, Func<string, string> Logged);

    private readonly int timer = form.Timer ?? DeviceActions.UsualTimer;

    private bool IsTyped => form.Kind == DeviceJobs.Script && string.IsNullOrEmpty(form.Script);

    private string After => timer == 0 ? "immediately" : $"in {DeviceActions.Time(timer)}";

    private string WithTimer => timer == 0 ? After : $"with a timer of {DeviceActions.Time(timer)}";

    /// <summary>null for something we don't know</summary>
    public string? Permission => form.Kind switch
    {
        DeviceJobs.Script => IsTyped ? Permissions.ScriptsEdit : Permissions.ScriptsRun,
        DeviceJobs.Install => Permissions.SeatsInstalls,
        DeviceJobs.Restart or DeviceJobs.Shutdown or DeviceJobs.Lock or DeviceJobs.SignOut => Permissions.SeatsActions,
        DeviceJobs.Updates or DeviceJobs.Check or DeviceJobs.Client or DeviceJobs.GpUpdate => Permissions.SeatsActions,
        DeviceJobs.Printer or DeviceJobs.Message => Permissions.SeatsActions,
        _ => null,
    };

    /// <summary>null for a typed one</summary>
    public string? ScriptId => IsTyped ? null : form.Script;

    /// <summary>nobody wants their PC locked tomorrow because it was off today</summary>
    public bool IsForNow => form.Kind switch
    {
        DeviceJobs.Lock or DeviceJobs.SignOut or DeviceJobs.Shutdown or DeviceJobs.Message => true,
        DeviceJobs.Client or DeviceJobs.GpUpdate => true,
        DeviceJobs.Restart => timer == 0,
        _ => false,
    };

    /// <summary>either the work or the answer that says why not</summary>
    public (Work? Work, IResult? Refused) Build(IReadOnlyList<Client> computers)
    {
        if (timer is < 0 or > DeviceActions.LongestTimer)
        {
            return Refuse("Set the timer to 24 hours or less.");
        }

        return form.Kind switch
        {
            DeviceJobs.Script => IsTyped ? TypedScript() : LibraryScript(computers),
            DeviceJobs.Install => Packages(),
            DeviceJobs.Printer => Printer(),
            DeviceJobs.Message => Message(),
            DeviceJobs.Restart => Action($"Restart {After}", DeviceActions.Restart(timer), names => $"Restarted {names} {WithTimer}"),
            DeviceJobs.Shutdown => Action($"Shut down {After}", DeviceActions.Shutdown(timer), names => $"Shut down {names} {WithTimer}"),
            DeviceJobs.Lock => Action("Lock", DeviceActions.Lock(), names => $"Locked {names}"),
            DeviceJobs.SignOut => Action("Sign everyone out", DeviceActions.SignOut(), names => $"Signed everyone out of {names}"),
            DeviceJobs.Client => Action("Update the client", DeviceActions.UpdateClient(), names => $"Updated the client on {names}"),
            DeviceJobs.GpUpdate => Action("Run gpupdate", DeviceActions.GpUpdate(), names => $"Ran gpupdate on {names}"),
            DeviceJobs.Check => Action("Check for updates", UpdateScripts.Check(), names => $"Check for updates on {names}"),
            _ => Action("Install Windows updates", UpdateScripts.Install(), names => $"Installed Windows updates on {names}"),
        };
    }

    private static (Work?, IResult?) Action(string title, JobStep step, Func<string, string> logged) =>
        (new Work(title, [step], logged), null);

    private static (Work?, IResult?) Refuse(string? error) => (null, Results.BadRequest(new { error }));

    private (Work?, IResult?) TypedScript()
    {
        if (DeviceScripts.Problem(form.Language, form.Text) is { } problem)
        {
            return Refuse(problem);
        }

        var step = new JobStep
        {
            Title = "A script typed in",
            Language = form.Language!,
            Text = DeviceScripts.Clean(form.Text!),
            Minutes = DeviceScripts.Minutes(form.Minutes),
        };
        return Action(step.Title, step, names => $"Ran an ad hoc script on {names}");
    }

    private (Work?, IResult?) LibraryScript(IReadOnlyList<Client> computers)
    {
        var services = context.RequestServices;
        if (services.GetRequiredService<DeviceScripts>().Find(form.Script) is not { } script)
        {
            return (null, Results.NotFound(new { error = "That script no longer exists." }));
        }

        var groups = services.GetRequiredService<DeviceGroups>();
        var roles = services.GetRequiredService<Roles>();
        var who = Who.Of(context.User);
        if (computers.FirstOrDefault(client => !roles.RunsScript(who, script, groups.Chain(client))) is { } notAllowed)
        {
            var place = roles.ScriptBest(who, script) < ScriptAccess.Run ? "" : $" on {notAllowed.Computer}";
            return (null, Access.Forbidden($"Your roles cannot run {script.Name}{place}."));
        }

        if (ScriptOptions.Problem(script, form.Set) is { } problem)
        {
            return Refuse(problem);
        }

        var step = ScriptOptions.Step(script, form.Set);
        return Action(step.Title, step, names => $"Ran the script {step.Title} on {names}");
    }

    private (Work?, IResult?) Packages()
    {
        var apps = context.RequestServices.GetRequiredService<DeviceApps>();
        var ids = (form.Apps ?? []).Distinct().ToList();
        List<DeviceApp> packages = [.. ids.Select(apps.Find).OfType<DeviceApp>()];
        if (packages.Count == 0)
        {
            return Refuse("Select a package to install.");
        }

        if (packages.Count != ids.Count)
        {
            return Refuse("One of the selected packages no longer exists.");
        }

        if (packages.Count > DeviceApps.MostAtOnce)
        {
            return Refuse($"You can install up to {DeviceApps.MostAtOnce} packages at a time.");
        }

        var packageNames = DeviceApps.Names(packages);
        List<JobStep> steps = [.. packages.Select(DeviceApps.Step)];
        return (new Work($"Install {packageNames}", steps, names => $"Installed {packageNames} on {names}"), null);
    }

    private (Work?, IResult?) Printer()
    {
        var (step, problem) = PrinterActions.Make(form.Printer);
        return step is null ? Refuse(problem) : Action(step.Title, step, names => $"{step.Title} on {names}");
    }

    private (Work?, IResult?) Message() => DeviceActions.MessageProblem(form.Text) is { } problem
        ? Refuse(problem)
        : Action("Send a message", DeviceActions.Message(form.Text!), names => $"Sent a message to {names}");
}
