namespace RabbidLab.Server;

/// <summary>What a client sends when someone signs in to its computer or out of it: in or out, who, and when.</summary>
public sealed record SessionForm(string? What, string? User, string? At = null);

/// <summary>
/// Sign-ins and sign-outs at computers, as each client tells them the moment they happen (its Sessions.cs): written on
/// the computer's activity, and handed to the alerts as "Someone signs in to or out of a computer".
/// </summary>
public static class ClientSessions
{
    public const string Event = "dev.session";

    /// <summary>The first client that tells of sign-ins and sign-outs.</summary>
    public const string Since = "1.1.507";

    public static void MapClientSessionsApi(this WebApplication app)
    {
        app.MapPost("/api/clients/session", async (SessionForm form, HttpContext context, Clients clients, EventAlerts alerts, DeviceActivity activity, TimeProvider clock, CancellationToken stop) =>
        {
            if (ClientsApi.Caller(context, clients) is not { Approved: not null } c)
            {
                return ClientsApi.Unknown();
            }
            var user = form.User?.Trim() ?? "";
            if (form.What is not ("in" or "out") || user.Length is 0 or > 128)
            {
                return Results.BadRequest(new { error = "Not a sign-in or a sign-out." });
            }
            // When the client saw it; a clock that is ahead, or one sent long after, is this server's now.
            var now = clock.GetUtcNow().UtcDateTime;
            var at = DateTime.TryParse(form.At, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var said)
                && said.ToUniversalTime() is var utc && utc <= now && now - utc < TimeSpan.FromDays(7) ? utc : now;
            var title = form.What == "in" ? $"{user} signed in to {c.Computer}" : $"{user} signed out of {c.Computer}";
            activity.Note(c.Id, DeviceActivity.Link, form.What == "in" ? "Signed in" : "Signed out", null, user, at: at);
            var account = user[(user.LastIndexOf('\\') + 1)..];
            await alerts.Handle(new AlertFact(Event, title, "", Subject: account, SubjectName: user, Computer: c.Computer, Os: c.Os, What: form.What, At: at), stop);
            return Results.Ok();
        });
    }
}
