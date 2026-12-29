namespace RabbidLab.Server;

/// <summary>what the Links page gets</summary>
internal static class LinkViews
{
    /// <summary>what this person sees and didn't hide</summary>
    public static IEnumerable<Link> SeenBy(HttpContext context, Links links)
    {
        var viewer = LinkViewer.Of(context);
        var hidden = links.HiddenOf(viewer.Person).ToHashSet();
        return links.All().Where(link => viewer.Sees(link) && !hidden.Contains(link.Id));
    }

    public static object Page(HttpContext context, Links links)
    {
        var viewer = LinkViewer.Of(context);
        var groups = links.Groups();
        var (every, downAfter) = links.Checks();
        var services = context.RequestServices;
        return new
        {
            links = InOrder(links.All().Where(viewer.Sees), groups),
            groups,
            checks = new { every, downAfter, describe = links.Describes() },
            revision = links.Revision,
            hidden = links.HiddenOf(viewer.Person),
            opened = services.GetRequiredService<LinkOpens>().Of(viewer.Person),
            layout = services.GetRequiredService<LinkLayouts>().Of(viewer.Person),
            me = viewer.Person,
            roles = RoleChoices(services.GetRequiredService<Roles>()),
        };
    }

    private static IEnumerable<Link> InOrder(IEnumerable<Link> links, IReadOnlyList<string> groups)
    {
        var places = groups.Index().ToDictionary(group => group.Item, group => group.Index, Grouping.Same);
        return links
            .OrderBy(link => places.GetValueOrDefault(link.Group ?? "", int.MaxValue))
            .ThenBy(link => link.Place ?? int.MaxValue)
            .ThenBy(link => link.Name, StringComparer.OrdinalIgnoreCase);
    }

    // everyone is a User, and an Admin sees them all anyway
    private static IEnumerable<object> RoleChoices(Roles roles) => roles.Snapshot().Roles
        .Where(role => role.Id is not (Roles.Admin or Roles.User))
        .Select(role => new { id = role.Id, name = role.Name, color = role.Color });

    /// <summary>a watched link shows what its sensor found</summary>
    public static LinkStates States(HttpContext context, Links links, Sensors sensors, LinkStates now)
    {
        var viewer = LinkViewer.Of(context);
        var time = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var states = new Dictionary<string, LinkState>();
        foreach (var link in links.All().Where(viewer.Sees))
        {
            var state = link.Sensor is null ? null : sensors.AsLink(link.Sensor);
            state ??= now.States.GetValueOrDefault(link.Id);
            if (state is null)
            {
                continue;
            }

            states[link.Id] = state with
            {
                Alert = link.Sensor is null ? null : sensors.AlertOf(link.Sensor),
                Cert = SiteCerts.Of(link.Url, time),
            };
        }
        return now with { States = states };
    }
}
