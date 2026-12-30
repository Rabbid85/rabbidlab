namespace RabbidLab.Server;

public static partial class LinksApi
{
    private static IResult Add(LinkForm form, [AsParameters] LinkServices services) => Save(null, form, services);

    private static IResult Edit(string id, LinkForm form, [AsParameters] LinkServices services) =>
        LinkViewer.Of(services.Context).Find(services.Links, id) is { } link ? Save(link, form, services) : NotFound();

    private static IResult Save(Link? old, LinkForm form, LinkServices services)
    {
        var (context, links, sensors, _, log, settings) = services;
        var viewer = LinkViewer.Of(context);
        var isPrivate = form.Who == "me";
        var refused = RefuseSave(old, isPrivate, viewer, context) ?? Problem(old, form, viewer, services);
        if (refused is not null)
        {
            return refused;
        }

        var saver = new LinkSaver(ActivityLog.Who(context), isPrivate ? viewer.Person : null, DevTools.On(settings));
        var (link, problem) = links.Save(old?.Id, form, saver);
        if (link is null)
        {
            return BadRequest(problem);
        }
        log.Record(
            context,
            "links",
            old is null ? "link.add" : "link.change",
            SavedTitle(old, link, services.Roles),
            target: link.Owner is null ? link.Name : null);

        // sensors are everyone's, a private link can't keep one
        if (isPrivate && old?.Sensor is not null && sensors.Delete(old.Sensor) is { } sensor)
        {
            log.Record(
                context,
                "sensors",
                "sensor.delete",
                $"Deleted the sensor {sensor.Name}. Its link is now only one person's",
                target: sensor.Name);
        }
        return isPrivate || form.Watch is null ? Results.Ok(link) : SetWatch(link, form.Watch, services);
    }

    private static IResult? RefuseSave(Link? old, bool isPrivate, LinkViewer viewer, HttpContext context)
    {
        if (isPrivate && viewer.IsPreview)
        {
            return Previews.Refused();
        }
        if (isPrivate && Access.RefuseUnless(context, Permissions.LinksOwn) is { } refused)
        {
            return refused;
        }

        // making a shared one private takes it away from everyone else
        var isShared = !isPrivate || old is { Owner: null };
        return isShared ? Access.RefuseUnless(context, Permissions.LinksEdit) : null;
    }

    private static IResult? Problem(Link? old, LinkForm form, LinkViewer viewer, LinkServices services)
    {
        var isNewGroup = PlainText.Trimmed(form.Group) is { } group && !services.Links.Groups().Contains(group, Grouping.Same);
        if (isNewGroup && !viewer.Manages)
        {
            return BadRequest("Select one of the groups on Links. Only people who manage links can create groups.");
        }

        var missing = form.Who == "roles" ? (form.Roles ?? []).Find(role => services.Roles.Find(role) is null) : null;
        if (missing is not null)
        {
            return BadRequest($"The role {missing} no longer exists. Select another role.");
        }

        if (form.Who == "me")
        {
            return form.Watch is { On: true }
                ? BadRequest("A link only you see can't have a sensor. Sensors and their alerts are shared.")
                : null;
        }
        if (form.Watch is null)
        {
            return null;
        }

        if (Access.RefuseUnless(services.Context, Permissions.SensorsEdit) is { } refused)
        {
            return refused;
        }
        var problem = form.Watch.On ? services.Sensors.CanWatch(old?.Sensor, Links.Clean(form.Url)) : null;
        return problem is null ? null : BadRequest(problem);
    }

    // everyone with the log reads this, so no names of private links
    private static string SavedTitle(Link? old, Link link, Roles roles)
    {
        var name = link.Owner is null ? link.Name : "a link of their own";
        var title = old is null ? $"Added {name} to Links" : $"Changed {name} on Links";
        if (link.Roles is not { Count: > 0 })
        {
            return title;
        }
        return $"{title}, for {string.Join(", ", link.Roles.Select(id => roles.Find(id)?.Name ?? id))}";
    }

    private static IResult SetWatch(Link link, LinkWatch watch, LinkServices services)
    {
        var (context, links, sensors, _, log, _) = services;
        if (!watch.On)
        {
            if (link.Sensor is null)
            {
                return Results.Ok(link);
            }
            if (sensors.Delete(link.Sensor) is { } deleted)
            {
                log.Record(
                    context,
                    "sensors",
                    "sensor.delete",
                    $"Deleted the sensor {deleted.Name}. The alerts of its link are off",
                    target: deleted.Name);
            }
            return Results.Ok(links.SetSensor(link.Id, null) ?? link);
        }

        var (sensor, problem) = sensors.Watch(link.Sensor, link, watch.Type, ActivityLog.Who(context));
        if (sensor is null)
        {
            return BadRequest(problem);
        }
        if (sensor != link.Sensor)
        {
            log.Record(context, "sensors", "sensor.add", $"Added the sensor {link.Name} to watch the link", target: link.Name);
        }
        return Results.Ok(links.SetSensor(link.Id, sensor) ?? link);
    }

    // --- Select on the page, a lot of links at once ---
    private static IResult Watch(WatchLinksForm form, [AsParameters] LinkServices services)
    {
        var (context, links, sensors, _, log, _) = services;
        var refused = Access.RefuseUnless(context, Permissions.LinksEdit) ?? Access.RefuseUnless(context, Permissions.SensorsEdit);
        if (refused is not null)
        {
            return refused;
        }

        var shared = links.All().Where(link => link.Owner is null).ToDictionary(link => link.Id);
        var toWatch = Picked(form.Watch, shared).Where(link => link.Sensor is null || !sensors.Has(link.Sensor)).ToList();
        var toStop = Picked(form.Unwatch, shared).Where(link => link.Sensor is not null).ToList();

        var skipped = new List<string>();
        foreach (var link in toWatch)
        {
            var problem = sensors.CanWatch(null, link.Url);
            string? sensor = null;
            if (problem is null)
            {
                (sensor, problem) = sensors.Watch(null, link, form.Type, ActivityLog.Who(context));
            }
            if (sensor is null)
            {
                skipped.Add($"{link.Name}: {problem}");
                continue;
            }
            links.SetSensor(link.Id, sensor);
        }
        foreach (var link in toStop)
        {
            sensors.Delete(link.Sensor!);
            links.SetSensor(link.Id, null);
        }

        var watched = toWatch.Count - skipped.Count;
        if (watched + toStop.Count > 0)
        {
            log.Record(context, "links", "link.watch", WatchTitle(watched, toStop.Count));
        }
        return Results.Ok(new { watched, stopped = toStop.Count, skipped });
    }

    private static IEnumerable<Link> Picked(List<string>? ids, Dictionary<string, Link> links) =>
        (ids ?? []).Distinct().Select(links.GetValueOrDefault).OfType<Link>();

    private static string WatchTitle(int watched, int stopped)
    {
        if (watched == 0)
        {
            return $"Turned alerts off for {PlainText.Count(stopped, "link", "links")}";
        }
        var title = $"Turned alerts on for {PlainText.Count(watched, "link", "links")}";
        return stopped == 0 ? title : $"{title}, off for {stopped}";
    }
}
