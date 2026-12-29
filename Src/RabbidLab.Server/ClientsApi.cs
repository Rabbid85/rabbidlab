using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Client-side endpoints (join with the server address, then check in with id and secret) and admin-side ones (the clients, and whether new ones wait for approval).</summary>
public static class ClientsApi
{
    /// <summary>The scheme a client signs its check-ins with: Authorization: RabbidLab-Client id:secret.</summary>
    public const string Scheme = "RabbidLab-Client";

    public static void MapClientsApi(this WebApplication app)
    {
        app.Lifetime.ApplicationStopping.Register(() => app.Services.GetRequiredService<Clients>().Flush());

        // Anyone can join; new computers wait to be let in. Joins are limited per address so nobody can flood the list.
        app.MapPost("/api/clients/join", (JoinForm form, HttpContext context, Clients clients, JoinLimiter limiter, ActivityLog log, Workflows workflows, DeviceActivity activity, Installs installs) =>
        {
            var from = ActivityLog.Address(context);
            if (!limiter.Take(from))
            {
                return Results.Json(new { error = "Too many connection attempts from this address. Wait a few minutes and try again." }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            var computer = form.Computer?.Trim() ?? "";
            if (computer.Length is 0 or > 64)
            {
                limiter.GiveBack(from); // not a join
                return Results.BadRequest(new { error = "Computer name is required." });
            }
            // The first start of a Windows that Rabbid Lab installed (InstallsApi.cs): the install was approved, so the computer is.
            if (installs.ForJoin(form.Ticket) is { } order && (order.State != Installs.Done || clients.Find(order.Client!) is { Fresh: true }))
            {
                return InstallsApi.Joined(context, order, form) is var (installed, itsSecret) ? Results.Ok(new { id = installed.Id, secret = itsSecret, approved = true, version = Product.ClientVersion })
                    : Results.Json(new { error = "Devices is full. Remove some computers first." }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            // This server's own client (Install the client here) is approved at once: it joins from this computer under its own name, with the proof only SYSTEM or an administrator here can give.
            var self = Addresses.OnServer(context.Connection.RemoteIpAddress) && string.Equals(computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase) && Proven(form.Proof);
            var gone = clients.Gone().Any(c => string.Equals(c.Computer, computer, StringComparison.OrdinalIgnoreCase)); // decommissioned: it comes back as itself
            var (client, secret, problem, again) = clients.Join(computer, form.Os, form.Version, from, self);
            if (client is null)
            {
                // A rejected computer is told so, and its client stops asking. Anything else is the list being full.
                return problem == Clients.RejectedText ? Results.Json(new { error = problem, rejected = true }, statusCode: StatusCodes.Status403Forbidden)
                    : Results.Json(new { error = problem }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            // A client that keeps joining and never checks in is one line in the log, one alert and one run of a workflow, not one for every try.
            if (again)
            {
                return Results.Ok(new { id = client.Id, secret, approved = client.Approved is not null, version = Product.ClientVersion });
            }
            var anew = gone ? " again after it was decommissioned" : "";
            log.Record($"The client on {computer}", from, "clients", "client.join", client.Approved is null ? $"{computer} connected{anew} and is pending approval" : $"{computer} connected{anew}", "ok");
            activity.Note(client.Id, DeviceActivity.Link, gone ? "Client installed again" : "Client connected", client.Approved is null ? "Pending approval." : "Approved automatically.");
            workflows.Happened(Workflows.Approved, client); // only when computers join without approval
            return Results.Ok(new { id = client.Id, secret, approved = client.Approved is not null, version = Product.ClientVersion });
        });

        // The server vouches for the HTTPS key it serves now, signed with its identity key, so a client whose pinned fingerprint no longer matches can accept the new one unattended. The client's nonce is in the signature (no replay), and the key in it must be the one the client saw.
        app.MapPost("/api/clients/vouch", (VouchForm form, HttpContext context, IConfiguration config, ServerIdentity identity, VouchLimiter limiter) =>
        {
            // Anyone may ask, and each answer is a signature: limited per address so nobody can keep the server busy signing.
            if (!limiter.Take(ActivityLog.Address(context)))
            {
                return Results.Json(new { error = "Too many requests from this address. Wait a few minutes and try again." }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            var nonce = form.Nonce?.Trim() ?? "";
            if (nonce.Length is < 32 or > 128 || ClientFiles.KeyFingerprint(config) is not { } tls)
            {
                return Results.BadRequest(new { error = "No vouch for this request." });
            }
            var (modulus, exponent) = identity.Public();
            return Results.Ok(new { modulus, exponent, tls, sig = identity.Sign(nonce, tls) });
        });

        app.MapPost("/api/clients/checkin", (CheckInForm form, HttpContext context, Clients clients, ActivityLog log, Workflows workflows, ServerIdentity identity, SettingsStore settings, HelpRequests help, Inventories inventories, DeviceActivity activity, Watching watching, DevicePolicies policies, IConfiguration config, ClientRollout rollout) =>
        {
            // Away until now: its client had stopped, or it hadn't checked in for a while.
            var before = Credentials(context) is (var asking, _) && clients.Find(asking) is { Approved: not null } known
                ? (Online: clients.IsOnline(known), known.Version, Seen: known.Stopped ?? known.LastSeen, Stopped: known.Stopped is not null) : ((bool Online, string? Version, DateTime Seen, bool Stopped)?) null;
            var away = before is { Online: false };
            var used = DateTime.TryParse(form.CodeUsed, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at.ToUniversalTime() : (DateTime?) null;
            // A decommissioned computer: its client is told to uninstall, every time it asks, and nothing else is taken from it.
            if (Credentials(context) is (var goneId, var goneSecret) && clients.Leaving(goneId, goneSecret, out var first) is { } leaving)
            {
                if (first)
                {
                    log.Record($"The client on {leaving.Computer}", ActivityLog.Address(context), "clients", "client.left", $"The client on {leaving.Computer} was told to uninstall", "ok", "It was decommissioned");
                    activity.Note(leaving.Id, DeviceActivity.Link, "Client told to uninstall", "The computer was decommissioned.");
                }
                var (m, e) = identity.Public();
                var last = policies.For(leaving);
                return Results.Ok(new { approved = false, version = form.Version, uninstall = true, code = leaving.CodeCheck, unlockAfterDays = last.Unlock, identity = new { modulus = m, exponent = e },
                    tls = ClientFiles.KeyFingerprint(config), lab = Lab(settings.Current), help = help.ForClient(last) });
            }
            if (Credentials(context) is not (var id, var secret)
                || clients.CheckIn(id, secret, form.Computer, form.Os, form.Version, form.User, ActivityLog.Address(context), form.Code, used, out var usedNow, out var renamed) is not { } c)
            {
                return Unknown();
            }
            if (renamed is var (from, taken))
            {
                var said = taken ? $"{from} now calls itself {c.Computer}, the name of another computer in Devices. Check it is the computer you think before you send it work."
                    : $"{from} now calls itself {c.Computer}.";
                log.Record($"The client on {c.Computer}", ActivityLog.Address(context), "clients", "client.renamed", $"Computer renamed from {from} to {c.Computer}", taken ? "warn" : "ok", taken ? said : null);
                activity.Note(c.Id, DeviceActivity.Task, "Computer renamed", said, c.User, bad: taken);
            }
            // What it says it is decides the group it gets by itself (DeviceGroups.cs), from its first check-in, before anyone lets it in.
            clients.Is(c.Id, form.Dc ?? c.Dc, form.Laptop ?? c.Laptop);
            if (usedNow)
            {
                log.Record($"The client on {c.Computer}", ActivityLog.Address(context), "clients", "client.code.used", $"Uninstall code used on {c.Computer}", "ok");
                activity.Note(c.Id, DeviceActivity.Task, "Uninstall code used", "Entered on the computer. Uninstalling is allowed for one hour.", c.User);
            }
            if (away)
            {
                workflows.CameOnline(c);
            }
            if (before is { } was)
            {
                // The new client may never have checked in, and then only the client itself knows it went back.
                var back = clients.WentBack(c.Id, form.Failed) ? form.Failed : DeviceActivity.RolledBack(was.Version, c.Version) ? was.Version : null;
                activity.CheckedIn(c, was.Version, was.Seen, was.Stopped, back);
                if (back is not null)
                {
                    log.Record($"The client on {c.Computer}", ActivityLog.Address(context), "clients", "client.rollback", $"Client on {c.Computer} rolled back from {back} to {c.Version}", "warn",
                        back == Product.ClientVersion ? $"No other computer gets client {back}. The next version is installed as usual." : null);
                }
            }
            var version = rollout.VersionFor(clients.Find(c.Id) ?? c, form.Failed, out var missing);
            if (missing is { } lost)
            {
                log.Record(Product.Title, null, "clients", "client.stopped", $"Client {Product.ClientVersion} stopped after {lost} computers did not check in again", "warn",
                    "They were given it more than an hour ago. No other computer gets it until they check in.");
            }
            // Errors its client ran into since its last check-in that got through.
            if (form.Problems is { Count: > 0 } problems && c.Approved is not null)
            {
                clients.AddProblems(c.Id, problems);
            }
            // Its drives as they are now, into its inventory, for the console and the disk alerts.
            if (form.Disks is { Count: > 0 } disks && c.Approved is not null)
            {
                inventories.SetDisks(c.Id, disks);
            }
            // Its network block: what it says of it against what is kept here, and what it is to do (NetBlocks).
            if (c.Approved is not null && form.Blocked is not null)
            {
                NetBlocks.CheckedIn(c, form, clients, log, activity, ActivityLog.Address(context));
            }
            var (block, blockWhy) = NetBlocks.Wanted(clients.Find(c.Id));
            // What its group's device policy sets for it (DevicePolicies.cs): the uninstall lock, Ask IT for help, and what its client does about watched programs.
            var policy = policies.For(clients.Find(c.Id) ?? c);
            // The identity's public half, which the client keeps while it trusts this server (ServerIdentity).
            var (modulus, exponent) = identity.Public();
            return Results.Ok(new
            {
                approved = c.Approved is not null,
                rejected = c.Rejected is not null, // it was turned away: its client stops asking, and looks again once a day in case it is allowed after all
                version, // the newest client when it is this computer's turn, or else the one it has (ClientRollout.cs)
                removalUntil = clients.RemovalUntil(c)?.ToString("o"),
                uninstall = clients.TakeUninstall(c.Id),
                code = c.CodeCheck,
                unlockAfterDays = policy.Unlock,
                identity = new { modulus, exponent },
                // This server's own key: a client joined without a fingerprint pins it when it is the key it saw, not a proxy's.
                tls = ClientFiles.KeyFingerprint(config),
                // The lab's name, accent and icon (Settings > Appearance) for the client window. The icon goes by hash; the client fetches lab-icon when it changes.
                lab = Lab(settings.Current),
                // Ask IT for help: on or off, how to reach IT, pictures of the screens (HelpRequests).
                help = help.ForClient(policy),
                // The watch list for this client, with a stamp that changes when the list does (Watching).
                watch = c.Approved is null ? null : watching.ForClient(c, policy.Watch),
                block, blockWhy,
            });
        });

        // The lab's icon for the client's window and tray icon, as Settings, Appearance has it (a PNG or SVG data URI).
        app.MapGet("/api/clients/lab-icon", (HttpContext context, Clients clients, SettingsStore settings) =>
            Caller(context, clients) is null ? Unknown() : Results.Ok(new { icon = settings.Current.LabIcon }));

        // Ask IT for help from an approved computer (HelpRequests): forwarded to the chosen notifications.
        app.MapPost("/api/clients/help", async (HelpForm form, HttpContext context, Clients clients, HelpRequests help, DevicePolicies policies, ActivityLog log, DeviceActivity activity, CancellationToken stop) =>
        {
            if (Caller(context, clients) is not { Approved: not null } c)
            {
                return Unknown();
            }
            var problem = await help.Send(c, form, policies.For(c), stop);
            var title = (form.Title ?? "").Trim();
            log.Record($"The client on {c.Computer}", ActivityLog.Address(context), "clients", "client.help",
                $"Help request from {c.Computer}: {(title.Length > 60 ? title[..60] + "…" : title)}", problem is null ? "ok" : "failed", problem);
            activity.Note(c.Id, DeviceActivity.Help, problem is null ? "Help request" : "Help request not sent",
                string.Join(". ", new[] { title.Length > 120 ? title[..120] + "…" : title, problem }.Where(s => !string.IsNullOrEmpty(s))), c.User, bad: problem is not null);
            return problem is null ? Results.Ok() : Results.Json(new { error = problem }, statusCode: StatusCodes.Status400BadRequest);
        });

        // Settings, Help requests.
        app.MapGet("/api/help-requests", (HttpContext context, HelpRequests help) =>
            Access.Can(context, Permissions.SeatsSettings) ? Results.Ok(help.View()) : Access.NotAllowed());

        app.MapPost("/api/help-requests", (HelpSettingsForm form, HttpContext context, HelpRequests help, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
            {
                return refused;
            }
            if (help.Save(form) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "client.help.settings", "Changed the help request settings");
            return Results.Ok(help.View());
        });

        app.MapPost("/api/help-requests/test", async (HttpContext context, HelpRequests help, CancellationToken stop) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
            {
                return refused;
            }
            var problem = await help.Test(context.User.Identity?.Name ?? "Someone", stop);
            return problem is null ? Results.Ok() : Results.BadRequest(new { error = problem });
        });

        // The client's service is stopping: show the computer Offline at once.
        app.MapPost("/api/clients/bye", (HttpContext context, Clients clients) =>
            Credentials(context) is (var id, var secret) && clients.Stopping(id, secret) ? Results.Ok() : Unknown());

        // The client's long-poll for its next order (ClientCommands). Approved computers only.
        app.MapPost("/api/clients/next", async (HttpContext context, Clients clients, ClientCommands commands, DeviceJobs jobs, IHostApplicationLifetime life) =>
        {
            if (Caller(context, clients) is not { } c)
            {
                return Unknown();
            }
            // Asking is being there: online between check-ins.
            clients.Seen(c.Id);
            // Let go when this server stops: a held request would keep it from stopping, for up to half a minute.
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, life.ApplicationStopping);
            if (c.Approved is null)
            {
                try
                {
                    await Task.Delay(ClientCommands.Hold, stop.Token);
                }
                catch (TaskCanceledException)
                {
                    // It went.
                }
                return Results.NoContent();
            }
            // A client that asks with ?jobs knows the order that says jobs wait for it (1.1.168 and later).
            Func<bool>? waiting = context.Request.Query.ContainsKey("jobs") ? () => jobs.Waits(c.Id) : null;
            return await commands.Next(c.Id, stop.Token, waiting, context.Request.IsHttps) is { } order ? Results.Ok(order) : Results.NoContent();
        });

        app.MapPost("/api/clients/done", (AccountAnswer answer, HttpContext context, Clients clients, ClientCommands commands) =>
            Caller(context, clients) is not { } c ? Unknown() : commands.Done(c.Id, answer) ? Results.Ok() : Results.NotFound());

        // The computer this page is open on: whether it's in Devices, and if not, what it needs to get there.
        app.MapGet("/api/clients/here", (HttpContext context, Clients clients, IConfiguration config, INamesCertificate named) =>
        {
            var here = Addresses.Normal(ActivityLog.Address(context));
            // The one checking in, when the address is listed more than once (an old entry left Offline, say).
            var seat = here is null ? null : clients.All().Where(c => Addresses.Normal(c.Address) == here).OrderByDescending(clients.IsOnline).ThenByDescending(c => c.LastSeen).FirstOrDefault();
            return Results.Ok(new
            {
                seat = seat is null ? null : new { id = seat.Id, computer = seat.Computer, approved = seat.Approved is not null, online = clients.IsOnline(seat) },
                thisServer = Addresses.OnServer(context.Connection.RemoteIpAddress), // the page is open on the server itself: nothing to connect
                msi = File.Exists(ClientFiles.Msi),
                server = $"{context.Request.Scheme}://{context.Request.Host}",
                // Clients pin the key fingerprint. The certificate fingerprint for this address is for clients before 1.1.150.
                fingerprint = named.For(context.Request.Host.Host) is { } shown ? ClientFiles.Fingerprint(shown) : ClientFiles.Fingerprint(config),
                key = ClientFiles.KeyFingerprint(config),
                version = Product.ClientVersion,
            });
        });

        // Computers that wait to be let in, and the ones turned away, are only for people who may see new computers. A computer in a group where their roles have no level is not listed at all.
        app.MapGet("/api/clients", (HttpContext context, Clients clients, Inventories inventories, DeviceGroups groups, DevicePolicies policies, ClientRollout rollout) =>
        {
            if (!Access.Can(context, Permissions.SeatsView))
            {
                return Access.NotAllowed();
            }
            var update = rollout.View();
            return Results.Ok(clients.All().Where(c => DeviceGroups.Can(context, c.Approved is not null ? Permissions.SeatsView : Permissions.SeatsNew, c)).Select(c => new
            {
                id = c.Id,
                computer = c.Computer,
                rejected = c.Rejected,
                rejectedBy = c.Rejected is null ? null : c.RejectedBy,
                os = c.Os,
                version = c.Version,
                user = c.User,
                address = Addresses.Normal(c.Address) ?? c.Address,
                joined = c.Joined,
                lastSeen = c.LastSeen,
                approved = c.Approved,
                approvedBy = c.ApprovedBy,
                online = clients.IsOnline(c),
                behind = Behind(c.Version) && update(c) is not (ClientRollout.Turn or ClientRollout.Updating),
                update = update(c), // where the newest client is for it (ClientRollout.cs)
                newest = update(c) is null ? null : Product.ClientVersion,
                removalUntil = clients.RemovalUntil(c),
                uninstalling = c.Uninstall,
                inventory = Summary(inventories.Get(c.Id)),
                // Its group, the one it would have by itself, and who put it there when someone did (DeviceGroups.cs).
                group = groups.Of(c),
                groupAuto = DeviceGroups.Auto(c),
                // The device policy it gets from its group (DevicePolicies.cs). Its name is shown to whoever may see that policy.
                policy = policies.For(c).Id,
                groupBy = c.Group is null ? null : c.GroupBy,
                groupAt = c.Group is null ? null : c.GroupAt,
                groupWhy = c.Group is null ? null : c.GroupWhy,
                winServer = c.Os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true, // it runs Windows Server: a role that gets to run things on it is asked about once more
                thisServer = NetBlocks.ThisServer(c), // this server, with the client on it too
                blocked = NetBlocks.View(c), // its network block, when it has one
                canBlock = NetBlocks.Can(c),
                dc = c.Dc,
                problems = (c.Problems ?? []).Select(p => new { area = p.Area, message = p.Message, first = p.First, at = p.At, count = p.Count }),
            }));
        });

        // The computer's errors were looked at: cleared from its list, for whoever may act on computers.
        app.MapPost("/api/clients/{id}/problems/clear", (string id, HttpContext context, Clients clients, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsActions) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsActions, [found]) is { } above)
            {
                return above;
            }
            if (clients.ClearProblems(id) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            log.Record(context, "clients", "client.problems.clear", $"Cleared the errors on {c.Computer}");
            return Results.Ok();
        });

        // The client's inventory (Inventory.cs): hardware, drives, software, Windows updates. Stored only for approved computers.
        app.MapPost("/api/clients/inventory", (DeviceInventory inventory, HttpContext context, Clients clients, Inventories inventories, Workflows workflows, DeviceActivity activity) =>
        {
            if (Caller(context, clients) is not { } c)
            {
                return Unknown();
            }
            if (c.Approved is null)
            {
                return Results.Json(new { error = "This computer is pending approval." }, statusCode: StatusCodes.Status403Forbidden);
            }
            var before = inventories.Get(c.Id);
            inventories.Set(c.Id, inventory);
            workflows.InventoryChanged(c, before, inventory);
            activity.Inventory(c, before, inventory);
            return Results.Ok();
        });

        // The client's daily check found no change: mark the stored inventory current. 404 if there is none, and the client sends it in full.
        app.MapPost("/api/clients/inventory/same", (HttpContext context, Clients clients, Inventories inventories) =>
        {
            if (Caller(context, clients) is not { } c)
            {
                return Unknown();
            }
            if (c.Approved is null)
            {
                return Results.Json(new { error = "This computer is pending approval." }, statusCode: StatusCodes.Status403Forbidden);
            }
            return inventories.Same(c.Id) ? Results.Ok() : Results.NotFound();
        });

        // One computer's full inventory for its side panel; null if none yet. Administrators and accounts only for people who can see Windows accounts.
        app.MapGet("/api/clients/{id}/inventory", (string id, HttpContext context, Clients clients, Inventories inventories) =>
            !Access.Can(context, Permissions.SeatsView) ? Access.NotAllowed()
            : (clients.Find(id) ?? clients.FindGone(id)) is not { } c || !DeviceGroups.Can(context, Permissions.SeatsView, c) ? DeviceGroups.Gone()
            : Results.Ok(new { inventory = Access.Can(context, Permissions.WindowsView) ? (object?) inventories.Get(id) : WithoutAccounts(inventories.Get(id)) }));

        // One computer's activity for its Activity tab: newest first, between two times (180 days back at most). What ran on it only for people who can see jobs.
        app.MapGet("/api/clients/{id}/activity", (string id, string? since, string? until, HttpContext context, Clients clients, DeviceActivity activity) =>
        {
            if (!Access.Can(context, Permissions.SeatsView))
            {
                return Access.NotAllowed();
            }
            if ((clients.Find(id) ?? clients.FindGone(id)) is not { } c || !DeviceGroups.Can(context, Permissions.SeatsView, c))
            {
                return DeviceGroups.Gone();
            }
            static DateTime? Moment(string? text) => DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at.ToUniversalTime() : null;
            var tasks = DevicesApi.SeesJobs(context);
            var entries = activity.Read(id, Moment(since) ?? DateTime.MinValue, Moment(until) ?? DateTime.MaxValue, tasks);
            return Results.Ok(new { entries, days = DeviceActivity.Days, tasks });
        });

        // Software across the approved computers: a row for each program and publisher, with the computers that have it.
        app.MapGet("/api/devices/software", (HttpContext context, Clients clients, Inventories inventories) =>
            !Access.Can(context, Permissions.SeatsView) ? Access.NotAllowed() : Results.Ok(clients.All().Where(c => c.Approved is not null && DeviceGroups.Can(context, Permissions.SeatsView, c))
                .SelectMany(c => (inventories.Get(c.Id)?.Software ?? []).Select(p => (Client: c, Program: p)))
                .GroupBy(x => $"{x.Program.Name}\n{x.Program.Publisher}".ToUpperInvariant())
                .Select(g => new
                {
                    name = g.First().Program.Name,
                    publisher = g.First().Program.Publisher,
                    versions = g.Select(x => x.Program.Version ?? "").Where(v => v.Length > 0).Distinct().OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList(),
                    computers = g.Select(x => new { id = x.Client.Id, computer = x.Client.Computer, version = x.Program.Version, installed = x.Program.Installed })
                        .DistinctBy(x => x.id).OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase).ToList(),
                })
                .OrderBy(x => x.name, StringComparer.OrdinalIgnoreCase)));

        // Printers across approved computers: one row per printer (name and address) with the computers that have it. Drivers: every printer driver per computer, for Add a printer.
        app.MapGet("/api/devices/printers", (HttpContext context, Clients clients, Inventories inventories) =>
        {
            if (!Access.Can(context, Permissions.SeatsView))
            {
                return Access.NotAllowed();
            }
            var all = clients.All().Where(c => c.Approved is not null && DeviceGroups.Can(context, Permissions.SeatsView, c)).Select(c => (Client: c, Inventory: inventories.Get(c.Id))).ToList();
            return Results.Ok(new
            {
                printers = all.SelectMany(x => (x.Inventory?.Printers ?? []).Select(p => (x.Client, Printer: p)))
                    .GroupBy(x => $"{x.Printer.Name}\n{x.Printer.Address}".ToUpperInvariant())
                    .Select(g => new
                    {
                        name = g.First().Printer.Name,
                        kind = g.First().Printer.Kind,
                        address = g.First().Printer.Address,
                        // The printer's own address where a computer's port or location gives it away (PrinterDevices.cs).
                        ip = g.Select(x => PrinterDevices.IpOf(x.Printer)).FirstOrDefault(a => a is not null),
                        drivers = g.Select(x => x.Printer.Driver ?? "").Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                        computers = g.Select(x => new { id = x.Client.Id, computer = x.Client.Computer, driver = x.Printer.Driver, port = x.Printer.Port, offline = x.Printer.Offline, shared = x.Printer.Shared })
                            .DistinctBy(x => x.id).OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase).ToList(),
                    })
                    .OrderBy(x => x.name, StringComparer.OrdinalIgnoreCase).ToList(),
                computers = all.Select(x => new { id = x.Client.Id, computer = x.Client.Computer, read = x.Inventory?.Printers is not null, drivers = x.Inventory?.PrinterDrivers ?? [] }).ToList(),
            });
        });

        // Printer SNMP data (model, serial, page count, supply levels) for each address a computer's printer or a server queue points at. Cached 6 hours; again=true asks now. Server queues only for people who can see AD.
        app.MapGet("/api/devices/printers/supplies", async (bool? again, HttpContext context, Clients clients, Inventories inventories, PrintServers servers, PrinterDevices devices) =>
        {
            if (!Access.Can(context, Permissions.SeatsView))
            {
                return Access.NotAllowed();
            }
            var own = clients.All().Where(c => c.Approved is not null && DeviceGroups.Can(context, Permissions.SeatsView, c)).SelectMany(c => inventories.Get(c.Id)?.Printers ?? []).Select(PrinterDevices.IpOf).OfType<string>();
            var queues = Access.Can(context, Permissions.AdView) ? servers.Addresses().Where(PrinterDevices.Private) : [];
            var (said, asking) = await devices.Read(own.Concat(queues), again == true, context.RequestAborted);
            return Results.Ok(new { devices = said, asking });
        });

        // Windows updates across approved computers: one row per update, with the computers missing it and the ones that have it.
        app.MapGet("/api/devices/updates", (HttpContext context, Clients clients, Inventories inventories) =>
        {
            if (!Access.Can(context, Permissions.SeatsView))
            {
                return Access.NotAllowed();
            }
            var all = clients.All().Where(c => c.Approved is not null && DeviceGroups.Can(context, Permissions.SeatsView, c)).Select(c => (Client: c, Inventory: inventories.Get(c.Id))).Where(x => x.Inventory is not null).ToList();
            var seen = all.SelectMany(x => x.Inventory!.Missing.Select(u => (x.Client, Update: u, Missing: true)).Concat(x.Inventory.Updates.Select(u => (x.Client, Update: u, Missing: false))));
            return Results.Ok(seen.GroupBy(x => (x.Update.Kb.Length > 0 ? x.Update.Kb : x.Update.Title ?? "").ToUpperInvariant())
                .Select(g => new
                {
                    kb = g.First().Update.Kb,
                    title = g.Select(x => x.Update.Title).FirstOrDefault(t => !string.IsNullOrEmpty(t)),
                    kind = g.Select(x => x.Update.Kind).FirstOrDefault(k => !string.IsNullOrEmpty(k)),
                    missing = g.Where(x => x.Missing).Select(x => new { id = x.Client.Id, computer = x.Client.Computer }).DistinctBy(x => x.id).OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase).ToList(),
                    installed = g.Where(x => !x.Missing).Select(x => new { id = x.Client.Id, computer = x.Client.Computer, on = x.Update.Installed }).DistinctBy(x => x.id).OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase).ToList(),
                })
                .OrderByDescending(x => x.missing.Count).ThenByDescending(x => x.kb, StringComparer.OrdinalIgnoreCase));
        });

        app.MapPost("/api/clients/{id}/approve", (string id, HttpContext context, Clients clients, ActivityLog log, Workflows workflows, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsApprove) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsApprove, [found]) is { } above)
            {
                return above;
            }
            if (clients.Approve(id, context.User.FindFirst("name")?.Value ?? ActivityLog.Who(context)) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            log.Record(context, "clients", "client.approve", $"Approved {c.Computer}");
            activity.Note(c.Id, DeviceActivity.Link, "Approved", "Connected to the lab.", c.ApprovedBy);
            workflows.Happened(Workflows.Approved, c);
            return Results.Ok();
        });

