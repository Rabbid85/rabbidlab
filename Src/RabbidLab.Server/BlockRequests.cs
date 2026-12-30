using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>tells the computer now if it's listening, otherwise it hears at its next check-in</summary>
public sealed class BlockRequests(Clients clients, ClientCommands commands, ActivityLog log, DeviceActivity activity)
{
    public async Task<IResult> Block(HttpContext context, Client client, string why, CancellationToken stop)
    {
        var who = ActivityLog.Who(context);
        var reason = why.Length > 0 ? why : "No reason given.";
        clients.Block(client.Id, who, why);

        var isListening = commands.Listening(client.Id);
        var order = new AccountOrder { Action = AccountOrder.NetBlock, Name = why };
        var answer = isListening ? await commands.Send(client.Id, order, stop) : null;
        if (answer is null)
        {
            var waiting = isListening ? "The computer did not answer in time" : "The computer is out of contact";
            RecordBlock(context, client, "ok", $"{reason} {waiting}: it is blocked when it next checks in.");
            Note(client, "Network block waiting", $"{reason} Blocked when the computer next checks in.", who);
            return Results.Ok(new { state = "waiting" });
        }

        // windows said no, so don't leave a block waiting
        if (!answer.Ok)
        {
            clients.Unblock(client.Id);
            RecordBlock(context, client, "failed", answer.Error);
            return Results.BadRequest(new { error = answer.Error ?? $"{client.Computer} could not block its network." });
        }

        clients.BlockSeen(client.Id);
        RecordBlock(context, client, "ok", reason);
        Note(client, "Network blocked", reason, who, bad: true);
        return Results.Ok(new { state = "blocked" });
    }

    public async Task<IResult> Unblock(HttpContext context, Client client, CancellationToken stop)
    {
        var who = ActivityLog.Who(context);
        var order = new AccountOrder { Action = AccountOrder.NetUnblock };
        var answer = commands.Listening(client.Id) ? await commands.Send(client.Id, order, stop) : null;
        if (answer is null)
        {
            clients.UnblockWaits(client.Id);
            RecordUnblock(context, client, "ok", "The computer is out of contact: it is unblocked as soon as it is back.");
            Note(client, "Network unblock waiting", "Unblocked as soon as the computer is back in contact.", who);
            return Results.Ok(new { state = "waiting" });
        }
        if (!answer.Ok)
        {
            RecordUnblock(context, client, "failed", answer.Error);
            return Results.BadRequest(new { error = answer.Error ?? $"{client.Computer} could not unblock its network." });
        }

        clients.Unblock(client.Id);
        RecordUnblock(context, client, "ok", null);
        Note(client, "Network unblocked", null, who);
        return Results.Ok(new { state = "unblocked" });
    }

    private void RecordBlock(HttpContext context, Client client, string result, string? detail)
    {
        var what = result == "failed" ? "Could not block" : "Blocked";
        log.Record(context, "clients", "client.block", $"{what} the network on {client.Computer}", result, detail, target: client.Computer);
    }

    private void RecordUnblock(HttpContext context, Client client, string result, string? detail)
    {
        var what = result == "failed" ? "Could not unblock" : "Unblocked";
        log.Record(
            context,
            "clients",
            "client.unblock",
            $"{what} the network on {client.Computer}",
            result,
            detail,
            target: client.Computer);
    }

    private void Note(Client client, string title, string? detail, string who, bool bad = false) =>
        activity.Note(client.Id, DeviceActivity.Task, title, detail, who, bad);
}
