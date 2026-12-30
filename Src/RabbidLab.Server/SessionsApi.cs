namespace RabbidLab.Server;

/// <summary>the id a console tab gave itself when it opened</summary>
public sealed record TabForm(string? Id, bool Gone = false);

public static class SessionsApi
{
    private const int LongestTabId = 64;

    public static void MapSessionsApi(this WebApplication app)
    {
        app.Lifetime.ApplicationStopping.Register(() => app.Services.GetRequiredService<Sessions>().Flush());

        app.MapGet("/api/sessions", ReadAll);
        app.MapPost("/api/sessions/active", Touch);
        app.MapPost("/api/sessions/tab", ReportTab);
        app.MapPost("/api/sessions/{id}/signout", SignOut);
    }

    // everybody's for who may see them, or only your own
    private static IResult ReadAll(HttpContext context, Sessions sessions, Roles roles)
    {
        var canSeeAll = Access.Can(context, Permissions.SessionsView);
        var current = Sessions.Current(context);
        var shown = sessions.All().Where(session => canSeeAll || IsOwn(session, context));
        return Results.Ok(shown.Select(session => new
        {
            id = session.Id,
            username = session.Username,
            name = session.Name,
            roles = Roles.Brief(roles.Of(Who.Of(session))),
            source = session.Source,
            remembered = session.Remembered,
            started = session.Started,
            lastSeen = session.LastSeen,
            address = Addresses.Normal(session.Address) ?? session.Address,
            device = BrowserName.From(session.Agent),
            current = session.Id == current,
        }));
    }

    // a click, key or scroll, sign out when idle counts from the last one
    private static IResult Touch(HttpContext context, Sessions sessions, SettingsStore settings)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        if (Sessions.Current(context) is { } id)
        {
            sessions.Touch(id);
        }

        return Results.Ok(new { idle = settings.Current.IdleMinutes });
    }

    // every 30 seconds while a tab is open, and once more when it closes
    private static IResult ReportTab(TabForm form, HttpContext context, Sessions sessions)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        var tab = form.Id ?? "";
        if (tab.Length is 0 or > LongestTabId || !tab.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '-'))
        {
            return Results.BadRequest(new { error = "The tab ID is not valid." });
        }

        if (Sessions.Current(context) is { } id)
        {
            sessions.Tab(id, tab, form.Gone);
        }

        return Results.Ok();
    }

    private static IResult SignOut(string id, HttpContext context, Sessions sessions, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        if (sessions.Find(id) is not { } session)
        {
            return Results.NotFound(new { error = "The session has already ended." });
        }

        if (!IsOwn(session, context) && !Access.Can(context, Permissions.SessionsSignOut))
        {
            return Access.NotAllowed();
        }

        sessions.End(id);
        var device = BrowserName.From(session.Agent);
        log.Record(context, "sign-in", "session.end", $"Signed out {session.Name} ({session.Username}) on {device}", target: session.Name);
        return Results.Ok(new { ended = id });
    }

    private static bool IsOwn(Session session, HttpContext context)
    {
        var me = Who.Of(context.User);
        return session.Username == me.Username && session.Source == me.Source && session.Domain == me.Domain;
    }
}
