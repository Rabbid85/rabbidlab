namespace RabbidLab.Server;

/// <summary>Allow is for an hour. With Now the client uninstalls itself</summary>
public sealed record RemovalForm(bool Allow, bool Now);

public sealed record ClientSettingsForm(bool? Approve = null);

/// <summary>what people do with the computers in Devices. The clients themselves use CheckInApi</summary>
public static class ClientsApi
{
    public static void MapClientsApi(this WebApplication app)
    {
        app.MapGet("/api/clients", List);
        app.MapGet("/api/clients/gone", ListDecommissioned);
        app.MapGet("/api/clients/here", ThisComputer);
        app.MapPost("/api/clients/{id}/approve", Approve);
        app.MapPost("/api/clients/{id}/reject", Reject);
        app.MapPost("/api/clients/{id}/allow", Allow);
        app.MapPost("/api/clients/{id}/remove", Remove);
        app.MapPost("/api/clients/{id}/decommission", Decommission);
        app.MapPost("/api/clients/{id}/recommission", Recommission);
        app.MapPost("/api/clients/{id}/removal", SetRemoval);
        app.MapPost("/api/clients/{id}/code", ShowCode);
        app.MapPost("/api/clients/{id}/problems/clear", ClearProblems);
        app.MapGet("/api/clients/settings", Settings);
        app.MapPost("/api/clients/settings", SaveSettings);
        app.MapPost("/api/clients/install-here", InstallHere);
        app.MapGet("/api/clients/policy", PolicyTemplate);
    }

