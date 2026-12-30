namespace RabbidLab.Server;

/// <summary>which setup a new computer gets, its name, and the disk when it has more than one</summary>
public sealed record ApproveForm(string? Setup, string? Name, int? Disk = null);

/// <summary>what the imaging tool sends, always with its token</summary>
public sealed record InstallSay(string? Token, string? State = null, int? Percent = null, string? Why = null);

public sealed record InstallParts(Installs Installs, ActivityLog Log, JobRunner Runner);

/// <summary>Imaging, New computers, and what the imaging tool asks for while it works. The tool has a token and no sign-in</summary>
public static partial class InstallsApi
{
    private const string TokenHeader = "X-Install";
    private const string Gone = "That computer is no longer in the list.";
    private const string ImageGone = "The image is not on the server any more.";

    public static void MapInstallsApi(this WebApplication app)
    {
        app.MapGet("/api/imaging/new", ListNew);
        app.MapPost("/api/imaging/new/{id}/approve", Approve);
        app.MapPost("/api/imaging/installs/{id}/remove", Remove);

        app.MapPost($"{BootApi.Start}/install/begin", Begin);
        app.MapPost($"{BootApi.Start}/install/say", Say);
        app.MapGet($"{BootApi.Start}/install/image", SendImage);
        app.MapPost($"{BootApi.Start}/install/failed", Fail);
    }

    /// <summary>the ones that wait, and the ones Windows went on in the last week</summary>
    private static IResult ListNew(HttpContext context, NewComputers waiting, Installs installs, Clients clients, JobHistory history)
    {
        if (!JobPermissions.CanSee(context))
        {
            return Access.NotAllowed();
        }

        var orders = installs.All().Where(install => install.New).ToList();
        var computers = waiting.All()
            .Where(computer => orders.TrueForAll(order => order.Id != computer.Install || order.State == Installs.Failed))
            .ToList();

        // one that started from the boot media again has a line in the first list
        var startedAgain = computers
            .Where(waiting.Here)
            .Select(computer => ((string?) computer.Serial, computer.Mac))
            .ToHashSet();
        return Results.Ok(new
        {
            canApprove = Access.Can(context, Permissions.JobsManage) && Access.Can(context, Permissions.SeatsApprove),
            waiting = computers.Select(computer => WaitingRow(computer, waiting.Here(computer))),
            installs = orders
                .Where(order => !startedAgain.Contains((order.Serial, order.Mac)))
                .Select(order => InstallRow(order, VisibleClient(context, clients, order), StepsRun(history, order))),
        });
    }

    private static object WaitingRow(NewComputer computer, bool isHere) => new
    {
        id = computer.Id,
        serial = computer.Serial,
        maker = computer.Maker,
        model = computer.Model,
        mac = computer.Mac,
        memory = computer.Memory,
        via = computer.Via,
        address = computer.Address,
        started = computer.Started,
        heard = computer.Heard,
        here = isHere,
        disks = computer.Disks,
        problem = computer.Problem,
    };

    private static object InstallRow(Install install, string? client, object? run) => new
    {
        id = install.Id,
        computer = install.Computer,
        serial = install.Serial,
        model = install.Model,
        mac = install.Mac,
        via = install.Via,
        address = install.Address,
        setup = install.Setup,
        setupName = install.SetupName,
        state = install.State,
        percent = install.Percent,
        problem = install.Problem,
        by = install.By,
        started = install.Started,
        finished = install.Finished,
        client,
        run,
    };

    private static string? VisibleClient(HttpContext context, Clients clients, Install install) =>
        clients.Find(install.Client ?? "") is { } client && DeviceGroups.Sees(context, client) ? client.Id : null;

    // the setup's steps, those only start once Windows is on it
    private static object? StepsRun(JobHistory history, Install install)
    {
        if (install.Run is not { } id || history.Find(id) is not { } run)
        {
            return null;
        }

        return new
        {
            id = run.Id,
            state = run.State,
            step = run.At < run.Steps.Count ? run.Steps[run.At].Title : null,
            at = run.At,
            steps = run.Steps.Count,
            problem = run.Problem,
        };
    }

    // only leaves the list, the computer stays in Devices
    private static IResult Remove(string id, HttpContext context, Installs installs, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
        {
            return refused;
        }

        if (installs.Find(id) is not { New: true } install)
        {
            return Results.NotFound(new { error = Gone });
        }

        if (Installs.Going(install))
        {
            return Results.BadRequest(new { error = $"Windows is being installed on {install.Computer}. Wait for it to finish." });
        }

        installs.Remove(id);
        log.Record(
            context,
            "clients",
            "boot.remove",
            $"Removed the new computer {install.Computer} from the list",
            target: install.Computer);
        return Results.Ok();
    }

    private static IResult Begin(InstallSay form, Images images, [AsParameters] InstallParts parts)
    {
        if (parts.Installs.ByToken(form.Token) is not { } install)
        {
            return Results.NotFound();
        }

        if (images.Find(install.Image) is not { } image || !File.Exists(image.File))
        {
            RecordFailure(parts, install, ImageGone);
            return Results.NotFound();
        }

        return Results.Ok(new
        {
            computer = install.Computer,
            setup = install.SetupName,
            image = image.Name,
            size = image.Size,
            hash = image.Hash,
            room = Installs.Room(image.Size),
            disk = install.Disk,
            diskSize = install.DiskSize,
            again = !install.New,
        });
    }

    private static IResult Say(InstallSay form, Installs installs, JobRunner runner)
    {
        if (installs.ByToken(form.Token) is not { } install)
        {
            return Results.NotFound();
        }

        installs.Say(install.Id, form.State, form.Percent ?? 0);
        TellJob(runner, install);
        return Results.Ok();
    }

    private static IResult SendImage(HttpContext context, Installs installs, Images images)
    {
        var token = context.Request.Headers[TokenHeader];
        if (installs.ByToken(token) is not { } install || images.Find(install.Image) is not { } image || !File.Exists(image.File))
        {
            return Results.NotFound();
        }

        return Results.File(image.File, "application/octet-stream", enableRangeProcessing: true);
    }

    private static IResult Fail(InstallSay form, [AsParameters] InstallParts parts)
    {
        if (parts.Installs.ByToken(form.Token) is not { } install)
        {
            return Results.NotFound();
        }

        var why = PlainText.Line(form.Why, Installs.MaxProblem) ?? "The imaging tool stopped.";
        RecordFailure(parts, install, why);
        return Results.Ok();
    }

    private static void RecordFailure(InstallParts parts, Install install, string why)
    {
        parts.Installs.Fail(install.Id, why);
        if (install.New)
        {
            parts.Log.Record(
                install.By,
                null,
                "clients",
                "imaging.install",
                $"Could not install Windows on {install.Computer}",
                "failed",
                why,
                target: install.Computer);
        }

        TellJob(parts.Runner, install);
    }

    // a job that reimages waits for this
    private static void TellJob(JobRunner runner, Install install)
    {
        if (!install.New)
        {
            runner.Poke();
        }
    }
}
