using RabbidLab.Shared;

namespace RabbidLab.Server;

public sealed record BlockForm(string? Why = null);

/// <summary>
/// Blocking a computer's network and opening it again. The computer's client does it (its NetBlock.cs): everything in
/// and out is cut off but the client's own connection here, so a blocked computer still checks in, can still be worked
/// on, and is unblocked from here. The block is kept on the computer's record: who, when and why; whether its client has
/// said it is in place; and an unblock that waits for a computer that is out of contact. A computer unblocked at the
/// computer (its uninstall code, or its administrator after a day without this server) says so at its next check-in.
/// </summary>
public static class NetBlocks
{
    /// <summary>The first client that can block its network.</summary>
    public const string Since = "1.1.506";
    public const int MostWhy = 200;

    /// <summary>Whether a client is new enough to block its network.</summary>
    public static bool Can(Client c) => Version.TryParse(c.Version, out var has) && has >= Version.Parse(Since);

    public static bool ThisServer(Client c) => string.Equals(c.Computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase);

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
        // Blocks one computer's network. Its client is told at once when it is listening, and says whether it did; a
        // computer that is out of contact is blocked when it next checks in.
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
            if (Tiers.Refuse(context, Permissions.SeatsBlock, [c]) is { } tier)
            {
                return tier;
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

        // Unblocks it. A computer that is out of contact is unblocked as soon as it is back; until then its uninstall
        // code unblocks it at the computer.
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
            if (Tiers.Refuse(context, Permissions.SeatsBlock, [c]) is { } tier)
            {
                return tier;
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

    /// <summary>
    /// At a check-in: what the computer says of its block against what is kept here. An unblock made at the computer is
    /// written down and taken as done; a block the computer made itself (a watched program) is taken up; a block or an
    /// unblock that was waiting is seen to have happened. What the client is to do is the answer's (Wanted).
    /// </summary>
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
