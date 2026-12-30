namespace RabbidLab.Server;

/// <summary>the Software page: packages and software groups</summary>
public static class SoftwareApi
{
    public static void MapSoftwareApi(this WebApplication app)
    {
        MapPackages(app);
        MapGroups(app);
    }

    private static void MapPackages(WebApplication app)
    {
        app.MapGet("/api/devices/apps", (HttpContext context, DeviceApps apps, Clients clients, Inventories inventories, Jobs jobs) =>
        {
            if (!SeesPackages(context))
            {
                return Access.NotAllowed();
            }

            var computers = ComputersWithPackages(context, apps, clients, inventories);
            var allJobs = jobs.All();
            return Results.Ok(apps.All().Select(package => Describe(package, computers, allJobs)));
        });

        // the script is long, so only when somebody opens the package
        app.MapGet("/api/devices/apps/{id}/script", (string id, HttpContext context, DeviceApps apps) =>
        {
            if (!SeesPackages(context))
            {
                return Access.NotAllowed();
            }
            if (apps.Find(id) is not { } package)
            {
                return Results.NotFound(new { error = "That package no longer exists." });
            }
            return Results.Ok(new { text = DeviceApps.Step(package).Text, minutes = DeviceApps.TimeLimitOf(package) });
        });

        app.MapPost("/api/devices/apps", (AppForm form, HttpContext context, DeviceApps apps, Confirmations confirm, ActivityLog log) =>
        {
            // anything but winget holds commands that run as SYSTEM, so it takes Edit scripts too
            var hasCommands = (form.Type ?? DeviceApps.Winget) != DeviceApps.Winget
                || apps.Find(form.Id) is { Type: not DeviceApps.Winget };
            var refused = Access.RefuseUnless(context, Permissions.SeatsInstalls)
                ?? (hasCommands ? Access.RefuseUnless(context, Permissions.ScriptsEdit) : null)
                ?? confirm.Refuse(context);
            if (refused is not null)
            {
                return refused;
            }

            var (package, problem) = apps.Save(form, ActivityLog.Who(context));
            if (package is null)
            {
                return Results.BadRequest(new { error = problem });
            }

            var did = string.IsNullOrEmpty(form.Id) ? "Added" : "Changed";
            var source = package.Type == DeviceApps.Winget
                ? $"winget {package.Winget}"
                : $"{package.Type.ToUpperInvariant()} {package.Path}";
            log.Record(context, "clients", "app.save", $"{did} the package {package.Name} on Software", "ok", source, target: package.Name);
            return Results.Ok(new { id = package.Id });
        });

        app.MapPost("/api/devices/apps/read", async (ReadForm form, HttpContext context, CancellationToken stop) =>
        {
            var refused = Access.RefuseUnless(context, Permissions.SeatsInstalls) ?? Access.RefuseUnless(context, Permissions.ScriptsEdit);
            if (refused is not null)
            {
                return refused;
            }

            var (read, problem) = await InstallerFile.ReadAsync(form.Path ?? "", stop);
            return read is null ? Results.BadRequest(new { error = problem }) : Results.Ok(read);
        });

        app.MapPost("/api/devices/apps/{id}/delete", (
            string id, HttpContext context, DeviceApps apps, SoftwareGroups groups, Jobs jobs, Confirmations confirm, ActivityLog log) =>
        {
            var refused = Access.RefuseUnless(context, Permissions.SeatsInstalls) ?? confirm.Refuse(context);
            if (refused is not null)
            {
                return refused;
            }
            if (BuiltInApps.Is(id))
            {
                return Results.BadRequest(new { error = "Built-in packages cannot be deleted." });
            }
            if (jobs.Installing(id) is { Count: > 0 } used)
            {
                return Results.BadRequest(new { error = $"The job {used[0].Name} installs this package. Remove the package from the job first." });
            }
            if (apps.Delete(id) is not { } package)
            {
                return Results.NotFound(new { error = "That package no longer exists." });
            }

            var had = groups.Forget(id);
            var detail = had.Count == 0 ? null : $"Removed from the software groups {string.Join(", ", had.Select(g => g.Name))}";
            log.Record(
                context,
                "clients",
                "app.delete",
                $"Deleted the package {package.Name} from Software",
                "ok",
                detail,
                target: package.Name);
            return Results.Ok();
        });
    }

