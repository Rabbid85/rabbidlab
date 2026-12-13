using RabbidLab.Shared;

namespace RabbidLab.Server;

public sealed record BlockForm(string? Why = null);

/// <summary>Network block and unblock for a computer. The client does it (its NetBlock.cs) and keeps its own connection here, so a blocked computer still checks in and is unblocked from here. State is stored on the computer's record.</summary>
public static class NetBlocks
{
    /// <summary>The first client that can block its network.</summary>
    public const string Since = "1.1.506";
    public const int MostWhy = 200;

    /// <summary>Whether a client is new enough to block its network.</summary>
    public static bool Can(Client c) => Version.TryParse(c.Version, out var has) && has >= Version.Parse(Since);

    /// <summary>The client on this server: its name, and it checks in from this computer. Not by name alone, or any computer could say the name and never be blocked.</summary>
    public static bool ThisServer(Client c) => string.Equals(c.Computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
        && System.Net.IPAddress.TryParse(c.Address, out var from) && Addresses.OnServer(from);

    /// <summary>What the Devices list shows of it: null when the computer is not blocked.</summary>
    public static object? View(Client c) => c.Blocked is null ? null : new
    {
        since = c.Blocked, by = c.BlockedBy, why = c.BlockedWhy,
        // In place on the computer, as its client said; until then the block waits for it.
        seen = c.BlockSeen,
        // An unblock that waits for the computer to be back in contact.
        unblocking = c.UnblockAsked is not null,
    };

    public static void MapNetBlocksApi(this WebApplication app)
    {
        // Blocks one computer's network. A listening client is told at once and confirms; an offline one is blocked at its next check-in.
        app.MapPost("/api/clients/{id}/block", async (string id, BlockForm form, HttpContext context, Clients clients, ClientCommands commands, Confirmations confirm, ActivityLog log, DeviceActivity activity, CancellationToken stop) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsBlock) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is not { Approved: not null } c)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices, or is not approved yet." });
            }
            if (DeviceGroups.Refuse(context, Permissions.SeatsBlock, [c]) is { } above)
            {
                return above;
            }
            if (ThisServer(c))
            {
                return Results.BadRequest(new { error = $"{c.Computer} is the {Product.Title} server. It cannot be blocked: nothing could reach {Product.Title} to unblock it." });
            }
            if (!Can(c))
            {
                return Results.BadRequest(new { error = $"{c.Computer} has client {c.Version ?? "of an unknown version"}, which cannot block the network. Clients update themselves to this server's version within a few minutes of checking in." });
            }
            if (c.Blocked is not null && c.UnblockAsked is null)
            {
                return Results.BadRequest(new { error = $"{c.Computer}'s network is already blocked." });
            }
            var why = (form.Why ?? "").Trim();
            if (why.Length > MostWhy)
            {
                return Results.BadRequest(new { error = $"A reason can be up to {MostWhy} characters." });
            }
            var who = ActivityLog.Who(context);
            clients.Block(c.Id, who, why);
            var said = why.Length > 0 ? why : "No reason given.";
            if (!commands.Listening(c.Id))
            {
                log.Record(context, "clients", "client.block", $"Blocked the network on {c.Computer}", "ok", $"{said} The computer is out of contact: it is blocked when it next checks in.");
                activity.Note(c.Id, DeviceActivity.Task, "Network block waiting", $"{said} Blocked when the computer next checks in.", who);
                return Results.Ok(new { state = "waiting" });
            }
            var answer = await commands.Send(c.Id, new AccountOrder { Action = AccountOrder.NetBlock, Name = why }, stop);
            if (answer is { Ok: false })
            {
                // Its client tried and Windows refused: nothing is blocked, and nothing waits.
                clients.Unblock(c.Id);
                log.Record(context, "clients", "client.block", $"Could not block the network on {c.Computer}", "failed", answer.Error);
                return Results.BadRequest(new { error = answer.Error ?? $"{c.Computer} could not block its network." });
            }
            if (answer is null)
            {
                log.Record(context, "clients", "client.block", $"Blocked the network on {c.Computer}", "ok", $"{said} The computer did not answer in time: it is blocked when it next checks in.");
                activity.Note(c.Id, DeviceActivity.Task, "Network block waiting", $"{said} Blocked when the computer next checks in.", who);
                return Results.Ok(new { state = "waiting" });
            }
            clients.BlockSeen(c.Id);
            log.Record(context, "clients", "client.block", $"Blocked the network on {c.Computer}", "ok", said);
            activity.Note(c.Id, DeviceActivity.Task, "Network blocked", said, who, bad: true);
            return Results.Ok(new { state = "blocked" });
        });

        // Unblocks it. An offline computer is unblocked when it is back; until then its uninstall code unblocks it locally.
        app.MapPost("/api/clients/{id}/unblock", async (string id, HttpContext context, Clients clients, ClientCommands commands, Confirmations confirm, ActivityLog log, DeviceActivity activity, CancellationToken stop) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsBlock) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (clients.Find(id) is not { } c)
            {
                return Results.NotFound(new { error = "That computer is no longer in Devices." });
            }
            if (DeviceGroups.Refuse(context, Permissions.SeatsBlock, [c]) is { } above)
            {
                return above;
            }
            if (c.Blocked is null)
            {
                return Results.BadRequest(new { error = $"{c.Computer}'s network is not blocked." });
            }
            var who = ActivityLog.Who(context);
            var answer = commands.Listening(c.Id) ? await commands.Send(c.Id, new AccountOrder { Action = AccountOrder.NetUnblock }, stop) : null;
            if (answer is { Ok: false })
            {
                log.Record(context, "clients", "client.unblock", $"Could not unblock the network on {c.Computer}", "failed", answer.Error);
                return Results.BadRequest(new { error = answer.Error ?? $"{c.Computer} could not unblock its network." });
            }
            if (answer is null)
            {
                clients.UnblockWaits(c.Id);
                log.Record(context, "clients", "client.unblock", $"Unblocked the network on {c.Computer}", "ok", "The computer is out of contact: it is unblocked as soon as it is back.");
                activity.Note(c.Id, DeviceActivity.Task, "Network unblock waiting", "Unblocked as soon as the computer is back in contact.", who);
                return Results.Ok(new { state = "waiting" });
            }
            clients.Unblock(c.Id);
            log.Record(context, "clients", "client.unblock", $"Unblocked the network on {c.Computer}");
            activity.Note(c.Id, DeviceActivity.Task, "Network unblocked", null, who);
            return Results.Ok(new { state = "unblocked" });
        });
    }

    /// <summary>At check-in: compares what the computer says about its block with what is stored. A local unblock is recorded, a block the client made itself is adopted. What the client should do next is in the response (Wanted).</summary>
    public static void CheckedIn(Client c, CheckInForm form, Clients clients, ActivityLog log, DeviceActivity activity, string? from)
    {
        var since = DateTime.TryParse(form.BlockedSince, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at.ToUniversalTime() : (DateTime?) null;
        switch (clients.Network(c.Id, form.Blocked == true, since, form.BlockedWhy, form.Opened, form.Dc == true))
        {
            case Clients.NetOpened:
                var how = form.Opened == "admin" ? "by an administrator of the computer, after a day without this server"
                    : form.Opened == "offline" ? "by its client, when its days without this server were up" : "with its uninstall code";
                log.Record($"The client on {c.Computer}", from, "clients", "client.unblock.local", $"The network on {c.Computer} was unblocked at the computer", "warning", $"Unblocked {how}.");
                activity.Note(c.Id, DeviceActivity.Task, "Network unblocked at the computer", $"Unblocked {how}.", c.User, bad: true);
                break;
            case Clients.NetAdopted:
                var why = string.IsNullOrWhiteSpace(form.BlockedWhy) ? "Its client blocked it." : form.BlockedWhy.Trim();
                log.Record($"The client on {c.Computer}", from, "clients", "client.block.self", $"The client on {c.Computer} blocked its network", "warning", why);
                activity.Note(c.Id, DeviceActivity.Watch, "Network blocked by the client", why, null, bad: true);
                break;
            case Clients.NetBlocked:
                activity.Note(c.Id, DeviceActivity.Task, "Network blocked", "The block that was waiting is in place.", c.BlockedBy, bad: true);
                break;
            case Clients.NetUnblocked:
                activity.Note(c.Id, DeviceActivity.Task, "Network unblocked", "The unblock that was waiting is done.", null);
                break;
        }
    }

    /// <summary>What a checking-in client is told: whether its network is to be blocked, and why.</summary>
    public static (bool Block, string? Why) Wanted(Client? c) => c is { Blocked: not null, UnblockAsked: null } ? (true, c.BlockedWhy) : (false, null);
}
