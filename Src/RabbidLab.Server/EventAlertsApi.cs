namespace RabbidLab.Server;

public static class EventAlertsApi
{
    public static void AddEventAlerts(this IServiceCollection services)
    {
        services.AddSingleton<EventAlerts>();
        services.AddSingleton<SignInLearning>();
        services.AddSingleton<EventAlertsView>();
        services.AddHostedService<EventAlertWorker>();
    }

    public static void MapEventAlertsApi(this WebApplication app)
    {
        app.MapGet("/api/event-alerts", (HttpContext context, EventAlertsView view) =>
            Access.Can(context, Permissions.SensorsAlerts) ? Results.Ok(view.All()) : Access.NotAllowed());

        app.MapPost("/api/event-alerts/rules", Add);
        app.MapPost("/api/event-alerts/rules/{id}", Save);
        app.MapPost("/api/event-alerts/rules/{id}/delete", Delete);
        app.MapPost("/api/event-alerts/rules/{id}/test", Test);
        app.MapPost("/api/event-alerts/ack", Acknowledge);
        app.MapPost("/api/event-alerts/fired/{id}/approval", Approve);
        app.MapPost("/api/event-alerts/learning", SetLearning);
    }

    private static IResult Add(
        EventRuleForm form,
        HttpContext context,
        EventAlerts alerts,
        Channels channels,
        PersonJobs workflows,
        EventAlertsView view,
        ActivityLog log) => Save(null, form, context, alerts, channels, workflows, view, log);

    private static IResult Save(
        string? id,
        EventRuleForm form,
        HttpContext context,
        EventAlerts alerts,
        Channels channels,
        PersonJobs workflows,
        EventAlertsView view,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }

        var channelIds = channels.Picks().Select(channel => channel.Id).ToList();
        var workflowIds = workflows.ForAlerts().Select(workflow => workflow.Id).ToList();
        var (rule, problem) = alerts.Save(id, form, ActivityLog.Who(context), channelIds, workflowIds);
        if (rule is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var about = (rule.AboutName ?? rule.About) is { } name ? $" about {name}" : "";
        if (id is null)
        {
            log.Record(
                context,
                "sensors",
                "alerts.event.add",
                $"Added the alert {EventAlerts.NameOf(rule)}{about}",
                target: EventAlerts.NameOf(rule));
        }
        else
        {
            log.Record(
                context,
                "sensors",
                "alerts.event.change",
                $"Changed the alert {EventAlerts.NameOf(rule)}{about}",
                target: EventAlerts.NameOf(rule));
        }
        return Results.Ok(new { id = rule.Id, now = view.All() });
    }

    private static IResult Delete(string id, HttpContext context, EventAlerts alerts, EventAlertsView view, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }

        var rule = alerts.Rule(id);
        if (rule is null || !alerts.Delete(id))
        {
            return Results.NotFound(new { error = "Alert not found. It may have been deleted." });
        }
        log.Record(
            context,
            "sensors",
            "alerts.event.delete",
            $"Deleted the alert {EventAlerts.NameOf(rule)}",
            target: EventAlerts.NameOf(rule));
        return Results.Ok(new { now = view.All() });
    }

    private static async Task<IResult> Test(string id, HttpContext context, EventAlerts alerts, CancellationToken stop)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        return await alerts.Test(id, stop) is { } problem
            ? Results.BadRequest(new { error = problem })
            : Results.Ok(new { sent = true });
    }

    private static IResult Acknowledge(AckForm form, HttpContext context, EventAlerts alerts, EventAlertsView view, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }

        var count = alerts.Ack(form.Ids, ActivityLog.Who(context));
        if (count > 0)
        {
            log.Record(context, "sensors", "alerts.ack", $"Acknowledged {PlainText.Count(count, "alert", "alerts")}");
        }
        return Results.Ok(new { acknowledged = count, now = view.All() });
    }

    private static IResult Approve(
        string id,
        ApprovalForm form,
        HttpContext context,
        EventAlerts alerts,
        EventAlertsView view,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (alerts.Approve(id, form.State ?? "", ActivityLog.Who(context), form.Run) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var what = form.State == "approved" ? "Approved" : "Dismissed";
        log.Record(context, "sensors", "alerts.approval", $"{what} the workflow on an alert");
        return Results.Ok(new { now = view.All() });
    }

    private static IResult SetLearning(
        LearningForm form,
        HttpContext context,
        SignInLearning learning,
        EventAlertsView view,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (form.Days is not (7 or 14 or 30))
        {
            return Results.BadRequest(new { error = "Select 7, 14 or 30 days." });
        }

        learning.SetDays(form.Days.Value);
        log.Record(context, "sensors", "alerts.learning", $"Set the learning period for unusual sign-ins to {form.Days} days");
        return Results.Ok(new { now = view.All() });
    }
}