        app.MapPost("/api/clients/{id}/remove", (string id, HttpContext context, Clients clients, ClientCommands commands, Inventories inventories, DeviceJobs jobs, ActivityLog log, DeviceActivity activity, Fields fields, Installs installs) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsRemove) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsRemove, [found]) is { } above)
            {
                return above;
            }
            // Removed while blocked, it would stay cut off with nothing here left to unblock it.
            if (clients.Find(id) is { Blocked: not null } cut)
            {
                return Results.BadRequest(new { error = $"{cut.Computer}'s network is blocked. Unblock it first, then remove it." });
            }
            if (Installing(clients, installs, id) is { } busy)
            {
                return busy;
            }
            // A decommissioned computer is removed the same way: what was kept about it goes with it.
            if ((clients.Remove(id) ?? clients.RemoveGone(id)) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            commands.Forget(c.Id);
            inventories.Forget(c.Id);
            jobs.Forget(c.Id);
            fields.Forget(c.Id);
            log.Record(context, "clients", "client.remove", $"Removed {c.Computer}");

            activity.Forget(c.Id);
            return Results.Ok();
        });

        // A computer that should not be here: rejected, it stays listed, so it can't ask again unseen, and its client is told no at its next try. Allow puts it back among the ones waiting.
        app.MapPost("/api/clients/{id}/reject", (string id, HttpContext context, Clients clients, ActivityLog log, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsReject) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsReject, [found]) is { } above)
            {
                return above;
            }
            if (clients.Reject(id, By(context)) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is no longer pending approval." });
            }
            log.Record(context, "clients", "client.reject", $"Rejected {c.Computer}", "ok", "Its client is told at its next try. It stays in Devices as rejected");
            activity.Note(c.Id, DeviceActivity.Link, "Rejected", "Not let in to the lab.", c.RejectedBy);
            return Results.Ok();
        });

        app.MapPost("/api/clients/{id}/allow", (string id, HttpContext context, Clients clients, ActivityLog log, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsReject) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsReject, [found]) is { } above)
            {
                return above;
            }
            if (clients.Allow(id) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is no longer rejected." });
            }
            log.Record(context, "clients", "client.allow", $"Allowed {c.Computer} again", "ok", "It is pending approval");
            activity.Note(c.Id, DeviceActivity.Link, "Allowed again", "Pending approval.", By(context));
            return Results.Ok();
        });

        // A computer that is leaving: its client is told to uninstall when it next checks in, and the computer is kept under Decommissioned with its jobs, notes, activity and inventory.
        app.MapPost("/api/clients/{id}/decommission", (string id, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity, Installs installs) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsDecommission) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsDecommission, [found]) is { } above)
            {
                return above;
            }
            // Decommissioned while blocked, it would stay cut off with nothing here left to unblock it.
            if (clients.Find(id) is { Blocked: not null } cut)
            {
                return Results.BadRequest(new { error = $"{cut.Computer}'s network is blocked. Unblock it first, then decommission it." });
            }
            if (Installing(clients, installs, id) is { } busy)
            {
                return busy;
            }
            var online = clients.Find(id) is { } was && clients.IsOnline(was);
            if (clients.Decommission(id, By(context)) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is not an approved computer in Devices." });
            }
            commands.Forget(c.Id); // nothing more is sent to it
            log.Record(context, "clients", "client.decommission", $"Decommissioned {c.Computer}", "ok", online ? "Its client uninstalls at its next check-in" : "Its client uninstalls when the computer is next on");
            activity.Note(c.Id, DeviceActivity.Link, "Decommissioned", "Its client is told to uninstall. What is kept about it stays.", c.DecommissionedBy);
            return Results.Ok(new { online });
        });

        // Back as it was, while its client has not been told to uninstall. After that it comes back by installing the client again.
        app.MapPost("/api/clients/{id}/recommission", (string id, HttpContext context, Clients clients, ActivityLog log, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsDecommission) is { } refused)
            {
                return refused;
            }
            if (clients.FindGone(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsDecommission, [found]) is { } above)
            {
                return above;
            }
            if (clients.Recommission(id, out var told) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is no longer decommissioned." });
            }
            if (told)
            {
                return Results.Conflict(new { error = $"The client on {c.Computer} has been told to uninstall. Install the client on it again to bring it back; it then waits for approval with its history." });
            }
            log.Record(context, "clients", "client.recommission", $"Recommissioned {c.Computer}", "ok", "Its client stays installed");
            activity.Note(c.Id, DeviceActivity.Link, "Recommissioned", "Back in Devices. Its client was not uninstalled.", By(context));
            return Results.Ok();
        });

        // The decommissioned computers: what each was, who decommissioned it and when, and whether its client has been told to uninstall.
        app.MapGet("/api/clients/gone", (HttpContext context, Clients clients, Inventories inventories, DeviceGroups groups) =>
            Access.Can(context, Permissions.SeatsView) ? Results.Ok(clients.Gone().Where(c => DeviceGroups.Can(context, Permissions.SeatsView, c)).Select(c => new
            {
                id = c.Id, computer = c.Computer, os = c.Os, version = c.Version, lastSeen = c.LastSeen, joined = c.Joined, group = groups.Of(c),
                decommissioned = c.Decommissioned, by = c.DecommissionedBy, left = c.Left, inventory = Summary(inventories.Get(c.Id)),
            })) : Access.NotAllowed());

        // Allow or lock uninstall for a client (one hour). With now, the client removes itself at its next check-in, within a minute.
        app.MapPost("/api/clients/{id}/removal", (string id, RemovalForm form, HttpContext context, Clients clients, ActivityLog log, DeviceActivity activity) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsRemove) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsRemove, [found]) is { } above)
            {
                return above;
            }
            // Its client gone while it is blocked, the block would stay on the computer with nothing left to take it away.
            if (form.Allow && clients.Find(id) is { Blocked: not null } cut)
            {
                return Results.BadRequest(new { error = $"{cut.Computer}'s network is blocked. Unblock it first, then uninstall its client." });
            }
            if (clients.AllowRemoval(id, form.Allow, form.Allow && form.Now) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            log.Record(context, "clients", form.Allow ? form.Now ? "client.uninstall" : "client.removal.allow" : "client.removal.lock",
                form.Allow ? form.Now ? $"Sent an uninstall command to the client on {c.Computer}" : $"Allowed uninstalling the client on {c.Computer} for one hour" : $"Locked uninstalling the client on {c.Computer}");
            activity.Note(c.Id, DeviceActivity.Task, form.Allow ? form.Now ? "Uninstall command sent" : "Uninstall allowed" : "Uninstall locked",
                form.Allow ? form.Now ? "The client uninstalls at its next check-in." : "For one hour." : null, context.User.FindFirst("name")?.Value ?? ActivityLog.Who(context));
            return Results.Ok(new { removalUntil = clients.RemovalUntil(c), uninstalling = c.Uninstall });
        });

        // The computer's uninstall code, for whoever may remove computers. Showing it is in the activity log.
        app.MapPost("/api/clients/{id}/code", (string id, HttpContext context, Clients clients, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsRemove) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is { } found && DeviceGroups.Refuse(context, Permissions.SeatsRemove, [found]) is { } above)
            {
                return above;
            }
            if (clients.Reveal(id) is not var (c, code))
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            log.Record(context, "clients", "client.code.show", $"Viewed the uninstall code for {c.Computer}");
            return Results.Ok(new { code, held = c.CodeHeld });
        });

        // Add computers: whether new ones wait, this server's public key fingerprint, and which files it has.
        app.MapGet("/api/clients/settings", (HttpContext context, Clients clients, IConfiguration config) =>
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
        });

        // Install the client here: the server installs its own client so it appears in Devices like the rest.
        app.MapPost("/api/clients/install-here", (HttpContext context, Clients clients, IConfiguration config, IHereClient here, ActivityLog log, ILogger<HereClient> logger) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsAdd) is { } refused)
            {
                return refused;
            }
            if (!OperatingSystem.IsWindows() || Product.InContainer)
            {
                return Results.BadRequest(new { error = "The client requires Windows. This server is not running Windows." });
            }
            if (clients.All().Any(NetBlocks.ThisServer))
            {
                return Results.Conflict(new { error = $"The client is already installed on {Environment.MachineName}. It is listed under Devices." });
            }
            if (!File.Exists(ClientFiles.Msi))
            {
                return Results.NotFound(new { error = "The client installer is not on this server. Download it from the Rabbid Lab release on GitHub." });
            }
            // The client talks to this server on the same port the page uses; its key fingerprint makes the name not matter.
            var server = $"https://localhost:{context.Request.Host.Port ?? 443}";
            var who = ActivityLog.Who(context);
            var from = ActivityLog.Address(context);
            log.Record(context, "clients", "client.install-here", $"Started installing the client on this server ({Environment.MachineName})");
            _ = Task.Run(async () =>
            {
                var code = await here.Install(server, ClientFiles.KeyFingerprint(config), CancellationToken.None);
                // 0 is done, 3010 is done and wants a restart.
                var ok = code is 0 or 3010;
                log.Record(who, from, "clients", "client.install-here", ok ? $"Installed the client on this server ({Environment.MachineName})"
                    : $"Could not install the client on {Environment.MachineName}: msiexec {(code is null ? "did not start" : $"exited with code {code}")}. See the install log in the Logs folder of the data folder.", ok ? "ok" : "failed");
                if (!ok)
                {
                    logger.LogWarning("The client didn't install on this server: msiexec ended with {Code}", code);
                }
            });
            return Results.Accepted();
        });

        // The client MSI, no sign-in needed: for new installs and for clients updating to the one this server has. The file name carries this server so the client connects here (ClientFiles.DownloadName).
        app.MapGet("/api/clients/download", (HttpContext context, IConfiguration config) => File.Exists(ClientFiles.Msi)
            ? Results.File(ClientFiles.Msi, "application/x-msi", ClientFiles.DownloadName(Product.ClientVersion, context.Request.Scheme, context.Request.Host, ClientFiles.KeyFingerprint(config)))
            : Results.NotFound(new { error = "The client installer is not on this server. Download it from the Rabbid Lab release on GitHub." }));

        // The Group Policy template, for admins.
        app.MapGet("/api/clients/policy", (HttpContext context) =>
            !Access.Can(context, Permissions.SeatsAdd) ? Access.NotAllowed()
            : File.Exists(ClientFiles.Policy) ? Results.File(ClientFiles.Policy, "application/zip", $"RabbidLab-Client-Policy-{Product.Version}.zip")
            : Results.NotFound());

        app.MapPost("/api/clients/settings", (ClientSettingsForm form, HttpContext context, Clients clients, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
            {
                return refused;
            }
            if (form.Approve is { } approve)
            {
                clients.SetApprove(approve);
                log.Record(context, "clients", "client.settings", approve ? "Enabled approval for new computers" : "Disabled approval for new computers");
            }
            return Results.Ok();
        });
    }

    /// <summary>The lab's look for the client: name (the name on people's computers, else the lab's), its Installed apps entry, accent and icon hash (null = Rabbid Lab's own).</summary>
    private static object Lab(ConsoleSettings s) => new
    {
        name = s.ClientName ?? (string.IsNullOrWhiteSpace(s.LabName) ? null : s.LabName),
        entry = InstallEntry.Client(s.ClientName),
        accent = s.Accent,
        icon = string.IsNullOrEmpty(s.LabIcon) ? null : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s.LabIcon)))[..16],
    };

    /// <summary>The id and secret the request carries, as Authorization: RabbidLab-Client id:secret.</summary>
    private static (string Id, string Secret)? Credentials(HttpContext context)
    {
        var said = context.Request.Headers.Authorization.ToString();
        var parts = said.StartsWith(Scheme + " ", StringComparison.Ordinal) ? said[(Scheme.Length + 1)..].Split(':', 2) : [];
        return parts.Length == 2 ? (parts[0], parts[1]) : null;
    }

    /// <summary>The client whose id and secret the request carries.</summary>
    internal static Client? Caller(HttpContext context, Clients clients) =>
        Credentials(context) is (var id, var secret) ? clients.Verify(id, secret) : null;

    /// <summary>Who is asking, as the lists say it: their name, or their username.</summary>
    private static string By(HttpContext context) => context.User.FindFirst("name")?.Value ?? ActivityLog.Who(context);

    internal static IResult Unknown() =>

        Results.Json(new { error = $"This computer is not registered with {Product.Title}. The client will reconnect automatically." }, statusCode: StatusCodes.Status401Unauthorized);

    /// <summary>Whether a join carries the proof this server's own client leaves in a registry key only SYSTEM and administrators can open (the client's JoinProof): a standard user here can't, so can't join under the server's name.</summary>
    private static bool Proven(string? proof)
    {
        if (!OperatingSystem.IsWindows() || proof is not { Length: 64 })
        {
            return false;
        }
        try
        {
            using var machine = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
            using var key = machine.OpenSubKey(@"SOFTWARE\Rabbid Lab\Client\Join");
            return key?.GetValue("Proof") is string kept
                && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(kept), System.Text.Encoding.ASCII.GetBytes(proof));
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    /// <summary>The few facts about a computer the list shows; the rest is asked for when the computer is opened.</summary>
    private static System.Text.Json.Nodes.JsonNode? WithoutAccounts(DeviceInventory? i)
    {
        if (System.Text.Json.JsonSerializer.SerializeToNode(i, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)) is not System.Text.Json.Nodes.JsonObject o)
        {
            return null;
        }
        o.Remove("admins");
        o.Remove("locals");
        o.Remove("adminsChecked");
        return o;
    }

    private static object? Summary(DeviceInventory? i) => i is null ? null : new
    {
        manufacturer = i.Manufacturer,
        model = i.Model,
        serial = i.Serial,
        processor = i.Processor,
        memory = i.Memory,
        started = i.Started,
        restartNeeded = i.RestartNeeded,
        antivirus = i.Antivirus,
        bitLocker = i.BitLocker,
        // Free space on the Windows drive, as a percentage.
        disk = i.Disks.FirstOrDefault(d => d.Name.StartsWith('C') || d.Name.StartsWith('c')) is { Total: > 0 } c ? (int?) Math.Round(100.0 * c.Free / c.Total) : null,
        // Missing update count; null until Windows Update has answered once. Antivirus definitions are listed but not counted.
        missing = i.MissingChecked is null ? (int?) null : i.Missing.Count(u => !u.Definition),
        // When Windows Update last answered, and the newest update it has installed.
        missingChecked = i.MissingChecked,
        lastUpdate = i.Updates.Where(u => !string.IsNullOrEmpty(u.Installed)).OrderByDescending(u => u.Installed, StringComparer.Ordinal).Select(u => new { kb = u.Kb, installed = u.Installed }).FirstOrDefault(),
        software = i.Software.Count,
        // Its first network card's MAC (wired first), for Wake.
        mac = i.Nics?.FirstOrDefault()?.Mac,
        // Group Policy, for the Group Policy list and for running gpupdate where a GPO applies.
        gp = i.GroupPolicy is not { } gp ? null : new
        {
            refreshed = gp.Computer?.Refreshed,
            took = gp.Computer?.Took,
            som = gp.Computer?.Som,
            computer = gp.Computer?.Applied.Count,
            user = gp.User?.Applied.Count,
            who = gp.User?.Who,
            errors = gp.Errors.Count(e => !e.Warning),
            warnings = gp.Errors.Count(e => e.Warning),
            gpos = (gp.Computer?.Applied ?? []).Concat(gp.Computer?.Denied ?? []).Concat(gp.User?.Applied ?? []).Concat(gp.User?.Denied ?? []).Select(g => g.Id).Distinct(),
            minLength = gp.Local?.MinLength,
            firewall = gp.Local?.Firewall,
            rdp = gp.Local?.Rdp,
        },
        received = i.Received,
    };

    /// <summary>Whether a client runs an older version than the one this server has for it.</summary>
    public static bool Behind(string? version) =>
        Version.TryParse(version, out var theirs) && Version.TryParse(Product.ClientVersion, out var ours) && theirs < ours;

    // A computer that Windows is being installed on stays until that is over.
    private static IResult? Installing(Clients clients, Installs installs, string id) => installs.Busy().Contains(id)
        ? Results.BadRequest(new { error = $"Windows is being installed on {clients.Find(id)?.Computer}. Wait for it to finish." }) : null;
}

