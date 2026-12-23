namespace RabbidLab.Server;

/// <summary>Imaging's boot media and new computers. Making and downloading the media takes Manage jobs; a USB drive takes Drives on the computer it is in. A computer started from it says so under /api/imaging/start, with no sign-in.</summary>
public static class BootApi
{
    /// <summary>What the boot media asks for, open to anyone: it carries no password, and all it can do is wait in the list.</summary>
    public const string Start = "/api/imaging/start";

    public static void MapBootApi(this WebApplication app)
    {
        app.MapGet("/api/imaging/boot", (HttpContext context, BootMedia media, ConsoleNames names) =>
        {
            if (!Sees(context))
            {
                return Access.NotAllowed();
            }
            var made = media.Ready(Address(context));
            return Results.Ok(new
            {
                server = Environment.MachineName, supported = media.Supported, adk = media.HasAdk, https = media.HasKey, step = media.Step, problem = media.Problem,
                ready = made is not null, made = made?.Made, iso = made?.IsoSize, wim = made?.WimSize,
                canManage = Access.Can(context, Permissions.JobsManage), canUsb = Access.Can(context, Permissions.JobsManage) && Access.Can(context, Permissions.Drives),
            });
        });

        app.MapPost("/api/imaging/boot/adk", (HttpContext context, BootMedia media, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var (who, from) = (ActivityLog.Who(context), ActivityLog.Address(context));
            var problem = media.InstallAdk(why => log.Record(who, from, "clients", "boot.adk", why is null ? "Installed the Windows ADK on this server" : "Could not install the Windows ADK on this server", why is null ? "ok" : "failed", why));
            return problem is null ? Results.Accepted() : Results.Conflict(new { error = problem });
        });

        app.MapPost("/api/imaging/boot/make", (HttpContext context, BootMedia media, ConsoleNames names, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var (who, from) = (ActivityLog.Who(context), ActivityLog.Address(context));
            var problem = media.Build(Servers(context, names), why => log.Record(who, from, "clients", "boot.make", why is null ? "Made the boot media" : "Could not make the boot media", why is null ? "ok" : "failed", why));
            return problem is null ? Results.Accepted() : Results.Conflict(new { error = problem });
        });

        app.MapGet("/api/imaging/boot/{what:regex(^(iso|iso2023|wim)$)}", (string what, HttpContext context, BootMedia media, ActivityLog log) =>
        {
            if (!Access.Can(context, Permissions.JobsManage))
            {
                return Access.NotAllowed();
            }
            if (media.Ready(null) is null)
            {
                return Results.NotFound(new { error = "The boot media has not been made yet." });
            }
            log.Record(context, "clients", "boot.download", what == "wim" ? "Downloaded the boot image" : "Downloaded the boot media ISO");
            var file = what switch { "iso" => media.Iso, "iso2023" => media.Iso2023, _ => media.Wim };
            return Results.File(file, "application/octet-stream", Path.GetFileName(file), enableRangeProcessing: true);
        });

        // Writes the media to a USB drive in a computer with the client, as a job there.
        app.MapPost("/api/imaging/boot/usb", (UsbForm form, HttpContext context, BootMedia media, ConsoleNames names, Clients clients, ClientCommands commands, DeviceJobs jobs, ActivityLog log, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.JobsManage) is { } notAllowed)
            {
                return notAllowed;
            }
            var drive = form.Drive?.Trim().ToUpperInvariant() ?? "";
            if (drive.Length != 2 || drive[0] is < 'D' or > 'Z' || drive[1] != ':' || form.Size is not > 0)
            {
                return Results.BadRequest(new { error = "Select a USB drive." });
            }
            var (c, refused) = ToolsApi.Check(context, form.Client ?? "", Permissions.Drives, true, clients, commands, ToolsApi.MoreFrom);
            if (refused is not null)
            {
                return refused;
            }
            if (media.Ready(Address(context)) is not { } made)
            {
                return Results.Conflict(new { error = "The boot media has not been made yet." });
            }
            var step = BootMedia.UsbStep(drive, form.Size.Value, form.Only2023 is not true, made.Servers, media.Ticket(), made.IsoHash);
            var job = jobs.Add(ActivityLog.Who(context), DeviceJobs.Script, step.Title, [step], [c!], TimeSpan.FromHours(1));
            log.Record(context, "clients", "boot.usb", $"Started making a boot USB drive on {drive} of {c!.Computer}");
            activity.Note(c.Id, DeviceActivity.Task, step.Title, "Runs as a job.", ToolsApi.By(context));
            return Results.Ok(new { job = job.Id });
        });

        app.MapGet("/api/imaging/new", (HttpContext context, NewComputers waiting) => !Sees(context) ? Access.NotAllowed() : Results.Ok(waiting.All().Select(c => new
        {
            id = c.Id, serial = c.Serial, maker = c.Maker, model = c.Model, mac = c.Mac, memory = c.Memory, via = c.Via, address = c.Address, started = c.Started, heard = c.Heard, here = waiting.Here(c),
        })));

        app.MapPost("/api/imaging/new/{id}/remove", (string id, HttpContext context, NewComputers waiting, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
            {
                return refused;
            }
            if (waiting.Remove(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That computer is no longer in the list." });
            }
            log.Record(context, "clients", "boot.remove", $"Removed the new computer {Words(gone)} from the list");
            return Results.Ok();
        });

        // A computer started from the boot media: who it is, then every few seconds that it is still there.
        app.MapPost($"{Start}/hello", (HelloForm form, HttpContext context, NewComputers waiting, HelloLimiter limiter, ActivityLog log) =>
        {
            var from = ActivityLog.Address(context);
            if (!limiter.Take(from))
            {
                return Results.Json(new { error = "Too many tries from this address. Wait a few minutes." }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            if (waiting.Hello(form, Addresses.Normal(from) ?? from) is not { } c)
            {
                return Results.Json(new { error = "Too many computers are waiting. Remove some under Imaging, New computers." }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            log.Record("Boot media", from, "clients", "boot.hello", $"{Words(c)} started from the boot media and is waiting", "ok");
            return Results.Ok(new { id = c.Id, secret = c.Secret });
        });
        app.MapPost($"{Start}/still", (StillForm form, NewComputers waiting) => waiting.Still(form) is { } state ? Results.Ok(new { state }) : Results.NotFound());

        // The ISO for a computer making a USB drive, with its job's ticket.
        app.MapGet($"{Start}/media/{{ticket}}", (string ticket, BootMedia media) =>
            media.Admits(ticket) && File.Exists(media.Iso) ? Results.File(media.Iso, "application/octet-stream", enableRangeProcessing: true) : Results.NotFound());
    }

    internal static bool Sees(HttpContext context) => Access.Can(context, Permissions.JobsView) || Access.Can(context, Permissions.JobsManage);

    private static string Words(NewComputer c)
    {
        var model = string.Join(' ', new[] { c.Maker, c.Model }.OfType<string>());
        var serial = c.Serial.Length == 0 ? "a computer with no serial number" : $"serial {c.Serial}";
        return model.Length == 0 ? serial : $"{serial} ({model})";
    }

    // The address this browser uses, when another computer could use it too.
    internal static string? Address(HttpContext context)
    {
        var host = context.Request.Host;
        return context.Request.Scheme != "https" || !host.HasValue || host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || System.Net.IPAddress.TryParse(host.Host.Trim('[', ']'), out var ip) && System.Net.IPAddress.IsLoopback(ip) ? null : $"https://{host.Value!.ToLowerInvariant()}";
    }

    // Every address a new computer may reach this server at, tried in order: the one in use now, the names added in Settings, this computer's names, then its IP addresses.
    private static List<string> Servers(HttpContext context, ConsoleNames names)
    {
        var port = context.Request.Host.Port ?? 443;
        var machine = Environment.MachineName.ToLowerInvariant();
        var domain = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName.ToLowerInvariant();
        List<string> hosts = [.. names.All().Select(n => n.Full), .. domain.Length > 0 ? new[] { $"{machine}.{domain}" } : [], machine, .. ConsoleNames.Ips()];
        return [.. new[] { Address(context) }.OfType<string>().Concat(hosts.Select(h => port == 443 ? $"https://{h.ToLowerInvariant()}" : $"https://{h.ToLowerInvariant()}:{port}")).Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}

/// <summary>A USB drive to make: the computer it is in, its letter, its size as the list showed it, and whether it is only for computers that need the 2023 certificate.</summary>
public sealed record UsbForm(string? Client, string? Drive, long? Size, bool? Only2023 = null);
