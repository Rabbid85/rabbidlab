namespace RabbidLab.Server;

/// <summary>reading, making, changing and deleting roles. Roles.cs decides who may do what to which role</summary>
public static class RolesApi
{
    public static void MapRolesApi(this WebApplication app)
    {
        app.MapGet("/api/roles", (HttpContext context, RolesView view) =>
            Access.Can(context, Permissions.AccessView) ? Results.Ok(view.Page(Who.Of(context.User))) : Access.NotAllowed());

        // everyone signed in may read their own
        app.MapGet("/api/me/roles", (HttpContext context, RolesView view) => Results.Ok(view.Mine(Who.Of(context.User))));

        app.MapPost("/api/roles", Create);
        app.MapPost("/api/roles/{id}", Change);
        app.MapPost("/api/roles/{id}/delete", Delete);

        // the switch is gone, an old page still has it
        app.MapPost("/api/roles/{id}/mfa", (string id, HttpContext context) =>
            Access.RefuseUnless(context, Permissions.AccessRoles) ?? Problem("MFA is required for everyone. Roles no longer have their own MFA setting."));
    }

    internal static IResult Problem(string? error) => Results.BadRequest(new { error });

    internal static string NameOf(Roles roles, string id) => roles.Find(id)?.Name ?? "a role";

    private static LevelTargets Targets(HttpContext context)
    {
        var services = context.RequestServices;
        var scripts = services.GetRequiredService<DeviceScripts>();
        return new(services.GetRequiredService<DeviceGroups>().All(), services.GetRequiredService<DevicePolicies>().All(),
            scripts.Categories(), scripts.All());
    }

    private static IResult Create(RoleForm form, HttpContext context, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
        {
            return refused;
        }

        var hasPermissions = form.Permissions is { Count: > 0 };
        if ((hasPermissions || GivesLevels(form)) && confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        var by = Who.Of(context.User);
        var (role, problem) = roles.Create(form, by);
        if (role is null)
        {
            return Problem(problem);
        }

        // no permissions keeps what a copy brought along
        var rest = form with
        {
            Name = role.Name,
            About = role.About,
            Color = role.Color,
            Permissions = hasPermissions ? form.Permissions : null,
            Scope = null,
            Tier = null,
        };
        var hasRest = hasPermissions || form.SetsGroups || form.SetsPolicies || form.SetsScripts;
        if (hasRest && roles.Change(role.Id, rest, Targets(context), by) is { } notAllowed)
        {
            roles.Delete(role.Id, by);
            return Problem(notAllowed);
        }

        log.Record(context, "access", "role.add", $"Created the role {role.Name} in tier {role.Tier}", target: role.Name);
        return Results.Ok(new { id = role.Id });
    }

    private static bool GivesLevels(RoleForm form)
    {
        int?[] forNew = [form.NewGroups, form.NewPolicies, form.ScriptDefault];
        Dictionary<string, int>?[] each = [form.Levels, form.Policies, form.ScriptCategories, form.ScriptOwn];
        return forNew.Any(level => level > 0) || each.Any(levels => levels?.Values.Any(level => level > 0) == true);
    }

    private static IResult Change(string id, RoleForm form, HttpContext context, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
        {
            return refused;
        }

        // giving more wants Confirm it's you, a rename or taking away doesn't
        var before = roles.Find(id);
        var targets = Targets(context);
        if (before is not null && Raises(roles, before, form, targets) && confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }
        if (roles.Change(id, form, targets, Who.Of(context.User)) is { } problem)
        {
            return Problem(problem);
        }

        var after = roles.Find(id) ?? before!;
        log.Record(
            context,
            "access",
            "role.change",
            $"Changed the role {after.Name}",
            detail: RoleChanges.Words(before!, after, targets),
            target: after.Name);
        return Results.Ok();
    }

    private static bool Raises(Roles roles, Role before, RoleForm form, LevelTargets targets) =>
        (form.Permissions ?? []).Except(before.Permissions).Any()
        || form.Tier < before.Tier
        || roles.Raises(before.Id, form, targets);

    private static IResult Delete(string id, HttpContext context, Roles roles, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
        {
            return refused;
        }

        var name = roles.Find(id)?.Name;
        if (roles.Delete(id, Who.Of(context.User)) is { } problem)
        {
            return Problem(problem);
        }

        log.Record(context, "access", "role.delete", $"Deleted the role {name}", target: name);
        return Results.Ok();
    }
}
