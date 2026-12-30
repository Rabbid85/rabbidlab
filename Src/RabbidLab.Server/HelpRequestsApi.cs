namespace RabbidLab.Server;

/// <summary>Ask IT for help on the computers, and its settings page</summary>
public static class HelpRequestsApi
{
    private const int LongestLogTitle = 60;
    private const int LongestNoteTitle = 120;

    public static void MapHelpRequestsApi(this WebApplication app)
    {
        app.MapPost("/api/clients/help", Ask);
        app.MapGet("/api/help-requests", View);
        app.MapPost("/api/help-requests", Save);
        app.MapPost("/api/help-requests/test", Test);
    }

    private static async Task<IResult> Ask(
        HelpForm form,
        HttpContext context,
        Clients clients,
        HelpRequests help,
        DevicePolicies policies,
        ActivityLog log,
        DeviceActivity activity,
        CancellationToken stop)
    {
        if (ClientAuth.Caller(context, clients) is not { Approved: not null } client)
        {
            return ClientAuth.Unknown();
        }

        var problem = await help.Send(client, form, policies.For(client), stop);
        var isSent = problem is null;
        var title = (form.Title ?? "").Trim();
        var details = new[] { Shorten(title, LongestNoteTitle), problem }.Where(text => !string.IsNullOrEmpty(text));
        log.Record(
            $"The client on {client.Computer}",
            ActivityLog.Address(context),
            "clients",
            HelpAsked.Action,
            $"Help request from {client.Computer}: {Shorten(title, LongestLogTitle)}",
            isSent ? "ok" : "failed",
            problem,
            target: client.Computer);
        activity.Note(
            client.Id,
            DeviceActivity.Help,
            isSent ? "Help request" : "Help request not sent",
            string.Join(". ", details),
            client.User,
            bad: !isSent);
        return isSent ? Results.Ok() : Results.BadRequest(new { error = problem });
    }

    private static IResult View(HttpContext context, HelpRequests help) =>
        Access.Can(context, Permissions.SeatsSettings) ? Results.Ok(help.View()) : Access.NotAllowed();

    private static IResult Save(HelpSettingsForm form, HttpContext context, HelpRequests help, ActivityLog log)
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
    }

    private static async Task<IResult> Test(HttpContext context, HelpRequests help, CancellationToken stop)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
        {
            return refused;
        }

        var problem = await help.Test(context.User.Identity?.Name ?? "Someone", stop);
        return problem is null ? Results.Ok() : Results.BadRequest(new { error = problem });
    }

    private static string Shorten(string text, int longest) => text.Length > longest ? text[..longest] + "…" : text;
}