    private static IResult List(
        HttpContext context,
        Clients clients,
        Inventories inventories,
        DeviceGroups groups,
        DevicePolicies policies,
        ClientRollout rollout)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var turnOf = rollout.View();
        var computers = clients.All().Where(client => CanSee(context, client)).Select(client =>
        {
            var update = turnOf(client);
            var isOnItsWay = update is ClientRollout.Turn or ClientRollout.Updating;
            var isPicked = client.Group is not null;
            return new
            {
                id = client.Id,
                computer = client.Computer,
                rejected = client.Rejected,
                rejectedBy = client.Rejected is null ? null : client.RejectedBy,
                os = client.Os,
                version = client.Version,
                user = client.User,
                address = Addresses.Normal(client.Address) ?? client.Address,
                joined = client.Joined,
                lastSeen = client.LastSeen,
                approved = client.Approved,
                approvedBy = client.ApprovedBy,
                online = clients.IsOnline(client),
                behind = ClientRollout.IsBehind(client.Version) && !isOnItsWay,
                update,
                newest = update is null ? null : Product.ClientVersion,
                removalUntil = clients.RemovalUntil(client),
                uninstalling = client.Uninstall,
                inventory = InventoryApi.Summary(inventories.Get(client.Id)),
                group = groups.Of(client),
                groupAuto = DeviceGroups.Auto(client),
                policy = policies.For(client).Id,
                groupBy = isPicked ? client.GroupBy : null,
                groupAt = isPicked ? client.GroupAt : null,
                groupWhy = isPicked ? client.GroupWhy : null,
                winServer = DeviceGroups.IsWindowsServer(client),
                thisServer = NetBlocks.ThisServer(client),
                blocked = NetBlocks.View(client),
                canBlock = NetBlocks.Can(client),
                dc = client.Dc,
                problems = (client.Problems ?? []).Select(problem => new
                {
                    area = problem.Area,
                    message = problem.Message,
                    first = problem.First,
                    at = problem.At,
                    count = problem.Count,
                }),
            };
        });
        return Results.Ok(computers);
    }

    private static IResult ListDecommissioned(HttpContext context, Clients clients, Inventories inventories, DeviceGroups groups)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var computers = clients.Gone().Where(client => DeviceGroups.Can(context, Permissions.SeatsView, client)).Select(client => new
        {
            id = client.Id,
            computer = client.Computer,
            os = client.Os,
            version = client.Version,
            lastSeen = client.LastSeen,
            joined = client.Joined,
            group = groups.Of(client),
            decommissioned = client.Decommissioned,
            by = client.DecommissionedBy,
            left = client.Left,
            inventory = InventoryApi.Summary(inventories.Get(client.Id)),
        });
        return Results.Ok(computers);
    }

    // the computer the page is open on, and what it needs to get connected
    private static IResult ThisComputer(HttpContext context, Clients clients, IConfiguration config, INamesCertificate certificates)
    {
        var address = Addresses.Normal(ActivityLog.Address(context));

        // old offline entries can have the same address
        var client = address is null ? null : clients.All()
            .Where(c => Addresses.Normal(c.Address) == address)
            .OrderByDescending(clients.IsOnline)
            .ThenByDescending(c => c.LastSeen)
            .FirstOrDefault();
        var seat = client is null ? null : new
        {
            id = client.Id,
            computer = client.Computer,
            approved = client.Approved is not null,
            online = clients.IsOnline(client),
        };

        var host = context.Request.Host;
        var certificate = certificates.For(host.Host);
        return Results.Ok(new
        {
            seat,
            thisServer = Addresses.OnServer(context.Connection.RemoteIpAddress),
            msi = File.Exists(ClientFiles.Msi),
            server = $"{context.Request.Scheme}://{host}",
            // clients before 1.1.150 pin the certificate, newer ones the key
            fingerprint = certificate is null ? ClientFiles.Fingerprint(config) : ClientFiles.Fingerprint(certificate),
            key = ClientFiles.KeyFingerprint(config),
            version = Product.ClientVersion,
        });
    }

    private static IResult Approve(
        string id, HttpContext context, Clients clients, Workflows workflows, ActivityLog log, DeviceActivity activity)
    {
        if (Refuse(context, clients, id, Permissions.SeatsApprove) is { } refused)
        {
            return refused;
        }

        if (clients.Approve(id, ActivityLog.DisplayName(context)) is not { } client)
        {
            return DeviceGroups.Gone();
        }

        log.Record(context, "clients", "client.approve", $"Approved {client.Computer}", target: client.Computer);
        activity.Note(client.Id, DeviceActivity.Link, "Approved", "Connected to the lab.", client.ApprovedBy);
        workflows.Happened(Workflows.Approved, client);
        return Results.Ok();
    }

    private static IResult Reject(string id, HttpContext context, Clients clients, ActivityLog log, DeviceActivity activity)
    {
        if (Refuse(context, clients, id, Permissions.SeatsReject) is { } refused)
        {
            return refused;
        }

        if (clients.Reject(id, ActivityLog.DisplayName(context)) is not { } client)
        {
            return NotFound("That computer is no longer pending approval.");
        }

        var detail = "Its client is told at its next try. It stays in Devices as rejected";
        log.Record(context, "clients", "client.reject", $"Rejected {client.Computer}", "ok", detail, target: client.Computer);
        activity.Note(client.Id, DeviceActivity.Link, "Rejected", "Not let in to the lab.", client.RejectedBy);
        return Results.Ok();
    }

    private static IResult Allow(string id, HttpContext context, Clients clients, ActivityLog log, DeviceActivity activity)
    {
        if (Refuse(context, clients, id, Permissions.SeatsReject) is { } refused)
        {
            return refused;
        }

        if (clients.Allow(id) is not { } client)
        {
            return NotFound("That computer is no longer rejected.");
        }

        log.Record(
            context,
            "clients",
            "client.allow",
            $"Allowed {client.Computer} again",
            "ok",
            "It is pending approval",
            target: client.Computer);
        activity.Note(client.Id, DeviceActivity.Link, "Allowed again", "Pending approval.", ActivityLog.DisplayName(context));
        return Results.Ok();
    }

    // everything we kept about it goes too
    private static IResult Remove(
        string id,
        HttpContext context,
        Clients clients,
        Installs installs,
        ClientCommands commands,
        Inventories inventories,
        DeviceJobs jobs,
        Fields fields,
        ActivityLog log,
        DeviceActivity activity)
    {
        if (Refuse(context, clients, id, Permissions.SeatsRemove) is { } refused)
        {
            return refused;
        }

        if (WhyNotNow(clients, installs, id, "remove it") is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        if ((clients.Remove(id) ?? clients.RemoveGone(id)) is not { } client)
        {
            return DeviceGroups.Gone();
        }

        commands.Forget(client.Id);
        inventories.Forget(client.Id);
        jobs.Forget(client.Id);
        fields.Forget(client.Id);
        activity.Forget(client.Id);
        log.Record(context, "clients", "client.remove", $"Removed {client.Computer}", target: client.Computer);
        return Results.Ok();
    }

    private static IResult Decommission(
        string id,
        HttpContext context,
        Clients clients,
        Installs installs,
        ClientCommands commands,
        ActivityLog log,
        DeviceActivity activity)
    {
        if (Refuse(context, clients, id, Permissions.SeatsDecommission) is { } refused)
        {
            return refused;
        }

        if (WhyNotNow(clients, installs, id, "decommission it") is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        if (clients.Decommission(id, ActivityLog.DisplayName(context)) is not { } client)
        {
            return NotFound("That computer is not an approved computer in Devices.");
        }

        commands.Forget(client.Id);
        var online = clients.IsOnline(client);
        var when = online ? "Its client uninstalls at its next check-in" : "Its client uninstalls when the computer is next on";
        log.Record(context, "clients", "client.decommission", $"Decommissioned {client.Computer}", "ok", when, target: client.Computer);
        activity.Note(
            client.Id,
            DeviceActivity.Link,
            "Decommissioned",
            "Its client is told to uninstall. What is kept about it stays.",
            client.DecommissionedBy);
        return Results.Ok(new { online });
    }

    private static IResult Recommission(string id, HttpContext context, Clients clients, ActivityLog log, DeviceActivity activity)
    {
        if (Refuse(context, clients, id, Permissions.SeatsDecommission) is { } refused)
        {
            return refused;
        }

        if (clients.Recommission(id) is not { } client)
        {
            return NotFound("That computer is no longer decommissioned.");
        }

        if (client.Left is not null)
        {
            var install = "Install the client on it again to bring it back; it then waits for approval with its history.";
            return Results.Conflict(new { error = $"The client on {client.Computer} has been told to uninstall. {install}" });
        }

        log.Record(
            context,
            "clients",
            "client.recommission",
            $"Recommissioned {client.Computer}",
            "ok",
            "Its client stays installed",
            target: client.Computer);
        activity.Note(
            client.Id,
            DeviceActivity.Link,
            "Recommissioned",
            "Back in Devices. Its client was not uninstalled.",
            ActivityLog.DisplayName(context));
        return Results.Ok();
    }

    private static IResult SetRemoval(
        string id, RemovalForm form, HttpContext context, Clients clients, ActivityLog log, DeviceActivity activity)
    {
        if (Refuse(context, clients, id, Permissions.SeatsRemove) is { } refused)
        {
            return refused;
        }

        if (form.Allow && WhyBlocked(clients, id, "uninstall its client") is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        if (clients.AllowRemoval(id, form.Allow, form.Now) is not { } client)
        {
            return DeviceGroups.Gone();
        }

        RecordRemoval(context, client, form, log, activity);
        return Results.Ok(new { removalUntil = clients.RemovalUntil(client), uninstalling = client.Uninstall });
    }

    private static void RecordRemoval(HttpContext context, Client client, RemovalForm form, ActivityLog log, DeviceActivity activity)
    {
        var action = "client.removal.lock";
        var text = $"Locked uninstalling the client on {client.Computer}";
        var title = "Uninstall locked";
        string? detail = null;
        if (form is { Allow: true, Now: true })
        {
            action = "client.uninstall";
            text = $"Sent an uninstall command to the client on {client.Computer}";
            title = "Uninstall command sent";
            detail = "The client uninstalls at its next check-in.";
        }
        else if (form.Allow)
        {
            action = "client.removal.allow";
            text = $"Allowed uninstalling the client on {client.Computer} for one hour";
            title = "Uninstall allowed";
            detail = "For one hour.";
        }

        log.Record(context, "clients", action, text, target: client.Computer);
        activity.Note(client.Id, DeviceActivity.Task, title, detail, ActivityLog.DisplayName(context));
    }

    private static IResult ShowCode(string id, HttpContext context, Clients clients, ActivityLog log)
    {
        if (Refuse(context, clients, id, Permissions.SeatsRemove) is { } refused)
        {
            return refused;
        }

        if (clients.Reveal(id) is not var (client, code))
        {
            return DeviceGroups.Gone();
        }

        log.Record(context, "clients", "client.code.show", $"Viewed the uninstall code for {client.Computer}", target: client.Computer);
        return Results.Ok(new { code, held = client.CodeHeld });
    }

    private static IResult ClearProblems(string id, HttpContext context, Clients clients, ActivityLog log)
    {
        if (Refuse(context, clients, id, Permissions.SeatsActions) is { } refused)
        {
            return refused;
        }

        if (clients.ClearProblems(id) is not { } client)
        {
            return DeviceGroups.Gone();
        }

        log.Record(context, "clients", "client.problems.clear", $"Cleared the errors on {client.Computer}", target: client.Computer);
        return Results.Ok();
    }

    private static IResult Settings(HttpContext context, Clients clients, IConfiguration config)
    {
        if (!Access.Can(context, Permissions.SeatsAdd))
        {
            return Access.NotAllowed();
        }

        return Results.Ok(new
        {
            approve = clients.Waits,
            fingerprint = ClientFiles.KeyFingerprint(config),
            msi = File.Exists(ClientFiles.Msi),
            policy = File.Exists(ClientFiles.Policy),
            version = Product.ClientVersion,
        });
    }

    private static IResult SaveSettings(ClientSettingsForm form, HttpContext context, Clients clients, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
        {
            return refused;
        }

        if (form.Approve is { } approve)
        {
            clients.SetApprove(approve);
            var text = approve ? "Enabled approval for new computers" : "Disabled approval for new computers";
            log.Record(context, "clients", "client.settings", text);
        }
        return Results.Ok();
    }

    // the server gets a client of its own, so it's in Devices like the rest
    private static IResult InstallHere(
        HttpContext context, Clients clients, IConfiguration config, IHereClient installer, ActivityLog log, ILogger<HereClient> logger)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsAdd) is { } refused)
        {
            return refused;
        }

        if (!OperatingSystem.IsWindows() || Product.InContainer)
        {
            return Results.BadRequest(new { error = "The client requires Windows. This server is not running Windows." });
        }

        var name = Environment.MachineName;
        if (clients.All().Any(NetBlocks.ThisServer))
        {
            return Results.Conflict(new { error = $"The client is already installed on {name}. It is listed under Devices." });
        }

        if (!File.Exists(ClientFiles.Msi))
        {
            return NotFound(ClientFiles.NoInstaller);
        }

        // the key is pinned, so localhost is fine
        var server = $"https://localhost:{context.Request.Host.Port ?? 443}";
        var who = ActivityLog.Who(context);
        var address = ActivityLog.Address(context);
        log.Record(context, "clients", "client.install-here", $"Started installing the client on this server ({name})", target: name);
        _ = Task.Run(async () =>
        {
            var code = await installer.Install(server, ClientFiles.KeyFingerprint(config), CancellationToken.None);

            // 3010 is fine too, it only wants a restart
            if (code is 0 or 3010)
            {
                log.Record(
                    who,
                    address,
                    "clients",
                    "client.install-here",
                    $"Installed the client on this server ({name})",
                    "ok",
                    target: name);
                return;
            }

            var ended = code is null ? "did not start" : $"exited with code {code}";
            var where = "See the install log in the Logs folder of the data folder.";
            var text = $"Could not install the client on {name}: msiexec {ended}. {where}";
            log.Record(who, address, "clients", "client.install-here", text, "failed", target: name);
            logger.LogWarning("The client didn't install on this server: msiexec ended with {Code}", code);
        });
        return Results.Accepted();
    }

    private static IResult PolicyTemplate(HttpContext context)
    {
        if (!Access.Can(context, Permissions.SeatsAdd))
        {
            return Access.NotAllowed();
        }

        return File.Exists(ClientFiles.Policy)
            ? Results.File(ClientFiles.Policy, "application/zip", $"RabbidLab-Client-Policy-{Product.Version}.zip")
            : Results.NotFound();
    }

    // waiting and rejected ones are only for people who can see new computers
    private static bool CanSee(HttpContext context, Client client)
    {
        var permission = client.Approved is null ? Permissions.SeatsNew : Permissions.SeatsView;
        return DeviceGroups.Can(context, permission, client);
    }

    private static IResult? Refuse(HttpContext context, Clients clients, string id, string permission)
    {
        if (Access.RefuseUnless(context, permission) is { } refused)
        {
            return refused;
        }

        var client = clients.Find(id) ?? clients.FindGone(id);
        return client is null ? null : DeviceGroups.Refuse(context, permission, [client]);
    }

    private static string? WhyNotNow(Clients clients, Installs installs, string id, string what)
    {
        if (WhyBlocked(clients, id, what) is { } blocked)
        {
            return blocked;
        }

        var isInstalling = installs.Busy().Contains(id);
        return isInstalling ? $"Windows is being installed on {clients.Find(id)?.Computer}. Wait for it to finish." : null;
    }

    // it would stay cut off, with nothing left here to unblock it
    private static string? WhyBlocked(Clients clients, string id, string what)
    {
        var client = clients.Find(id);
        return client?.Blocked is null ? null : $"{client.Computer}'s network is blocked. Unblock it first, then {what}.";
    }

    private static IResult NotFound(string error) => Results.NotFound(new { error });
}
