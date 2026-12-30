namespace RabbidLab.Server;

public static class LinkGroupsApi
{
    public static void MapLinkGroupsApi(this WebApplication app)
    {
        app.MapPost("/api/links/groups", Add);
        app.MapPost("/api/links/groups/rename", Rename);
        app.MapPost("/api/links/groups/delete", Delete);
        app.MapPost("/api/links/groups/order", Order);
    }

    private static IResult Add(GroupForm form, HttpContext context, Links links, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
        {
            return refused;
        }
        if (links.AddGroup(form.Name) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }
        log.Record(context, "links", "link.group.add", $"Created the group {form.Name!.Trim()} on Links", target: form.Name.Trim());
        return Results.Ok(LinkViews.Page(context, links));
    }

    private static IResult Rename(GroupForm form, HttpContext context, Links links, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
        {
            return refused;
        }
        if (links.RenameGroup(form.Name, form.To) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }
        log.Record(
            context,
            "links",
            "link.group.rename",
            $"Renamed the group {form.Name!.Trim()} to {form.To!.Trim()} on Links",
            target: form.To.Trim());
        return Results.Ok(LinkViews.Page(context, links));
    }

    private static IResult Delete(GroupForm form, HttpContext context, Links links, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
        {
            return refused;
        }
        if (links.DeleteGroup(form.Name) is not { } moved)
        {
            return Results.NotFound(new { error = "Group not found. It may have been deleted." });
        }

        var ending = moved == 0 ? "" : $" ({PlainText.Count(moved, "link", "links")} moved to no group)";
        log.Record(
            context,
            "links",
            "link.group.delete",
            $"Deleted the group {form.Name!.Trim()} from Links{ending}",
            target: form.Name.Trim());
        return Results.Ok(LinkViews.Page(context, links));
    }

    private static IResult Order(GroupForm form, HttpContext context, Links links, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.LinksEdit) is { } refused)
        {
            return refused;
        }
        links.OrderGroups(form.Names);
        log.Record(context, "links", "link.group.order", "Reordered the groups on Links");
        return Results.Ok(LinkViews.Page(context, links));
    }
}
