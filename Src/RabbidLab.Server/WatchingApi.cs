namespace RabbidLab.Server;

/// <summary>no Id adds one. What's left out stays as it is</summary>
public sealed record WatchForm(
    string? Id,
    string? Name,
    List<WatchMatch>? Matches,
    string? Group = null,
    bool? Start = null,
    bool? Install = null,
    bool? Arrive = null,
    bool? End = null,
    bool? On = null,
    bool? Block = null);

public sealed record WatchOnForm(bool On);

/// <summary>what a client sends when it sees one</summary>
public sealed record SeenForm(
    string? Program,
    string? How,
    string? Path = null,
    string? User = null,
    string? Command = null,
    string? Hash = null,
    string? Source = null,
    string? By = null,
    string? Value = null,
    bool Ended = false,
    string? EndProblem = null,
    string? At = null,
    bool Blocked = false,
    int Pid = 0,
    string? Started = null,
    bool FileBlocked = false);

/// <summary>watched programs</summary>
public static class WatchingApi
{
    private const int MostListed = 500;

    public static void MapWatchingApi(this WebApplication app)
    {
        // the alerts need the program names before anyone opens the page
        _ = app.Services.GetRequiredService<Watching>();

        app.MapGet("/api/devices/watch", List);
        app.MapPost("/api/devices/watch", Save);
        app.MapPost("/api/devices/watch/{id}/on", SetOn);
        app.MapPost("/api/devices/watch/{id}/delete", Delete);
        app.MapPost("/api/clients/seen", Seen);
    }

    private static IResult List(HttpContext context, Watching watching, EventAlerts alerts, Channels channels)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var seen = watching.Seen();
        var perProgram = seen.ToLookup(s => s.Program);
        var hidden = DeviceGroups.HiddenIds(context);
        var programs = watching.All().Select(program =>
        {
            var sightings = perProgram[program.Id];
            var newest = sightings.FirstOrDefault();
            var sendTo = alerts.ProgramChannels(program.Name);
            return new
            {
                program.Id,
                program.Name,
                matches = program.Matches.Select(match => new { match.By, match.Value }),
                program.Group,
                program.Start,
                program.Install,
                program.Arrive,
                program.End,
                program.Block,
                program.On,
                builtIn = program.From == "builtin",
                program.By,
                program.Changed,
                allowed = program.Allowed.Select(one => new { one.Id, one.Computer, one.Path, one.Command, one.By, one.At }),
                seen = sightings.Sum(s => s.Times),
                last = newest?.Last,
                lastOn = newest?.Computer,
                sendTo = channels.NamesOf(sendTo),
                loud = sendTo.Contains(Channels.Console),
                alert = alerts.ProgramRules(program.Name).FirstOrDefault()?.Id,
            };
        });
        return Results.Ok(new
        {
            programs,
            // where a new program's alert would go
            sendTo = channels.NamesOf(alerts.ProgramChannels("")),
            alert = alerts.ProgramRules("").FirstOrDefault()?.Id,
            seen = seen.Where(s => !hidden.Contains(s.Client)).Take(MostListed).Select(ToRow),
            by = WatchBy.Words,
            canAlerts = Access.Can(context, Permissions.SensorsAlerts),
            needs = Watching.Since,
        });
    }

    private static object ToRow(Sighting seen) => new
    {
        seen.Id,
        seen.At,
        seen.Last,
        seen.Times,
        seen.Program,
        seen.ProgramName,
        seen.Client,
        seen.Computer,
        seen.User,
        seen.How,
        seen.Path,
        seen.Command,
        seen.Hash,
        seen.Source,
        seen.By,
        seen.Value,
        seen.Ended,
        seen.EndProblem,
        seen.Blocked,
        seen.FileBlocked,
        seen.Gone,
    };

    private static IResult Save(WatchForm form, HttpContext context, Watching watching, Confirmations confirm, ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.SeatsWatch) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        var (program, problem) = watching.Save(form, ActivityLog.Who(context));
        if (program is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var ways = program.Matches.Select(match => $"{WatchBy.Words[match.By].ToLowerInvariant()} {match.Value}");
        var ends = program.End ? "Blocked. " : "";
        var blocks = program.Block ? "The computer's network is blocked when it is seen. " : "";
        log.Record(
            context,
            "clients",
            "watch.save",
            $"{(string.IsNullOrEmpty(form.Id) ? "Added" : "Changed")} the watched program {program.Name}",
            "ok",
            $"On {watching.Where(program)}. {ends}{blocks}Matched by {string.Join("; ", ways)}",
            target: program.Name);
        return Results.Ok(new { id = program.Id });
    }

    private static IResult SetOn(string id, WatchOnForm form, HttpContext context, Watching watching, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsWatch) is { } refused)
        {
            return refused;
        }

        if (watching.SetOn(id, form.On, ActivityLog.Who(context)) is not { } program)
        {
            return NotThere();
        }

        log.Record(
            context,
            "clients",
            "watch.on",
            $"{(form.On ? "Started" : "Stopped")} watching for {program.Name}",
            target: program.Name);
        return Results.Ok();
    }

    private static IResult Delete(string id, HttpContext context, Watching watching, Confirmations confirm, ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.SeatsWatch) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (watching.Delete(id) is not { } program)
        {
            return NotThere();
        }

        log.Record(context, "clients", "watch.delete", $"Deleted the watched program {program.Name}", target: program.Name);
        return Results.Ok();
    }

    private static async Task<IResult> Seen(
        SeenForm form,
        HttpContext context,
        Clients clients,
        Watching watching,
        EventAlerts alerts,
        DeviceActivity activity,
        ActivityLog log,
        CancellationToken stop)
    {
        if (ClientAuth.Caller(context, clients) is not { Approved: not null } client)
        {
            return ClientAuth.Unknown();
        }

        if (watching.IsAllowed(client, form))
        {
            return Results.Ok(new { known = true });
        }

        if (watching.Saw(client, form) is not var (seen, program, isNew))
        {
            return Results.Ok(new { known = false });
        }

        // don't wait for the next check-in to show it
        if (form.Blocked && client.Blocked is null)
        {
            clients.Block(client.Id, "The client", $"{program.Name} was seen on this computer.", isSeen: true);
        }

        if (isNew)
        {
            var title = Watching.Title(seen);
            var text = Watching.Text(seen, program);
            activity.Note(client.Id, DeviceActivity.Watch, title, text, seen.User, bad: true);
            log.Record(
                $"The client on {client.Computer}",
                ActivityLog.Address(context),
                "clients",
                "watch.seen",
                title,
                "warning",
                text,
                target: client.Computer);

            // whoever a file belongs to didn't necessarily put it there
            var account = seen.How == Watching.Arrived ? null : seen.User?.Split('\\')[^1];
            var fact = new AlertFact(
                Watching.Event,
                title,
                text,
                Subject: account,
                Computer: client.Computer,
                Os: client.Os,
                What: seen.How,
                At: seen.Last,
                Program: program.Name,
                Sighting: seen.Id);
            await alerts.Handle(fact, stop);
        }
        return Results.Ok(new { known = true });
    }

    private static IResult NotThere() => Results.NotFound(new { error = "That program is no longer on the list." });
}
