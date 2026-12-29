namespace RabbidLab.Server;

/// <summary>who may run what, and on which groups. A need is a permission or a library script (ScriptAccess.Need)</summary>
public static class DeviceAccess
{
    private static readonly string[] SeesJobsWith =
    [
        Permissions.SeatsActions,
        Permissions.SeatsInstalls,
        Permissions.ScriptsRun,
        Permissions.ScriptsEdit,
        Permissions.Workflows,
    ];

    public static bool HasAny(HttpContext context, params string[] permissions) =>
        permissions.Any(permission => Access.Can(context, permission));

    public static bool SeesJobs(HttpContext context) => HasAny(context, SeesJobsWith);

    /// <summary>by hand, on at least one computer. A script that's gone passes, saving refuses it later</summary>
    public static bool Allows(HttpContext context, string need)
    {
        if (ScriptAccess.NeedOf(need) is not { } scriptId)
        {
            return Access.Can(context, need);
        }

        var services = context.RequestServices;
        var script = services.GetRequiredService<DeviceScripts>().Find(scriptId);
        return script is null
            || services.GetRequiredService<Roles>().ScriptBest(Who.Of(context.User), script) >= ScriptAccess.Run;
    }

    /// <summary>the groups where they may do all of it, admins have no limit</summary>
    public static (List<string> Groups, bool Everywhere) Works(HttpContext context, IEnumerable<string> needs)
    {
        var services = context.RequestServices;
        var groups = services.GetRequiredService<DeviceGroups>();
        var roles = services.GetRequiredService<Roles>();
        var library = services.GetRequiredService<DeviceScripts>();
        var who = Who.Of(context.User);

        List<string> wanted = [.. needs.Distinct()];
        var scripts = wanted.Select(ScriptAccess.NeedOf).OfType<string>().ToDictionary(id => id, library.Find);

        bool IsAllowedIn(string group, string need)
        {
            if (ScriptAccess.NeedOf(need) is not { } scriptId)
            {
                return roles.Works(who, need, groups.Chain(group), DeviceGroups.Needs(need));
            }

            return scripts[scriptId] is not { } script || roles.RunsScript(who, script, groups.Chain(group));
        }

        var allowed = groups.All()
            .Select(group => group.Id)
            .Where(group => wanted.All(need => IsAllowedIn(group, need)))
            .ToList();
        return (allowed, roles.IsAdmin(who));
    }
}
