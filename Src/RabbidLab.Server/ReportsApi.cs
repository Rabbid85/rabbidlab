namespace RabbidLab.Server;

public static class ReportsApi
{
    public static void MapReportsApi(this WebApplication app)
    {
        app.MapGet("/api/reports", View);
        app.MapPost("/api/reports/activity", Save);
        app.MapPost("/api/reports/activity/test", Test);
        app.MapPost("/api/reports/sent/{id}/again", Again);
    }

    private static IResult View(HttpContext context, Reports reports) =>
        Access.Can(context, Permissions.ActivityView) ? Results.Ok(reports.View()) : Access.NotAllowed();

    // the report has the whole log in it, so managing alerts isn't enough
    private static IResult? Refused(HttpContext context)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        return Access.Can(context, Permissions.ActivityView) ? null : Access.NotAllowed();
    }

    private static IResult Save(ReportForm form, HttpContext context, Reports reports, Channels channels, ActivityLog log)
    {
        if (Refused(context) is { } refused)
        {
            return refused;
        }

        var wasOn = reports.Settings().On;
        if (reports.Save(form) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var settings = reports.Settings();
        var to = settings.To.Count > 0 ? PlainText.Listed([.. settings.To.Select(channels.Name)]) : "no notifications yet";
        var detail = $"{ReportSchedule.Words(settings)}, {ReportSchedule.Covers(settings.Covers)}, to {to}";
        log.Record(context, "admin", "report.settings", $"{WhatChanged(wasOn, settings.On)} the scheduled Activity report", "ok", detail);
        return Results.Ok(reports.View());
    }

    private static string WhatChanged(bool wasOn, bool isOn)
    {
        if (wasOn == isOn)
        {
            return "Changed";
        }
        return isOn ? "Turned on" : "Turned off";
    }

    private static async Task<IResult> Test(ReportForm form, HttpContext context, Reports reports, CancellationToken stop)
    {
        if (Refused(context) is { } refused)
        {
            return refused;
        }

        var saved = reports.Settings();
        var to = form.To ?? saved.To;
        if (to.Count == 0)
        {
            return Results.BadRequest(new { error = "Select at least one email notification under Send to." });
        }

        var covers = form.Covers is { } days && ReportSchedule.Spans.Contains(days) ? days : saved.Covers;
        var sent = await reports.Test(to, covers, ReportSender.From(context), stop);
        return Answer(sent, reports);
    }

    private static async Task<IResult> Again(string id, HttpContext context, Reports reports, CancellationToken stop)
    {
        if (Refused(context) is { } refused)
        {
            return refused;
        }

        var sent = await reports.Again(id, ReportSender.From(context), stop);
        return sent is null
            ? Results.NotFound(new { error = "Report not found. It may have been removed from the list." })
            : Answer(sent, reports);
    }

    // a failed one is on the list too, so the page gets the new list either way
    private static IResult Answer(ReportSent sent, Reports reports) => sent.Outcome == "failed"
        ? Results.BadRequest(new { error = sent.Why, now = reports.View() })
        : Results.Ok(new { sent, now = reports.View() });
}