    private static void MapGroups(WebApplication app)
    {
        app.MapGet("/api/devices/swgroups", (HttpContext context, SoftwareGroups groups) =>
        {
            if (!Access.Can(context, Permissions.SeatsInstalls))
            {
                return Access.NotAllowed();
            }

            return Results.Ok(groups.All().Select(g => new
            {
                id = g.Id,
                name = g.Name,
                about = g.About,
                apps = g.Apps,
                by = g.By,
                changed = g.Changed,
            }));
        });

        app.MapPost("/api/devices/swgroups", (
            SoftwareGroupForm form,
            HttpContext context,
            SoftwareGroups groups,
            DeviceApps apps,
            ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsInstalls) is { } refused)
            {
                return refused;
            }

            var isNew = groups.Find(form.Id) is null;
            var (group, problem) = groups.Save(form, ActivityLog.Who(context));
            if (group is null)
            {
                return Results.BadRequest(new { error = problem });
            }

            var packages = string.Join(", ", group.Apps.Select(id => apps.Find(id)?.Name));
            var did = isNew ? "Made" : "Changed";
            log.Record(context, "clients", "swgroup.save", $"{did} the software group {group.Name}", "ok", packages, target: group.Name);
            return Results.Ok(new { id = group.Id });
        });

        app.MapPost("/api/devices/swgroups/{id}/delete", (string id, HttpContext context, SoftwareGroups groups, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsInstalls) is { } refused)
            {
                return refused;
            }
            if (groups.Delete(id) is not { } group)
            {
                return Results.NotFound(new { error = "That software group no longer exists." });
            }

            var what = $"Deleted the software group {group.Name}";
            log.Record(context, "clients", "swgroup.delete", what, "ok", "Its packages stay in Software.", target: group.Name);
            return Results.Ok();
        });
    }

    // whoever builds jobs picks packages for them
    private static bool SeesPackages(HttpContext context) =>
        Access.Can(context, Permissions.SeatsInstalls) || Access.Can(context, Permissions.Workflows);

    private sealed record ComputerPackages(Client Computer, IReadOnlyDictionary<string, DeviceProgram> Programs);

    private static List<ComputerPackages> ComputersWithPackages(
        HttpContext context,
        DeviceApps apps,
        Clients clients,
        Inventories inventories)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return [];
        }

        return
        [
            .. clients.All()
                .Where(c => c.Approved is not null && DeviceGroups.Can(context, Permissions.SeatsView, c))
                .OrderBy(c => c.Computer, StringComparer.OrdinalIgnoreCase)
                .Select(c => new ComputerPackages(c, apps.On(inventories.Get(c.Id)))),
        ];
    }

    private static object Describe(DeviceApp package, List<ComputerPackages> computers, IReadOnlyList<Job> jobs) => new
    {
        id = package.Id,
        name = package.Name,
        publisher = package.Publisher,
        about = package.About,
        category = package.Category,
        winget = package.Winget,
        shows = package.Shows,
        builtIn = package.BuiltIn,
        by = package.By,
        changed = package.Changed,
        type = package.Type,
        version = package.Version,
        path = package.Path,
        framework = package.Framework,
        switches = package.Switches,
        command = package.Command,
        detect = package.Detect,
        timeLimit = DeviceApps.TimeLimitOf(package),
        codes = package.Codes,
        restart = package.Restart,
        uninstall = package.Uninstall,
        steps = package.Steps ?? [],
        files = package.Files ?? [],
        commandLine = package.Type == DeviceApps.Winget ? null : PackageScripts.CommandLine(package),
        extensions = package.Extensions.Select(e => new { id = e.Id, name = e.Name }),
        on = computers
            .Where(c => c.Programs.ContainsKey(package.Id))
            .Select(c => new { id = c.Computer.Id, computer = c.Computer.Computer, version = c.Programs[package.Id].Version }),
        jobs = jobs.Where(j => j.Steps.Any(s => s.Kind == Jobs.Install && s.Pick == package.Id)).Select(j => j.Name),
    };
}

public sealed record ReadForm(string? Path);
