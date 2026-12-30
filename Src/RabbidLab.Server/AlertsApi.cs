namespace RabbidLab.Server;

public static class AlertsApi
{
    public static void MapAlertsApi(this WebApplication app)
    {
        app.MapGet("/api/alerts", (HttpContext context, Alerts alerts, Sensors sensors) =>
            Access.Can(context, Permissions.SensorsAlerts) ? Results.Ok(View(alerts, sensors)) : Access.NotAllowed());

        app.MapGet("/api/alerts/history", (int? days, bool? failed, string? find, HttpContext context, Alerts alerts) =>
            Access.Can(context, Permissions.SensorsAlerts)
                ? Results.Ok(alerts.History(days ?? 7, failed == true, find))
                : Access.NotAllowed());

        app.MapPost("/api/alerts/rules/{key}", SaveRule);
        app.MapPost("/api/alerts/quiet", SaveQuiet);
        app.MapPost("/api/alerts/types", AddType);
        app.MapPost("/api/alerts/types/{id}", ChangeType);
        app.MapPost("/api/alerts/types/{id}/delete", DeleteType);
    }

    private static object View(Alerts alerts, Sensors sensors) => new
    {
        now = alerts.View(),
        counts = sensors.RuleCounts(),
        gather = sensors.Gathering(),
    };

    private static IResult SaveRule(string key, AlertSettingForm form, HttpContext context, Alerts alerts, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (alerts.Save(key, form) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        log.Record(context, "sensors", "alerts.rule", $"Changed the alert rule {Alerts.NameOf(key)}", target: Alerts.NameOf(key));
        return Results.Ok(View(alerts, sensors));
    }

    private static IResult SaveQuiet(QuietForm form, HttpContext context, Alerts alerts, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (alerts.SetQuiet(form) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        log.Record(context, "sensors", "alerts.quiet", "Changed the quiet hours");
        return Results.Ok(View(alerts, sensors));
    }

    private static IResult AddType(AlertTypeForm form, HttpContext context, Alerts alerts, Sensors sensors, ActivityLog log) =>
        SaveType(null, form, context, alerts, sensors, log);

    private static IResult ChangeType(
        string id,
        AlertTypeForm form,
        HttpContext context,
        Alerts alerts,
        Sensors sensors,
        ActivityLog log) =>
        SaveType(id, form, context, alerts, sensors, log);

    private static IResult SaveType(
        string? id,
        AlertTypeForm form,
        HttpContext context,
        Alerts alerts,
        Sensors sensors,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }

        var (type, problem) = alerts.SaveType(id, form);
        if (type is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        if (id is null)
        {
            log.Record(context, "sensors", "alerts.type.add", $"Added the alert type {type.Name}", target: type.Name);
        }
        else
        {
            log.Record(context, "sensors", "alerts.type.change", $"Changed the alert type {type.Name}", target: type.Name);
        }
        return Results.Ok(new
        {
            id = type.Id,
            now = alerts.View(),
            counts = sensors.RuleCounts(),
            gather = sensors.Gathering(),
        });
    }

    private static IResult DeleteType(string id, HttpContext context, Alerts alerts, Sensors sensors, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }

        var name = alerts.Type(id)?.Name;
        var (movedTo, problem) = alerts.DeleteType(id);
        if (movedTo is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var moved = sensors.Retype(id, movedTo);
        var text = $"Deleted the alert type {name}. Moved {PlainText.Count(moved, "sensor", "sensors")} to {alerts.Type(movedTo)?.Name}";
        log.Record(context, "sensors", "alerts.type.delete", text, target: name);
        return Results.Ok(new
        {
            moved,
            now = alerts.View(),
            counts = sensors.RuleCounts(),
            gather = sensors.Gathering(),
        });
    }
}
