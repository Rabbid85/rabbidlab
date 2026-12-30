namespace RabbidLab.Server;

/// <summary>What is in or out</summary>
public sealed record SessionForm(string? What, string? User, string? At = null);

/// <summary>somebody signed in to a computer or out of it, its client tells us right away</summary>
public static class ClientSessions
{
    public const string Event = "dev.session";

    /// <summary>first client that sends these</summary>
    public const string Since = "1.1.507";

    private const int MaxUser = 128;

    public static void MapClientSessionsApi(this WebApplication app) => app.MapPost("/api/clients/session", Take);

    private static async Task<IResult> Take(
        SessionForm form,
        HttpContext context,
        Clients clients,
        EventAlerts alerts,
        DeviceActivity activity,
        TimeProvider clock,
        CancellationToken stop)
    {
        if (ClientAuth.Caller(context, clients) is not { Approved: not null } client)
        {
            return ClientAuth.Unknown();
        }

        var user = form.User?.Trim() ?? "";
        if (form.What is not ("in" or "out") || user.Length is 0 or > MaxUser)
        {
            return Results.BadRequest(new { error = "Not a sign-in or a sign-out." });
        }

        var isIn = form.What == "in";
        var at = SentTime.Recent(form.At, clock.GetUtcNow().UtcDateTime);
        activity.Note(client.Id, DeviceActivity.Link, isIn ? "Signed in" : "Signed out", null, user, at: at);

        var fact = new AlertFact(
            Event,
            isIn ? $"{user} signed in to {client.Computer}" : $"{user} signed out of {client.Computer}",
            "",
            Subject: user[(user.LastIndexOf('\\') + 1)..],
            SubjectName: user,
            Computer: client.Computer,
            Os: client.Os,
            What: form.What,
            At: at);
        await alerts.Handle(fact, stop);
        return Results.Ok();
    }
}
