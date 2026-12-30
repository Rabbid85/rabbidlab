using System.Text.Json;

namespace RabbidLab.Server;

public static partial class LinksApi
{
    // a slow site can't hold up refreshing the rest
    private static readonly TimeSpan RefreshTimeout = TimeSpan.FromSeconds(8);

    public static void MapLinksApi(this WebApplication app)
    {
        app.MapGet("/api/links", View);
        app.MapGet("/api/links/states", States);
        app.MapPost("/api/links/check", CheckNow);
        app.MapPost("/api/links/checks", SetChecks);
        app.MapPost("/api/links/arrange", Arrange);
        app.MapGet("/api/links/export", Export);
        app.MapPost("/api/links/import", Import);
        app.MapPost("/api/links/look", Look);
        app.MapPost("/api/links/hide", Hide);
        app.MapPost("/api/links/layout", SetLayout);
        app.MapPost("/api/links/watch", Watch);
        app.MapPost("/api/links", Add);
        app.MapPost("/api/links/{id}", Edit);
        app.MapPost("/api/links/{id}/opened", Opened);
        app.MapPost("/api/links/{id}/refresh", Refresh);
        app.MapPost("/api/links/{id}/delete", Delete);
    }

    private static IResult NotFound() => Results.NotFound(new { error = "Link not found. It may have been deleted." });

    private static IResult BadRequest(string? error) => Results.BadRequest(new { error });

    private static IResult View(HttpContext context, Links links) =>
        Access.Can(context, Permissions.LinksView) ? Results.Ok(LinkViews.Page(context, links)) : Access.NotAllowed();

    // --- checks ---
    private static async Task<IResult> States(HttpContext context, Links links, Sensors sensors)
    {
        if (!Access.Can(context, Permissions.LinksView))
        {
            return Access.NotAllowed();
        }
        var states = await links.States(context.RequestAborted, sensors.Has);
        return Results.Ok(LinkViews.States(context, links, sensors, states));
    }

    private static async Task<IResult> CheckNow(HttpContext context, Links links, Sensors sensors)
    {
        if (Access.RefuseUnless(context, Permissions.LinksView) is { } refused)
        {
            return refused;
        }
        var states = await links.CheckNow(context.RequestAborted, sensors.Has);
        return Results.Ok(LinkViews.States(context, links, sensors, states));
    }

    private static async Task<IResult> SetChecks(LinkChecksForm form, HttpContext context, Links links, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
        {
            return refused;
        }

        if (form.Describe is { } describe)
        {
            links.SetDescribe(describe);
            log.Record(context, "links", "link.describe", $"{(describe ? "Enabled" : "Disabled")} auto-filled descriptions on Links");
            if (describe)
            {
                await links.Describing().WaitAsync(context.RequestAborted);
            }
        }

        if (form.Describe is null || form.Every is not null || form.DownAfter is not null)
        {
            if (links.SetChecks(form.Every, form.DownAfter) is { } problem)
            {
                return BadRequest(problem);
            }
            log.Record(context, "links", "link.checks", ChecksTitle(links));
        }
        return Results.Ok(LinkViews.Page(context, links));
    }

    private static string ChecksTitle(Links links)
    {
        var (every, downAfter) = links.Checks();
        var when = downAfter == 0 ? "on the first failed check" : $"after {Span(downAfter)} with no response";
        return $"Set Links to check every {Span(every)} and mark a link down {when}";
    }

    private static string Span(int seconds) => seconds switch
    {
        60 => "minute",
        < 60 => $"{seconds} seconds",
        _ => $"{seconds / 60} minutes",
    };

    // --- everyone's page ---
    private static IResult Arrange(LinkArrangeForm form, HttpContext context, Links links, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
        {
            return refused;
        }
        if (links.Arrange(form.Group, form.Ids) is { } problem)
        {
            return BadRequest(problem);
        }

        var where = PlainText.Trimmed(form.Group) is { } group ? $"in {group}" : "with no group";
        log.Record(context, "links", "link.arrange", $"Arranged the links {where} on Links");
        return Results.Ok(LinkViews.Page(context, links));
    }

    private static IResult Export(HttpContext context, Links links, ActivityLog log, TimeProvider clock)
    {
        if (!Access.Can(context, Permissions.LinksEdit))
        {
            return Access.NotAllowed();
        }

        log.Record(context, "links", "link.export", "Exported Links to a file");
        var file = JsonSerializer.SerializeToUtf8Bytes(links.Export(), JsonStyle.Indented);
        return Results.File(file, "application/json", $"rabbidlab-links-{clock.GetLocalNow():yyyy-MM-dd}.json");
    }