/// <summary>A client joining. Proof: it is this server's own. Ticket: its Windows was just installed by Rabbid Lab, with the token of that install.</summary>
public sealed record JoinForm(string? Computer, string? Os, string? Version, string? Proof = null, string? Ticket = null);

/// <summary>A client asking the server to vouch for its HTTPS key: its nonce, base64 or hex, 32 to 128 chars.</summary>
public sealed record VouchForm(string? Nonce);

/// <summary>A check-in: computer, OS, version, user, and current drives (every 5 minutes, so disk alerts don't wait for the daily inventory).</summary>
public sealed record CheckInForm(string? Computer, string? Os, string? Version, string? User, string? Code = null, string? CodeUsed = null, List<ProblemForm>? Problems = null, List<DeviceDisk>? Disks = null,
    bool? Blocked = null, string? BlockedSince = null, string? BlockedWhy = null, string? Opened = null, string? OpenedAt = null, bool? Dc = null, bool? Laptop = null, string? Failed = null);

public sealed record ClientSettingsForm(bool? Approve = null);

/// <summary>Allow uninstalling the client for an hour (Allow), lock it again, or have the client uninstall itself (Now).</summary>
public sealed record RemovalForm(bool Allow, bool Now);

/// <summary>How many joins one address gets: 30 in ten minutes, so nobody can flood Devices. Kept apart from sign-ins.</summary>
public sealed class JoinLimiter(TimeProvider clock) : Limiter(30, clock, byAddress: true);

/// <summary>How many times one address may ask the server to vouch for its key: 30 in ten minutes. A client asks only when the key it pinned changed.</summary>
public sealed class VouchLimiter(TimeProvider clock) : Limiter(30, clock, byAddress: true);
