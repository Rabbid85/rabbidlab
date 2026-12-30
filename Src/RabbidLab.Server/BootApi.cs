namespace RabbidLab.Server;

/// <summary>making the boot media, downloading it and putting it on a USB drive. What computers started from it ask for is in BootStartApi</summary>
public static class BootApi
{
    /// <summary>open to anyone, a computer started from the media can only wait in the list</summary>
    public const string Start = "/api/imaging/start";

    // how long the computer with the USB drive has to pick up the job
    private static readonly TimeSpan JobLife = TimeSpan.FromHours(1);

    public static void MapBootApi(this WebApplication app)
    {
        app.MapGet("/api/imaging/boot", Show);
        app.MapPost("/api/imaging/boot/adk", InstallAdk);
        app.MapPost("/api/imaging/boot/make", Make);
        app.MapGet("/api/imaging/boot/{what:regex(^(iso|iso2023|wim)$)}", Download);
        app.MapPost("/api/imaging/boot/usb", MakeUsbDrive);
        app.MapPost("/api/imaging/new/{id}/remove", RemoveNewComputer);
        app.MapBootStartApi();
    }

    private static IResult Show(HttpContext context, BootMedia media)
    {
        if (!JobPermissions.CanSee(context))
        {
            return Access.NotAllowed();
        }

        var made = media.Ready(ServerAddresses.InUse(context));
        var canManage = Access.Can(context, Permissions.JobsManage);
        return Results.Ok(new
        {
            server = Environment.MachineName,
            supported = media.Supported,
            adk = media.HasAdk,
            https = media.HasKey,
            step = media.Step,
            problem = media.Problem,
            ready = made is not null,
            made = made?.Made,
            iso = made?.IsoSize,
            wim = made?.WimSize,
            canManage,
            canUsb = canManage && Access.Can(context, Permissions.Drives),
        });
    }

    private static IResult InstallAdk(HttpContext context, BootMedia media, Confirmations confirm, ActivityLog log)
    {
        if (RefuseChange(context, confirm) is { } refused)
        {
            return refused;
        }

        var record = Recorder(
            context,
            log,
            "boot.adk",
            "Installed the Windows ADK on this server",
            "Could not install the Windows ADK on this server");
        return Started(media.InstallAdk(record));
    }

    private static IResult Make(HttpContext context, BootMedia media, ConsoleNames names, Confirmations confirm, ActivityLog log)
    {
        if (RefuseChange(context, confirm) is { } refused)
        {
            return refused;
        }

        var record = Recorder(context, log, "boot.make", "Made the boot media", "Could not make the boot media");
        return Started(media.Build(ServerAddresses.All(context, names), record));
    }

    // it ends long after the request did, so who asked is read now
    private static Action<string?> Recorder(HttpContext context, ActivityLog log, string action, string worked, string failed)
    {
        var who = ActivityLog.Who(context);
        var address = ActivityLog.Address(context);
        return problem =>
        {
            if (problem is null)
            {
                log.Record(who, address, "clients", action, worked, "ok");
            }
            else
            {
                log.Record(who, address, "clients", action, failed, "failed", problem);
            }
        };
    }

    private static IResult Started(string? problem) => problem is null ? Results.Accepted() : Results.Conflict(new { error = problem });

    private static IResult Download(string what, HttpContext context, BootMedia media, ActivityLog log)
    {
        if (!Access.Can(context, Permissions.JobsManage))
        {
            return Access.NotAllowed();
        }
        if (media.Ready(null) is null)
        {
            return Results.NotFound(new { error = "The boot media has not been made yet." });
        }

        var path = what switch
        {
            "iso" => media.Iso,
            "iso2023" => media.Iso2023,
            _ => media.Wim,
        };
        log.Record(context, "clients", "boot.download", what == "wim" ? "Downloaded the boot image" : "Downloaded the boot media ISO");
        return Results.File(path, "application/octet-stream", Path.GetFileName(path), enableRangeProcessing: true);
    }

    private static IResult MakeUsbDrive(UsbForm form, HttpContext context, BootMedia media, Tools tools, DeviceJobs jobs)
    {
        if (Access.RefuseUnless(context, Permissions.JobsManage) is { } notAllowed)
        {
            return notAllowed;
        }

        // the letter goes into a script, so nothing else gets through here
        var drive = form.Drive?.Trim().ToUpperInvariant() ?? "";
        var isDrive = drive.Length == 2 && drive[0] is >= 'D' and <= 'Z' && drive[1] == ':';
        if (!isDrive || form.Size is not > 0)
        {
            return Results.BadRequest(new { error = "Select a USB drive." });
        }

        // Drives on that computer, and Confirm it's you
        var computer = tools.On(form.Client ?? "", context, Tool.Drives);
        if (computer.Refuse(change: true) is { } refused)
        {
            return refused;
        }
        if (media.Ready(ServerAddresses.InUse(context)) is not { } made)
        {
            return Results.Conflict(new { error = "The boot media has not been made yet." });
        }

        var iso = new BootDownload(made.Servers, media.Ticket(), made.IsoHash);
        var step = UsbScript.Step(drive, form.Size.Value, both: form.Only2023 is not true, iso);
        var job = computer.StartJob(jobs, step, JobLife);
        computer.Log("boot.usb", $"Started making a boot USB drive on {drive} of {computer.Name}");
        computer.Note(step.Title, "Runs as a job.");
        return Results.Ok(new { job = job.Id });
    }

    private static IResult RemoveNewComputer(string id, HttpContext context, NewComputers waiting, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
        {
            return refused;
        }
        if (waiting.Remove(id) is not { } removed)
        {
            return Results.NotFound(new { error = "That computer is no longer in the list." });
        }

        log.Record(context, "clients", "boot.remove", $"Removed the new computer {Words(removed)} from the list", target: Words(removed));
        return Results.Ok();
    }

    private static IResult? RefuseChange(HttpContext context, Confirmations confirm) =>
        Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context);

    /// <summary>a new computer has no name yet, so its serial number and model</summary>
    internal static string Words(NewComputer computer)
    {
        var serial = computer.Serial.Length == 0 ? "a computer with no serial number" : $"serial {computer.Serial}";
        return computer.Kind.Length == 0 ? serial : $"{serial} ({computer.Kind})";
    }
}

/// <summary>Size is what the list showed, so it can't be another drive by now. Only2023 is for computers that need the 2023 certificate</summary>
public sealed record UsbForm(string? Client, string? Drive, long? Size, bool? Only2023 = null);
