namespace RabbidLab.Server;

/// <summary>a new group, or a new name for the one with this id</summary>
public sealed record DeviceGroupForm(string? Id, string? Name, string? Parent);

/// <summary>no group means back to the one each computer gets by itself</summary>
public sealed record GroupMoveForm(List<string>? Clients, string? Group, string? Reason);

/// <summary>the groups, and moving computers between them</summary>
public static class GroupsApi
{
    public static void MapGroupsApi(this WebApplication app)
    {
        app.MapGet("/api/devices/groups", (HttpContext context, DeviceGroups groups, Clients clients, Roles roles) =>
        {
            var canSee = Access.Can(context, Permissions.SeatsView)
                || Access.Can(context, Permissions.AccessView)
                || Access.Can(context, Permissions.SeatsSettings);
            return canSee ? Results.Ok(List(context, groups, clients, roles)) : Access.NotAllowed();
        });

        app.MapPost("/api/devices/groups", (DeviceGroupForm form, HttpContext context, DeviceGroups groups, ActivityLog log) =>
            Access.RefuseUnless(context, Permissions.SeatsSettings) ?? Save(context, form, groups, log));

        app.MapPost("/api/devices/groups/{id}/delete", (
            string id,
            HttpContext context,
            DeviceGroups groups,
            Clients clients,
            Roles roles,
            Workflows workflows,
            DevicePolicies policies,
            ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsSettings) is { } refused)
            {
                return refused;
            }

            var held = clients.All().Concat(clients.Gone()).Count(c => groups.Of(c) == id);
            var (gone, problem) = groups.Delete(id, held);
            if (gone is null)
            {
                return Results.BadRequest(new { error = problem });
            }

            // fields and watched programs keep it on purpose, they show it as deleted
            roles.ForgetGroup(id);
            workflows.ForgetGroup(id);
            policies.ForgetGroup(id);

            log.Record(context, "clients", "group.delete", $"Deleted the group {gone.Name}", target: gone.Name);
            return Results.Ok();
        });

        // decides who can run code on a computer, so it wants Confirm it's you
        app.MapPost("/api/clients/group", (GroupMoveForm form, HttpContext context, Confirmations confirm) =>
            Access.RefuseUnless(context, Permissions.SeatsGroups)
                ?? confirm.Refuse(context)
                ?? Move(context, form));
    }

    private static object List(HttpContext context, DeviceGroups groups, Clients clients, Roles roles)
    {
        var who = Who.Of(context.User);
        var all = groups.All();
        var held = clients.All().Where(c => DeviceGroups.Sees(context, c)).CountBy(groups.Of).ToDictionary();
        var levels = Access.Can(context, Permissions.AccessView) ? roles.Levels(all, groups.Chain) : null;

        return new
        {
            levels = DeviceGroups.LevelNames,
            canManage = Access.Can(context, Permissions.SeatsSettings),
            groups = all.Select(g => new
            {
                id = g.Id,
                name = g.Name,
                parent = g.Parent,
                rule = DeviceGroups.Rule(g.Id),
                by = g.By,
                made = g.Made,
                computers = held.GetValueOrDefault(g.Id),
                mine = roles.Best(who, groups.Chain(g.Id)),
                works = DeviceGroups.Working.Where(p => roles.Works(who, p, groups.Chain(g.Id), DeviceGroups.Needs(p))),
                roles = levels?.Select(r => new
                {
                    id = r.Role.Id,
                    name = r.Role.Name,
                    color = r.Role.Color,
                    level = r.Levels[g.Id].Level,
                    own = r.Levels[g.Id].Own,
                }),
            }),
        };
    }

    private static IResult Save(HttpContext context, DeviceGroupForm form, DeviceGroups groups, ActivityLog log)
    {
        var oldName = groups.Find(form.Id)?.Name;
        var (group, problem) = groups.Save(form.Id, form.Name, form.Parent, ActivityLog.Who(context));
        if (group is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        if (oldName is not null)
        {
            log.Record(context, "clients", "group.rename", $"Renamed the group {oldName} to {group.Name}", target: group.Name);
        }
        else
        {
            var where = group.Parent is null ? "A group of its own" : $"Inside {groups.Find(group.Parent)?.Name}";
            log.Record(context, "clients", "group.add", $"Made the group {group.Name}", "ok", where, target: group.Name);
        }
        return Results.Ok(new { id = group.Id });
    }

    private static IResult Move(HttpContext context, GroupMoveForm form)
    {
        var groups = context.RequestServices.GetRequiredService<DeviceGroups>();
        var clients = context.RequestServices.GetRequiredService<Clients>();

        var to = string.IsNullOrEmpty(form.Group) ? null : groups.Find(form.Group);
        if (!string.IsNullOrEmpty(form.Group) && to is null)
        {
            return Results.BadRequest(new { error = "That group no longer exists." });
        }

        var reason = form.Reason?.Trim();
        if (reason?.Length > DeviceGroups.MostReason)
        {
            return Results.BadRequest(new { error = $"The reason can be up to {DeviceGroups.MostReason} characters." });
        }

        List<Client> computers = [.. (form.Clients ?? []).Distinct().Select(clients.Find).OfType<Client>()];
        if (computers.Count == 0)
        {
            return Results.BadRequest(new { error = "Select at least one computer." });
        }
        if (DeviceGroups.Refuse(context, Permissions.SeatsGroups, computers) is { } refused)
        {
            return refused;
        }

        // and they need the same level where it's going
        var roles = context.RequestServices.GetRequiredService<Roles>();
        var who = Who.Of(context.User);
        foreach (var client in computers)
        {
            var next = to?.Id ?? DeviceGroups.Auto(client);
            if (!roles.Works(who, Permissions.SeatsGroups, groups.Chain(next), DeviceGroups.Change))
            {
                var error = $"Your roles cannot put {client.Computer} in {groups.Find(next)?.Name}. "
                    + "Moving a computer takes View, run and change in the group it goes to as well.";
                return Results.Json(new { error }, statusCode: StatusCodes.Status403Forbidden);
            }
        }

        var moved = computers.Count(client => MoveOne(context, client, to?.Id, string.IsNullOrEmpty(reason) ? null : reason));
        return Results.Ok(new { moved });
    }

    // false when nothing changed
    private static bool MoveOne(HttpContext context, Client client, string? to, string? reason)
    {
        var groups = context.RequestServices.GetRequiredService<DeviceGroups>();
        var auto = DeviceGroups.Auto(client);
        var before = groups.Of(client);
        var after = to ?? auto;

        // put where it already goes by itself, with no reason: it just follows the rules again
        var byHand = to is not null && (after != auto || reason is not null);
        var isSame = before == after && byHand == (client.Group is not null) && client.GroupWhy == (byHand ? reason : null);
        if (isSame)
        {
            return false;
        }

        var by = ActivityLog.DisplayName(context);
        context.RequestServices.GetRequiredService<Clients>().SetGroup(client.Id, byHand ? after : null, by, reason);

        var from = groups.Find(before)?.Name ?? before;
        var into = groups.Find(after)?.Name ?? after;
        var isMove = before != after;
        context.RequestServices.GetRequiredService<ActivityLog>().Record(
            context,
            "clients",
            "client.group",
            isMove ? $"Moved {client.Computer} from {from} to {into}" : $"Changed why {client.Computer} is in {into}",
            "ok",
            reason is null ? null : $"Reason: {reason}",
            target: client.Computer);

        if (client.Approved is not null)
        {
            var where = isMove ? $"From {from} to {into}." : $"{into}.";
            context.RequestServices.GetRequiredService<DeviceActivity>().Note(
                client.Id,
                DeviceActivity.Task,
                isMove ? "Group changed" : "Group reason changed",
                reason is null ? where : $"{where} {reason}",
                by);
        }
        return true;
    }
}
