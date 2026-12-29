using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Id is a computer in Devices, or this server</summary>
public sealed record WindowsOrder(string Id, string Permission, AccountOrder Order, bool Confirm = false);

/// <summary>does something with a computer's local accounts, here or through its client</summary>
public sealed class WindowsOrders(
    Clients clients,
    ClientCommands commands,
    IWindowsAccounts windows,
    Confirmations confirmations,
    Roles roles)
{
    /// <summary>what the page calls this server between the computers</summary>
    public const string ThisServer = "server";

    private static readonly Version FirstClient = new(0, 4, 0);

    /// <summary>finished only runs when it worked, with the computer's name</summary>
    public async Task<IResult> Run(HttpContext context, WindowsOrder request, Func<string, AccountAnswer, IResult> finished)
    {
        if (Refuse(context, request) is { } refused)
        {
            return refused;
        }

        return request.Id == ThisServer
            ? await RunHere(context, request, finished)
            : await RunOnClient(context, request, finished);
    }

    private IResult? Refuse(HttpContext context, WindowsOrder request)
    {
        if (IsReading(request))
        {
            return Access.Can(context, request.Permission) ? null : Access.NotAllowed();
        }

        var refused = Access.RefuseUnless(context, request.Permission);
        return refused is null && request.Confirm ? confirmations.Refuse(context) : refused;
    }

    private static bool IsReading(WindowsOrder request) => request.Order.Action == AccountOrder.List;

    private async Task<IResult> RunHere(HttpContext context, WindowsOrder request, Func<string, AccountAnswer, IResult> finished)
    {
        // an admin on this machine owns Rabbid Lab and everything in it
        var computer = Environment.MachineName;
        if (!IsReading(request) && !roles.IsAdmin(Who.Of(context.User)))
        {
            return Access.Forbidden(
                $"Your roles cannot change accounts on {computer}. Only an administrator changes the accounts on this server.");
        }

        return Finish(computer, await windows.Do(request.Order, context.RequestAborted), finished);
    }

    private async Task<IResult> RunOnClient(HttpContext context, WindowsOrder request, Func<string, AccountAnswer, IResult> finished)
    {
        if (clients.Find(request.Id) is not { Approved: not null } client)
        {
            return Results.NotFound(new { error = "The computer no longer exists in Devices." });
        }

        if (DeviceGroups.Refuse(context, request.Permission, [client]) is { } refused)
        {
            return refused;
        }

        if (WhyNot(client) is { } reason)
        {
            return Results.Conflict(new { error = $"{client.Computer}: {reason}" });
        }

        var answer = await commands.Send(client.Id, request.Order, context.RequestAborted);
        if (answer is null)
        {
            var error = $"{client.Computer} did not respond in time. It may have gone offline. Try again in a minute.";
            return Results.Json(new { error }, statusCode: StatusCodes.Status504GatewayTimeout);
        }

        return Finish(client.Computer, answer, finished);
    }

    private static IResult Finish(string computer, AccountAnswer answer, Func<string, AccountAnswer, IResult> finished) =>
        answer.Ok
            ? finished(computer, answer)
            : Results.BadRequest(new { error = answer.Error ?? $"{computer} could not complete the operation." });

    /// <summary>null when it can take an order right now</summary>
    public string? WhyNot(Client client)
    {
        if (!clients.IsOnline(client))
        {
            return "The computer is offline.";
        }

        if (Version.TryParse(client.Version, out var version) && version < FirstClient)
        {
            return $"The client is version {client.Version}, which cannot manage local accounts. "
                + $"It updates to {Product.ClientVersion} automatically within a few minutes.";
        }

        return commands.Listening(client.Id) ? null : "The client is not ready to receive changes yet. Try again in a minute.";
    }
}
