namespace RabbidLab.Server;

public static class ChannelsApi
{
    public static void MapChannelsApi(this WebApplication app)
    {
        app.MapGet("/api/channels", (HttpContext context, Channels channels, ChannelUses uses) =>
            Access.Can(context, Permissions.SensorsAlerts) ? Results.Ok(channels.View(uses.Of)) : Access.NotAllowed());

        app.MapPost("/api/channels", Add);
        app.MapPost("/api/channels/test", Test);
        app.MapPost("/api/channels/{id}", Change);
        app.MapPost("/api/channels/{id}/level", SetLevel);
        app.MapPost("/api/channels/{id}/delete", Delete);
    }

    private static IResult Add(ChannelForm form, HttpContext context, Channels channels, ChannelUses uses, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }

        var (channel, problem) = channels.Add(form, ActivityLog.Who(context));
        if (channel is null)
        {
            return Results.BadRequest(new { error = problem });
        }
        log.Record(
            context,
            "sensors",
            "channel.add",
            $"Added the notification {channel.Name} ({Channels.KindNames[channel.Kind]})",
            target: channel.Name);
        return Results.Ok(new { id = channel.Id, now = channels.View(uses.Of) });
    }

    private static async Task<IResult> Test(
        ChannelTestForm form,
        HttpContext context,
        Channels channels,
        Alerts alerts,
        CancellationToken stop)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (await channels.Test(form, stop) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        // it works again, so whatever was waiting can go
        if (form is { Id: not null, Form: null })
        {
            alerts.RetrySoon(form.Id);
        }
        return Results.Ok(new { sent = true });
    }

    private static IResult Change(
        string id,
        ChannelForm form,
        HttpContext context,
        Channels channels,
        Alerts alerts,
        ChannelUses uses,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (channels.Change(id, form) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        alerts.RetrySoon(id);
        log.Record(context, "sensors", "channel.change", $"Changed the notification {channels.Name(id)}", target: channels.Name(id));
        return Results.Ok(channels.View(uses.Of));
    }

    private static IResult SetLevel(
        string id,
        ChannelLevelForm form,
        HttpContext context,
        Channels channels,
        ChannelUses uses,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (!channels.SetLevel(id, form.Level ?? ""))
        {
            return Results.BadRequest(new { error = "Notification or severity not found. Refresh the page and try again." });
        }

        log.Record(
            context,
            "sensors",
            "channel.level",
            $"Changed which alerts the notification {channels.Name(id)} gets by severity",
            target: channels.Name(id));
        return Results.Ok(channels.View(uses.Of));
    }

    private static IResult Delete(
        string id,
        HttpContext context,
        Channels channels,
        Alerts alerts,
        EventAlerts events,
        ChannelUses uses,
        ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SensorsAlerts) is { } refused)
        {
            return refused;
        }
        if (id == Channels.Console)
        {
            const string BuiltIn = "The console banner is part of the console and cannot be deleted. Clear it from the alerts that send to it.";
            return Results.BadRequest(new { error = BuiltIn });
        }

        var name = channels.Name(id);
        if (!channels.Remove(id))
        {
            return Results.NotFound(new { error = "Notification not found. It may have been deleted." });
        }

        alerts.Forget(id);
        events.Forget(id);
        log.Record(context, "sensors", "channel.delete", $"Deleted the notification {name}", target: name);
        return Results.Ok(channels.View(uses.Of));
    }
}