    private static IResult Import(LinksExport file, HttpContext context, Links links, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
        {
            return refused;
        }
        if (links.Import(file, ActivityLog.Who(context)) is not { } done)
        {
            return BadRequest("The file is not a Rabbid Lab Links export.");
        }

        var added = $"{PlainText.Count(done.Links, "link", "links")} and {PlainText.Count(done.Groups, "group", "groups")}";
        log.Record(context, "links", "link.import", $"Imported {added} to Links from a file");
        return Results.Ok(new
        {
            done.Links,
            done.Groups,
            done.Skipped,
            done.Refused,
            done.Checks,
            now = LinkViews.Page(context, links),
        });
    }

    // --- your own page, nobody needs that in the activity log ---
    private static IResult Hide(LinkHideForm form, HttpContext context, Links links)
    {
        if (Access.RefuseUnless(context, Permissions.LinksView) is { } refused)
        {
            return refused;
        }

        var viewer = LinkViewer.Of(context);
        if (viewer.Find(links, form.Id) is not { } link || !links.Hide(viewer.Person, link.Id, form.Hidden))
        {
            return NotFound();
        }
        return Results.Ok(LinkViews.Page(context, links));
    }

    private static IResult Opened(string id, HttpContext context, Links links, LinkOpens opens)
    {
        if (Access.RefuseUnless(context, Permissions.LinksView) is { } refused)
        {
            return refused;
        }

        var viewer = LinkViewer.Of(context);
        return viewer.Find(links, id) is { } link ? Results.Ok(opens.Opened(viewer.Person, link.Id)) : NotFound();
    }

    private static IResult SetLayout(LinkLayoutForm form, HttpContext context, Links links, LinkLayouts layouts)
    {
        if (Access.RefuseUnless(context, Permissions.LinksView) is { } refused)
        {
            return refused;
        }

        var viewer = LinkViewer.Of(context);
        var visible = links.All().Where(viewer.Sees).Select(link => link.Id).ToHashSet();
        try
        {
            return Results.Ok(layouts.Set(viewer.Person, form, visible));
        }
        catch (ToolProblem e)
        {
            return BadRequest(e.Message);
        }
    }

    // --- one link ---
    private static async Task<IResult> Look(LinkForm form, HttpContext context, Links links, SettingsStore settings)
    {
        var permission = Access.Can(context, Permissions.LinksEdit) ? Permissions.LinksEdit : Permissions.LinksOwn;
        if (Access.RefuseUnless(context, permission) is { } refused)
        {
            return refused;
        }

        if (DevTools.On(settings) && DevTools.IsTest(form.Url))
        {
            return Results.Ok(await DevTools.Look(form.Url!, context.RequestAborted));
        }
        var options = new LookOptions(Describe: links.Describes());
        return Results.Ok(await SiteReader.Look(form.Url, options, context.RequestAborted));
    }

    // one at a time, so the page can show how far it is
    private static async Task<IResult> Refresh(string id, HttpContext context, Links links, ActivityLog log)
    {
        if (LinkViewer.Of(context).Find(links, id) is not { } link)
        {
            return NotFound();
        }
        if (Access.RefuseUnless(context, link.Owner is null ? Permissions.LinksEdit : Permissions.LinksOwn) is { } refused)
        {
            return refused;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        timeout.CancelAfter(RefreshTimeout);
        if (await links.Refresh(id, timeout.Token) is not { } done)
        {
            return NotFound();
        }

        if (done.Changed.Count > 0)
        {
            var name = done.Link.Owner is null ? done.Link.Name : "a link of their own";
            log.Record(
                context,
                "links",
                "link.refresh",
                $"Refreshed the {PlainText.Listed(done.Changed)} of {name}",
                target: done.Link.Owner is null ? name : null);
        }
        return Results.Ok(new { link = done.Link, changed = done.Changed, problem = done.Problem });
    }

    private static IResult Delete(string id, [AsParameters] LinkServices services, LinkOpens opens, LinkLayouts layouts)
    {
        var (context, links, sensors, _, log, _) = services;
        if (LinkViewer.Of(context).Find(links, id) is not { } link)
        {
            return NotFound();
        }

        // your own is always yours to delete, even when you can't add them any more
        if (Access.RefuseUnless(context, link.Owner is null ? Permissions.LinksEdit : Permissions.LinksView) is { } refused)
        {
            return refused;
        }
        if (links.Delete(id) is null)
        {
            return NotFound();
        }

        opens.Forget(id);
        layouts.Forget(id);
        var title = link.Owner is null ? $"Deleted {link.Name} from Links" : "Deleted a link of their own from Links";
        log.Record(context, "links", "link.delete", title, target: link.Owner is null ? link.Name : null);
        if (link.Sensor is not null && sensors.Delete(link.Sensor) is { } sensor)
        {
            log.Record(
                context,
                "sensors",
                "sensor.delete",
                $"Deleted the sensor {sensor.Name}, which watched the deleted link",
                target: sensor.Name);
        }
        return Results.Ok();
    }
}

public readonly record struct LinkServices(
    HttpContext Context,
    Links Links,
    Sensors Sensors,
    Roles Roles,
    ActivityLog Log,
    SettingsStore Settings);
