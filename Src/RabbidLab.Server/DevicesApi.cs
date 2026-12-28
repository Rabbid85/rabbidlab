using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Devices actions: scripts, jobs and workflows. Anything that runs code on a computer needs its own permission plus Confirm it's you (Confirm.cs), and is logged with the SHA-256 of what ran. WMI queries are reads.</summary>
public static class DevicesApi
{
    /// <summary>More computers than this in one run and the page has to send how many, typed by the person.</summary>
    public const int Brake = 10;

    /// <summary>How long a computer that's offline has to take a job someone ran by hand.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromHours(24);

    /// <summary>How long it has to take a lock, sign-out, shut down or message: those are for now, not tomorrow.</summary>
    public static readonly TimeSpan Soon = TimeSpan.FromMinutes(15);

    /// <summary>The first client that answers WMI queries.</summary>
    public static readonly Version WmiFrom = new(1, 1, 173);

    /// <summary>At most this many computers in one WMI query.</summary>
    public const int WmiMost = 50;

    private static readonly string[] Doing = [Permissions.SeatsActions, Permissions.SeatsInstalls, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows];

    public static void MapDevicesApi(this WebApplication app)
    {
        MapWmi(app);

        // Whether this session confirmed who it is lately, and what it's asked for when it hasn't.
        app.MapGet("/api/confirm", (HttpContext context, Confirmations confirm) =>
            Results.Ok(new { until = confirm.Until(context), method = confirm.Method(context.User) }));

        app.MapPost("/api/confirm", async (ConfirmForm form, HttpContext context, Confirmations confirm, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (await confirm.Confirm(context, form.Code, form.Password, context.RequestAborted) is { } problem)
            {
                log.Record(context, "access", "confirm.failed", "Identity confirmation failed", "failed", problem);
                return Results.BadRequest(new { error = problem });
            }
            return Results.Ok(new { until = confirm.Until(context) });
        });

        // The script library: the scripts someone's roles run, the text only of those they view, and for whoever sees roles, each role's level for each script (ScriptAccess.cs).
        app.MapGet("/api/devices/scripts", (HttpContext context, DeviceScripts scripts, Jobs jobs, Roles roles) =>
        {
            if (!Seeing(context, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows))
            {
                return Access.NotAllowed();
            }
            var who = Who.Of(context.User);
            var all = Access.Can(context, Permissions.AccessView) ? roles.Snapshot().Roles.Where(r => r.Id != Roles.Admin).ToList() : null;
            var managed = all is null || !Access.Can(context, Permissions.AccessRoles) ? new HashSet<string>() : roles.Managed(who);
            return Results.Ok(scripts.All().Select(s => (Script: s, Level: roles.ScriptBest(who, s))).Where(x => x.Level >= ScriptAccess.Run).Select(x => new
            {
                id = x.Script.Id, name = x.Script.Name, about = x.Script.About, language = x.Script.Language, minutes = x.Script.Minutes, by = x.Script.By, changed = x.Script.Changed, builtIn = x.Script.BuiltIn,
                text = x.Level >= ScriptAccess.View ? x.Script.Text : null, topic = x.Script.Topic, says = x.Script.Says, options = ScriptOptions.Shown(x.Script),
                categories = x.Script.Categories, own = x.Script.Own, level = x.Level,
                roles = all?.Select(r => new { id = r.Id, name = r.Name, level = ScriptAccess.Of(r, x.Script), categories = ScriptAccess.InCategories(r, x.Script.Categories), manage = managed.Contains(r.Id) }),
                jobs = jobs.Using(x.Script.Id).Select(j => j.Name),
            }));
        });

        // The categories, and someone's own highest level for each, for every category and for each script: what the role editor may give (Roles.cs). Every script is named, to pick one to give levels of its own.
        app.MapGet("/api/devices/scripts/access", (HttpContext context, DeviceScripts scripts, Roles roles) =>
        {
            if (!Seeing(context, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows, Permissions.AccessView))
            {
                return Access.NotAllowed();
            }
            var who = Who.Of(context.User);
            var library = scripts.All();
            return Results.Ok(new
            {
                levels = ScriptAccess.LevelNames,
                categories = scripts.Categories().Select(c => new { name = c, scripts = library.Count(s => s.Categories.Contains(c)), mine = roles.CategoryBest(who, c) }),
                mine = roles.CategoryBest(who, null),
                scripts = library.Select(s => new { id = s.Id, name = s.Name, categories = s.Categories, own = s.Own, mine = roles.ScriptBest(who, s) }),
                add = Access.Can(context, Permissions.ScriptsEdit),
            });
        });

        app.MapPost("/api/devices/scripts", (ScriptForm form, HttpContext context, DeviceScripts scripts, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            var who = Who.Of(context.User);
            var old = string.IsNullOrEmpty(form.Id) ? null : scripts.Find(form.Id);
            if (!string.IsNullOrEmpty(form.Id) && old is null)
            {
                return Results.NotFound(new { error = "That script no longer exists." });
            }
            // Changing one takes View, run and edit for it. A new one goes into the categories picked, or the first where their roles edit scripts, and every category it goes into or leaves takes the same there.
            if (old is not null && roles.ScriptBest(who, old) < ScriptAccess.Edit)
            {
                return Results.Json(new { error = $"Your roles cannot edit {old.Name}." }, statusCode: StatusCodes.Status403Forbidden);
            }
            var into = form.Categories ?? old?.Categories ?? scripts.Categories().Where(c => roles.CategoryBest(who, c) >= ScriptAccess.Edit).Take(1).ToList();
            if (into.Count == 0)
            {
                return Results.Json(new { error = "Your roles cannot add scripts to any category." }, statusCode: StatusCodes.Status403Forbidden);
            }
            var moved = old is null ? into : into.Except(old.Categories).Concat(old.Categories.Except(into)).ToList();
            if (moved.FirstOrDefault(c => roles.CategoryBest(who, c) < ScriptAccess.Edit) is { } beyond)
            {
                return Results.Json(new { error = $"Your roles cannot add or move scripts in {beyond}." }, statusCode: StatusCodes.Status403Forbidden);
            }
            if (confirm.Refuse(context) is { } unconfirmed)
            {
                return unconfirmed;
            }
            var (script, problem) = scripts.Save(form.Id, form.Name, form.About, form.Language, form.Text, form.Minutes, ActivityLog.Who(context), into);
            if (script is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "script.save", $"{(old is null ? "Added" : "Changed")} the script {script.Name}", "ok", $"SHA-256 {DeviceActions.Fingerprint([ScriptOptions.Step(script)])}");
            return Results.Ok(new { id = script.Id });
        });

        app.MapPost("/api/devices/scripts/{id}/delete", (string id, HttpContext context, DeviceScripts scripts, Jobs jobs, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if (scripts.Find(id) is not { } script)
            {
                return Results.NotFound(new { error = "That script no longer exists." });
            }
            if (roles.ScriptBest(Who.Of(context.User), script) < ScriptAccess.Delete)
            {
                return Results.Json(new { error = $"Your roles cannot delete {script.Name}." }, statusCode: StatusCodes.Status403Forbidden);
            }
            if (confirm.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (BuiltInScripts.Is(id))
            {
                return Results.BadRequest(new { error = "Built-in scripts cannot be deleted." });
            }
            if (jobs.Using(id) is { Count: > 0 } used)
            {
                return Results.BadRequest(new { error = $"The job {used[0].Name} runs this script. Remove the script from the job first." });
            }
            if (scripts.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That script no longer exists." });
            }
            roles.ForgetScript(id);
            log.Record(context, "clients", "script.delete", $"Deleted the script {gone.Name}");
            return Results.Ok();
        });

        // A new category, at the end of the list. Every role starts with its level for every category there.
        app.MapPost("/api/devices/scripts/categories", (CategoryForm form, HttpContext context, DeviceScripts scripts, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.ScriptsEdit) is { } refused)
            {
                return refused;
            }
            if (scripts.AddCategory(form.Name) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "script.category", $"Added the script category {form.Name!.Trim()}");
            return Results.Ok();
        });

        // Puts a script, built-in or not, in other categories: View, run and edit for it, and in every category it goes into or leaves.
        app.MapPost("/api/devices/scripts/{id}/categories", (string id, CategoriesForm form, HttpContext context, DeviceScripts scripts, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            var who = Who.Of(context.User);
            if (scripts.Find(id) is not { } script)
            {
                return Results.NotFound(new { error = "That script no longer exists." });
            }
            var into = form.Categories ?? [];
            var moved = into.Except(script.Categories).Concat(script.Categories.Except(into)).ToList();
            if (roles.ScriptBest(who, script) < ScriptAccess.Edit || moved.Any(c => roles.CategoryBest(who, c) < ScriptAccess.Edit))
            {
                return Results.Json(new { error = $"Your roles cannot move {script.Name} there." }, statusCode: StatusCodes.Status403Forbidden);
            }
            if (confirm.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (scripts.Place(id, into) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "script.categories", $"Put the script {script.Name} in {Reports.And(scripts.Find(id)?.Categories ?? into)}");
            return Results.Ok();
        });

        // Levels of its own for a script, or back to its categories. Giving it its own changes nobody's level: each role starts with what its categories give it.
        app.MapPost("/api/devices/scripts/{id}/own", (string id, OwnForm form, HttpContext context, DeviceScripts scripts, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
            {
                return refused;
            }
            if (scripts.Find(id) is not { } script)
            {
                return Results.NotFound(new { error = "That script no longer exists." });
            }
            if (form.Own == script.Own)
            {
                return Results.Ok();
            }
            if (form.Own)
            {
                roles.GiveOwn(script);
                scripts.SetOwn(id, true);
                log.Record(context, "access", "script.own", $"Gave the script {script.Name} levels of its own");
                return Results.Ok();
            }
            var (problem, raises) = roles.Back(script, Who.Of(context.User));
            if (problem is not null)
            {
                return Results.Json(new { error = problem }, statusCode: StatusCodes.Status403Forbidden);
            }
            if (raises && confirm.Refuse(context) is { } unconfirmed)
            {
                return unconfirmed;
            }
            scripts.SetOwn(id, false);
            roles.ForgetScript(id);
            log.Record(context, "access", "script.own", $"Put the script {script.Name} back to its categories");
            return Results.Ok();
        });

        // One role's level for a script of its own, from the script's panel. Raising it needs Confirm it's you.
        app.MapPost("/api/devices/scripts/{id}/level", (string id, ScriptLevelForm form, HttpContext context, DeviceScripts scripts, Roles roles, Confirmations confirm, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
            {
                return refused;
            }
            if (scripts.Find(id) is not { } script || roles.Find(form.Role ?? "") is not { } role)
            {
                return Results.NotFound(new { error = "That script or role no longer exists." });
            }
            var was = ScriptAccess.Of(role, script);
            if (form.Level > was && confirm.Refuse(context) is { } unconfirmed)
            {
                return unconfirmed;
            }
            if (roles.SetOwn(role.Id, script, form.Level, Who.Of(context.User)) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "access", "role.change", $"Changed the role {role.Name}", detail: $"{script.Name} from {ScriptAccess.LevelNames[was]} to {ScriptAccess.LevelNames[form.Level]}");
            return Results.Ok();
        });

        // Apps on the Installs page with the computers that have each (from Installed apps). People who can edit workflows see them too: jobs install them.
        app.MapGet("/api/devices/apps", (HttpContext context, DeviceApps apps, Clients clients, Inventories inventories, Jobs jobs) =>
        {
            if (!Seeing(context, Permissions.SeatsInstalls, Permissions.Workflows))
            {
                return Access.NotAllowed();
            }
            List<(Client Client, IReadOnlyDictionary<string, DeviceProgram> Has)> on = !Access.Can(context, Permissions.SeatsView) ? []
                : [.. clients.All().Where(c => c.Approved is not null && DeviceGroups.Can(context, Permissions.SeatsView, c)).Select(c => (c, apps.On(inventories.Get(c.Id))))];
            var all = jobs.All();
            return Results.Ok(apps.All().Select(a => new
            {
                id = a.Id, name = a.Name, publisher = a.Publisher, about = a.About, category = a.Category, winget = a.Winget, shows = a.Shows, builtIn = a.BuiltIn, by = a.By, changed = a.Changed,
                type = a.Type, version = a.Version, path = a.Path, framework = a.Framework, switches = a.Switches, command = a.Command, detect = a.Detect, timeLimit = DeviceApps.TimeLimitOf(a),
                codes = a.Codes, restart = a.Restart, uninstall = a.Uninstall, steps = a.Steps ?? [], files = a.Files ?? [],
                commandLine = a.Type == DeviceApps.Winget ? null : string.IsNullOrEmpty(a.Command) ? PackageScripts.CommandLine(a) : a.Command,
                extensions = a.Extensions.Select(e => new { id = e.Id, name = e.Name }),
                on = on.Where(x => x.Has.ContainsKey(a.Id)).Select(x => new { id = x.Client.Id, computer = x.Client.Computer, version = x.Has[a.Id].Version })
                    .OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase),
                jobs = all.Where(j => j.Steps.Any(s => s.Kind == Jobs.Install && s.Pick == a.Id)).Select(j => j.Name),
            }));
        });

        // What installing one runs, to the letter. Asked for when its panel opens, not with the list.
        app.MapGet("/api/devices/apps/{id}/script", (string id, HttpContext context, DeviceApps apps) =>
            !Seeing(context, Permissions.SeatsInstalls, Permissions.Workflows) ? Access.NotAllowed()
            : apps.Find(id) is not { } a ? Results.NotFound(new { error = "That app no longer exists." })
            : Results.Ok(new { text = DeviceApps.Step(a).Text, minutes = DeviceApps.TimeLimitOf(a) }));

        // An MSI, EXE or script package holds command lines that run as SYSTEM, so making or changing one also needs Edit scripts. Changing one that was such a package does too.
        app.MapPost("/api/devices/apps", (AppForm form, HttpContext context, DeviceApps apps, Confirmations confirm, ActivityLog log) =>
        {
            var code = (form.Type ?? DeviceApps.Winget) != DeviceApps.Winget || apps.Find(form.Id) is { Type: not DeviceApps.Winget };
            if ((Access.RefuseUnless(context, Permissions.SeatsInstalls) ?? (code ? Access.RefuseUnless(context, Permissions.ScriptsEdit) : null) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var (made, problem) = apps.Save(form, ActivityLog.Who(context));
            if (made is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "app.save", $"{(string.IsNullOrEmpty(form.Id) ? "Added" : "Changed")} the package {made.Name} on Software", "ok",
                made.Type == DeviceApps.Winget ? $"winget {made.Winget}" : $"{made.Type.ToUpperInvariant()} {made.Path}");
            return Results.Ok(new { id = made.Id });
        });

        // What an installer on a share says about itself (an MSI's product code, name, version and manufacturer; an EXE's version resource), read by the server as its own account.
        app.MapPost("/api/devices/apps/read", async (ReadForm form, HttpContext context, CancellationToken stop) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsInstalls) ?? Access.RefuseUnless(context, Permissions.ScriptsEdit)) is { } refused)
            {
                return refused;
            }
            var (read, problem) = await PackageScripts.ReadAsync(form.Path ?? "", stop);
            return read is null ? Results.BadRequest(new { error = problem }) : Results.Ok(read);
        });

        app.MapPost("/api/devices/apps/{id}/delete", (string id, HttpContext context, DeviceApps apps, SoftwareGroups groups, Jobs jobs, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.SeatsInstalls) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (BuiltInApps.Is(id))
            {
                return Results.BadRequest(new { error = "Built-in apps cannot be deleted." });
            }
            if (jobs.Installing(id) is { Count: > 0 } used)
            {
                return Results.BadRequest(new { error = $"The job {used[0].Name} installs this package. Remove the package from the job first." });
            }
            if (apps.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That app no longer exists." });
            }
            var left = groups.Forget(id);
            log.Record(context, "clients", "app.delete", $"Deleted the package {gone.Name} from Software", "ok",
                left.Count == 0 ? null : $"Removed from the software groups {string.Join(", ", left.Select(g => g.Name))}");
            return Results.Ok();
        });

        // Software groups: packages that install together, in order (SoftwareGroups.cs).
        app.MapGet("/api/devices/swgroups", (HttpContext context, SoftwareGroups groups) =>
            !Access.Can(context, Permissions.SeatsInstalls) ? Access.NotAllowed()
            : Results.Ok(groups.All().Select(g => new { id = g.Id, name = g.Name, about = g.About, apps = g.Apps, by = g.By, changed = g.Changed })));

        app.MapPost("/api/devices/swgroups", (SoftwareGroupForm form, HttpContext context, SoftwareGroups groups, DeviceApps apps, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsInstalls) is { } refused)
            {
                return refused;
            }
            var was = groups.Find(form.Id)?.Name;
            var (made, problem) = groups.Save(form, ActivityLog.Who(context));
            if (made is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "swgroup.save", was is null ? $"Made the software group {made.Name}" : $"Changed the software group {made.Name}", "ok",
                string.Join(", ", made.Apps.Select(a => apps.Find(a)?.Name)));
            return Results.Ok(new { id = made.Id });
        });

        app.MapPost("/api/devices/swgroups/{id}/delete", (string id, HttpContext context, SoftwareGroups groups, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsInstalls) is { } refused)
            {
                return refused;
            }
            if (groups.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That software group no longer exists." });
            }
            log.Record(context, "clients", "swgroup.delete", $"Deleted the software group {gone.Name}", "ok", "Its packages stay in Software.");
            return Results.Ok();
        });

        // Runs a library script, a script typed in, a restart, Windows updates or app installs on the computers picked.
        app.MapPost("/api/devices/run", (RunForm form, HttpContext context, Clients clients, DeviceScripts scripts, DeviceApps apps, DeviceJobs jobs, Confirmations confirm, ActivityLog log) =>
        {
            var typed = form.Kind == DeviceJobs.Script && string.IsNullOrEmpty(form.Script);
            var needs = form.Kind switch
            {
                DeviceJobs.Script => typed ? Permissions.ScriptsEdit : Permissions.ScriptsRun,
                DeviceJobs.Install => Permissions.SeatsInstalls,
                DeviceJobs.Restart or DeviceJobs.Updates or DeviceJobs.Printer or DeviceJobs.Check
                    or DeviceJobs.Lock or DeviceJobs.SignOut or DeviceJobs.Shutdown or DeviceJobs.Message or DeviceJobs.Client or DeviceJobs.GpUpdate => Permissions.SeatsActions,
                _ => null,
            };
            if (needs is null)
            {
                return Results.BadRequest(new { error = "Select a script or action to run." });
            }
            if ((Access.RefuseUnless(context, needs) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            List<Client> on = [.. (form.Clients ?? []).Distinct().Select(clients.Find).OfType<Client>().Where(c => c.Approved is not null)];
            if (on.Count == 0)
            {
                return Results.BadRequest(new { error = "Select at least one approved computer." });
            }
            if (DeviceGroups.Refuse(context, needs, on) is { } above)
            {
                return above;
            }
            if (on.Count > Brake && form.Count != on.Count)
            {
                return Results.BadRequest(new { error = $"This affects {on.Count} computers. Type {on.Count} to confirm.", count = on.Count });
            }
            var timer = form.Timer ?? DeviceActions.UsualTimer;
            if (timer is < 0 or > DeviceActions.LongestTimer)
            {
                return Results.BadRequest(new { error = "Set the timer to 24 hours or less." });
            }
            var after = timer == 0 ? "immediately" : $"in {DeviceActions.Time(timer)}";
            JobStep step;
            string title;
            List<JobStep> steps = []; // more than one only for installs: a step for each app
            string? installed = null;
            if (form.Kind == DeviceJobs.Install)
            {
                var ids = (form.Apps ?? []).Distinct().ToList();
                List<DeviceApp> picked = [.. ids.Select(apps.Find).OfType<DeviceApp>()];
                if (picked.Count == 0 || picked.Count != ids.Count)
                {
                    return Results.BadRequest(new { error = picked.Count == 0 ? "Select an app to install." : "One of the selected apps no longer exists." });
                }
                if (picked.Count > DeviceApps.MostAtOnce)
                {
                    return Results.BadRequest(new { error = $"You can install up to {DeviceApps.MostAtOnce} apps at a time." });
                }
                steps = [.. picked.Select(DeviceApps.Step)];
                installed = DeviceApps.Names(picked);
                (step, title) = (steps[0], $"Install {installed}");
            }
            else if (form.Kind == DeviceJobs.Printer)
            {
                var (made, named, problem) = PrinterActions.Make(form.Printer);
                if (made is null)
                {
                    return Results.BadRequest(new { error = problem });
                }
                (step, title) = (made, named);
            }
            else if (form.Kind == DeviceJobs.Restart)
            {
                (step, title) = (DeviceActions.Restart(timer), $"Restart {after}");
            }
            else if (form.Kind == DeviceJobs.Client)
            {
                (step, title) = (DeviceActions.UpdateClient(), "Update the client");
            }
            else if (form.Kind == DeviceJobs.GpUpdate)
            {
                (step, title) = (DeviceActions.GpUpdate(), "Run gpupdate");
            }
            else if (form.Kind == DeviceJobs.Lock)
            {
                (step, title) = (DeviceActions.Lock(), "Lock");
            }
            else if (form.Kind == DeviceJobs.SignOut)
            {
                (step, title) = (DeviceActions.SignOut(), "Sign everyone out");
            }
            else if (form.Kind == DeviceJobs.Shutdown)
            {
                (step, title) = (DeviceActions.Shutdown(timer), $"Shut down {after}");
            }
            else if (form.Kind == DeviceJobs.Message)
            {
                if (DeviceActions.MessageProblem(form.Text) is { } problem)
                {
                    return Results.BadRequest(new { error = problem });
                }
                (step, title) = (DeviceActions.Message(form.Text!), "Send a message");
            }
            else if (form.Kind == DeviceJobs.Check)
            {
                (step, title) = (DeviceActions.CheckUpdates(), "Check for updates");
            }
            else if (form.Kind == DeviceJobs.Updates)
            {
                (step, title) = (DeviceActions.InstallUpdates(), "Install Windows updates");
            }
            else if (typed)
            {
                if (DeviceScripts.Problem(form.Language, form.Text) is { } problem)
                {
                    return Results.BadRequest(new { error = problem });
                }
                title = "A script typed in";
                step = new JobStep { Title = title, Language = form.Language!, Text = DeviceScripts.Clean(form.Text!), Minutes = DeviceScripts.Minutes(form.Minutes) };
            }
            else if (scripts.Find(form.Script) is { } script)
            {
                // A library script runs only where one of their roles both runs this script and has Run in the computer's group.
                var (groups, roles, who) = (context.RequestServices.GetRequiredService<DeviceGroups>(), context.RequestServices.GetRequiredService<Roles>(), Who.Of(context.User));
                if (on.FirstOrDefault(c => !roles.RunsScript(who, script, groups.Chain(c))) is { } not)
                {
                    return Results.Json(new { error = roles.ScriptBest(who, script) < ScriptAccess.Run ? $"Your roles cannot run {script.Name}." : $"Your roles cannot run {script.Name} on {not.Computer}." },
                        statusCode: StatusCodes.Status403Forbidden);
                }
                if (ScriptOptions.Problem(script, form.Set) is { } unset)
                {
                    return Results.BadRequest(new { error = unset });
                }
                step = ScriptOptions.Step(script, form.Set);
                title = step.Title;
            }
            else
            {
                return Results.NotFound(new { error = "That script no longer exists." });
            }
            // Lock, sign out, shut down, message and a restart with no warning are for right now: an offline computer doesn't get them later.
            var now = form.Kind is DeviceJobs.Lock or DeviceJobs.SignOut or DeviceJobs.Shutdown or DeviceJobs.Message or DeviceJobs.Client or DeviceJobs.GpUpdate || (form.Kind == DeviceJobs.Restart && timer == 0);
            if (steps.Count == 0)
            {
                steps.Add(step);
            }
            if (form.Kind == DeviceJobs.Client)
            {
                context.RequestServices.GetRequiredService<ClientRollout>().Ask(on);
            }
            var job = jobs.Add(ActivityLog.Who(context), form.Kind!, title, steps, on, now ? Soon : Life, typed ? null : form.Script);
            var computers = Workflows.Computers(on);
            log.Record(context, "clients", "job.run", form.Kind switch
            {
                DeviceJobs.Printer or DeviceJobs.Check => $"{title} on {computers}",
                DeviceJobs.Install => $"Installed {installed} on {computers}",
                DeviceJobs.Script => $"Ran {(typed ? "an ad hoc script" : $"the script {title}")} on {computers}",
                DeviceJobs.Restart => $"Restarted {computers} {(timer == 0 ? after : $"with a timer of {DeviceActions.Time(timer)}")}",
                DeviceJobs.Lock => $"Locked {computers}",
                DeviceJobs.SignOut => $"Signed everyone out of {computers}",
                DeviceJobs.Shutdown => $"Shut down {computers} {(timer == 0 ? after : $"with a timer of {DeviceActions.Time(timer)}")}",
                DeviceJobs.Message => $"Sent a message to {computers}",
                DeviceJobs.Client => $"Updated the client on {computers}",
                DeviceJobs.GpUpdate => $"Ran gpupdate on {computers}",
                _ => $"Installed Windows updates on {computers}",
            }, "ok", $"Job {job.Id}, SHA-256 {DeviceActions.Fingerprint(steps)}{(form.Kind == DeviceJobs.Message ? $", message: {form.Text!.Trim()}" : "")}");
            return Results.Ok(new { id = job.Id });
        });

        // Wake-on-LAN for the selected computers: a broadcast, no code on any computer, so just the permission and a log line.
        app.MapPost("/api/devices/wake", async (WakeForm form, HttpContext context, Clients clients, Waker waker, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsActions) is { } refused)
            {
                return refused;
            }
            List<Client> on = [.. (form.Clients ?? []).Distinct().Select(clients.Find).OfType<Client>().Where(c => c.Approved is not null)];
            if (on.Count == 0)
            {
                return Results.BadRequest(new { error = "Select at least one approved computer." });
            }
            if (DeviceGroups.Refuse(context, Permissions.SeatsActions, on) is { } above)
            {
                return above;
            }
            if (on.Count > Waker.Most)
            {
                return Results.BadRequest(new { error = $"You can wake up to {Waker.Most} computers at a time." });
            }
            var results = await waker.Wake(on, context.RequestAborted);
            log.Record(context, "clients", "devices.wake", $"Sent a wake-up to {Workflows.Computers(on)}", results.Any(r => r.Problem is null) ? "ok" : "failed",
                string.Join("; ", results.Select(r => r.Problem is null ? $"{r.Computer} from {string.Join(" and ", r.Via)}" : $"{r.Computer}: {r.Problem}")));
            return Results.Ok(new { results = results.Select(r => new { client = r.Client, computer = r.Computer, sent = r.Problem is null, via = r.Via, problem = r.Problem }) });
        });

        // The jobs, newest first: one line each, or with ?client= the ones for one computer.
        // A computer in a group where their roles have no level is left out of every job, and a job that ran only on such computers is not listed.
        app.MapGet("/api/devices/jobs", (string? client, HttpContext context, DeviceJobs jobs) =>
        {
            if (!Seeing(context, Doing))
            {
                return Access.NotAllowed();
            }
            var hidden = DeviceGroups.HiddenIds(context);
            return Results.Ok(jobs.Read(all => all.Select(j => (Job: j, On: j.Targets.Where(t => !hidden.Contains(t.Client)).ToList()))
                .Where(x => x.On.Count > 0 && (client is null || x.On.Any(t => t.Client == client))).Select(x => new
                {
                    id = x.Job.Id, at = x.Job.At, by = x.Job.By, kind = x.Job.Kind, title = x.Job.Title, workflow = x.Job.Workflow, expires = x.Job.Expires,
                    computers = x.On.Count,
                    names = x.On.Take(3).Select(t => t.Computer).ToList(),
                    states = x.On.GroupBy(t => t.State).ToDictionary(g => g.Key, g => g.Count()),
                    state = client is null ? null : x.On.First(t => t.Client == client).State,
                }).ToList()));
        });

        // One job: exactly what ran, and how it went on each computer. A computer's output is asked for by itself.
        app.MapGet("/api/devices/jobs/{id}", (string id, HttpContext context, DeviceJobs jobs) =>
        {
            if (!Seeing(context, Doing))
            {
                return Access.NotAllowed();
            }
            var hidden = DeviceGroups.HiddenIds(context);
            return jobs.Read(all => all.FirstOrDefault(j => j.Id == id && j.Targets.Any(t => !hidden.Contains(t.Client))) is not { } j ? null : new
            {
                id = j.Id, at = j.At, by = j.By, kind = j.Kind, title = j.Title, workflow = j.Workflow, expires = j.Expires,
                steps = j.Steps.Select(s => new { title = s.Title, language = s.Language, text = Images.Shown(s.Text), minutes = s.Minutes }).ToList(),
                targets = j.Targets.Where(t => !hidden.Contains(t.Client)).Select(t => new
                {
                    client = t.Client, computer = t.Computer, state = t.State, sent = t.Sent, finished = t.Finished, problem = t.Problem,
                    steps = t.Steps.Select(s => new { exit = s.Exit, seconds = s.Seconds, timedOut = s.TimedOut }).ToList(),
                }).ToList(),
            }) is { } job ? Results.Ok(job) : Results.NotFound(new { error = "That job is no longer in the job history." });
        });

        app.MapGet("/api/devices/jobs/{id}/output/{client}", (string id, string client, HttpContext context, DeviceJobs jobs) =>
            !Seeing(context, Doing) ? Access.NotAllowed() : Results.Ok(new { output = DeviceGroups.HiddenIds(context).Contains(client) ? [] : jobs.Output(id, client) ?? [] }));

        // Takes a job back from the computers that haven't taken it yet.
        app.MapPost("/api/devices/jobs/{id}/cancel", (string id, HttpContext context, DeviceJobs jobs, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (!Seeing(context, Doing))
            {
                return Access.NotAllowed();
            }
            var cancelled = jobs.Cancel(id);
            if (cancelled > 0)
            {
                log.Record(context, "clients", "job.cancel", $"Cancelled a job for {cancelled} computer{(cancelled == 1 ? "" : "s")} that had not started it", "ok", $"Job {id}");
            }
            return Results.Ok(new { cancelled });
        });

        app.MapGet("/api/devices/workflows", (HttpContext context, Workflows workflows, Jobs jobs) =>
        {
            if (!Seeing(context, Permissions.Workflows))
            {
                return Access.NotAllowed();
            }
            // Its jobs with their steps in words, and the computers that can start it: a workflow and its draft have the same fields.
            object JobsOf(List<WorkflowStep> steps) => steps.Select(s => jobs.Find(s.Job) is { } job ? new { id = job.Id, name = (string?) job.Name, steps = job.Steps.Select(jobs.Title).ToList() } : new { id = s.Job ?? "", name = (string?) null, steps = new List<string>() });
            return Results.Ok(workflows.All().Select(w => new
            {
                id = w.Id, name = w.Name, about = w.About, on = w.On, when = w.When, below = w.Below, all = RunsOn.Everywhere(w), groups = jobs.GroupsOf(w).Select(g => g.Id), clients = w.Clients ?? [], @if = w.If, ifText = w.IfText,
                where = jobs.Where(w), jobs = JobsOf(w.Steps), reimages = workflows.Reimages(w.Steps), by = w.By, changed = w.Changed, lastRun = w.LastRun, lastJobRun = w.LastJobRun, unpublished = w.Unpublished,
                // The changes saved but not published, as the same fields, and how many things they change.
                draft = w.Draft is not { } d ? null : new
                {
                    name = d.Name, about = d.About, when = d.When, below = d.Below, all = RunsOn.Everywhere(d), groups = jobs.GroupsOf(d).Select(g => g.Id), clients = d.Clients ?? [], @if = d.If, ifText = d.IfText,
                    where = jobs.Where(d), jobs = JobsOf(d.Steps), reimages = workflows.Reimages(d.Steps), by = d.By, changed = d.Changed, changes = Workflows.Changes(w),
                },
            }));
        });

        // What a workflow's page offers: the jobs whose every step this person may run, each step with how long it may take, the groups, and the computers.
        app.MapGet("/api/devices/workflows/catalog", (HttpContext context, Jobs jobs, JobRunner runner) =>
        {
            if (!Access.Can(context, Permissions.Workflows))
            {
                return Access.NotAllowed();
            }
            return Results.Ok(new
            {
                jobs = jobs.All().Where(j => Jobs.UsesComputers(j) && JobsApi.NeedsOf(context, j.Steps).All(p => Allows(context, p))).Select(j => new
                {
                    id = j.Id, name = j.Name, about = j.About, reimages = Jobs.Reimages(j.Steps), steps = j.Steps.Select(s => new { kind = s.Kind, title = jobs.Title(s), minutes = runner.Minutes(s) }),
                }),
                groups = JobsApi.GroupRows(context),
                computers = JobsApi.ComputerRows(context),
            });
        });

        // A workflow can only run what the person saving it may do by hand, on the computers it is for.
        app.MapPost("/api/devices/workflows", (WorkflowForm form, HttpContext context, Workflows workflows, Jobs jobs, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.Workflows) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (!string.IsNullOrEmpty(form.Id) && workflows.Find(form.Id) is { } old && !Covers(context, old))
            {
                return JobsApi.Forbidden(AboveWorkflow(old));
            }
            var asked = new Workflow { Steps = [.. (form.Jobs ?? []).Select(id => new WorkflowStep { Job = id })] };
            (asked.Groups, asked.Clients) = jobs.On(form.All, form.Groups, form.Clients);
            if (Needs(context, asked.Steps).Any(p => !Allows(context, p)))
            {
                return JobsApi.Forbidden("You do not have permission to run every step of one of these jobs, so you cannot add it to a workflow.");
            }
            if (!Covers(context, asked))
            {
                return JobsApi.Forbidden(form.All ? "Your roles cannot run these jobs on every computer. Add the groups where they can instead." : "Your roles cannot run these jobs on every computer you added.");
            }
            var (w, problem) = workflows.Save(form, ActivityLog.Who(context));
            if (w is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            var drafted = w.Draft is not null || w.Unpublished;
            var what = drafted ? $"Saved a draft of the workflow {w.Draft?.Name ?? w.Name}" : form.Publish == true ? $"Published the workflow {w.Name}" : $"{(string.IsNullOrEmpty(form.Id) ? "Added" : "Changed")} the workflow {w.Name}";
            log.Record(context, "clients", drafted ? "workflow.draft" : "workflow.save", what, "ok", $"{string.Join(", then ", workflows.JobNames((w.Draft?.Steps ?? w.Steps)))}. {(w.On ? "Enabled" : "Disabled")}.");
            return Results.Ok(new { id = w.Id, published = !drafted });
        });

        app.MapPost("/api/devices/workflows/{id}/on", (string id, WorkflowOnForm form, HttpContext context, Workflows workflows, Confirmations confirm, ActivityLog log) =>
        {
            // Turning one off is never held up.
            if ((Access.RefuseUnless(context, Permissions.Workflows) ?? (form.On ? confirm.Refuse(context) : null)) is { } refused)
            {
                return refused;
            }
            if (form.On && workflows.Find(id) is { } off && !Covers(context, off))
            {
                return JobsApi.Forbidden(AboveWorkflow(off));
            }
            if (form.On && workflows.Find(id) is { } none && Jobs.Nowhere(none))
            {
                return Results.BadRequest(new { error = $"{none.Name} has no computers. Add some before you enable it." });
            }
            if (workflows.Enable(id, form.On) is not { } w)
            {
                return Results.NotFound(new { error = "That workflow no longer exists." });
            }
            log.Record(context, "clients", "workflow.on", $"{(form.On ? "Enabled" : "Disabled")} the workflow {w.Name}");
            return Results.Ok();
        });

        app.MapPost("/api/devices/workflows/{id}/run", (string id, JobRunForm? form, HttpContext context, Workflows workflows, Confirmations confirm) =>
        {
            if ((Access.RefuseUnless(context, Permissions.Workflows) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (workflows.Find(id) is not { } w)
            {
                return Results.NotFound(new { error = "That workflow no longer exists." });
            }
            if (w.Unpublished)
            {
                return Results.BadRequest(new { error = "Publish the workflow before running it." });
            }
            // Run by hand, it also stays on the computers this person's roles reach.
            bool Mine(Client c) => DeviceGroups.Can(context, Permissions.Workflows, c);
            var on = workflows.For(w, Mine);
            var erased = workflows.Reimages(w.Steps) ? on.Count(c => Installs.Never(c) is null) : 0;
            if (erased > Brake && form?.Count != erased)
            {
                return Results.BadRequest(new { error = $"This workflow erases {erased} computers. Type {erased} to confirm.", count = erased });
            }
            return workflows.RunNow(w, ActivityLog.Who(context), Mine) is { } run ? Results.Ok(new { id = run, computers = on.Count })
                : Results.BadRequest(new { error = "The workflow did not run. No approved computers that your roles work on match it, or one of its jobs was deleted." });
        });

        // Throwing a draft away changes nothing computers run.
        app.MapPost("/api/devices/workflows/{id}/discard", (string id, HttpContext context, Workflows workflows, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.Workflows) is { } refused)
            {
                return refused;
            }
            if (workflows.Discard(id) is not { } w)
            {
                return Results.NotFound(new { error = "That workflow no longer exists." });
            }
            log.Record(context, "clients", "workflow.discard", $"Discarded the draft of the workflow {w.Name}");
            return Results.Ok();
        });

        app.MapPost("/api/devices/workflows/{id}/delete", (string id, HttpContext context, Workflows workflows, DevicePolicies policies, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.Workflows) is { } refused)
            {
                return refused;
            }
            if (workflows.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That workflow no longer exists." });
            }
            policies.ForgetWorkflow(id);
            log.Record(context, "clients", "workflow.delete", $"Deleted the workflow {gone.Name}");
            return Results.Ok();
        });

        // Client side: a client told jobs are waiting (ClientCommands) takes them here, each once, and reports below.
        app.MapPost("/api/clients/jobs/take", (HttpContext context, Clients clients, DeviceJobs jobs) =>
            ClientsApi.Caller(context, clients) is not { Approved: not null } c ? ClientsApi.Unknown()
            : Results.Ok(new { jobs = jobs.Take(c.Id).Select(j => new { id = j.Id, steps = j.Steps.Select(s => new { language = s.Language, text = s.Text, minutes = s.Minutes, goOn = s.GoOn }) }) }));

        app.MapPost("/api/clients/jobs/done", (JobReport report, HttpContext context, Clients clients, DeviceJobs jobs) =>
            ClientsApi.Caller(context, clients) is not { } c ? ClientsApi.Unknown() : jobs.Finish(c.Id, report) ? Results.Ok() : Results.NotFound());
    }

    private static bool Seeing(HttpContext context, params string[] any) => any.Any(p => Access.Can(context, p));

    private static string AboveWorkflow(Workflow w) =>
        $"The workflow {w.Name} runs on computers where your roles cannot run every step of its jobs. Someone whose roles can may change it or turn it on.";

    /// <summary>What the steps of a workflow's jobs take when they are done by hand (JobsApi.NeedsOf).</summary>
    private static List<string> Needs(HttpContext context, IEnumerable<WorkflowStep> steps)
    {
        var jobs = context.RequestServices.GetRequiredService<Jobs>();
        return JobsApi.NeedsOf(context, steps.SelectMany(s => jobs.Find(s.Job)?.Steps ?? []));
    }

    /// <summary>Whether someone may do this by hand anywhere: a permission, or a library script at Run or more. A script that no longer exists is left to saving, which refuses it.</summary>
    public static bool Allows(HttpContext context, string need) => ScriptAccess.NeedOf(need) is not { } id ? Access.Can(context, need)
        : context.RequestServices.GetRequiredService<DeviceScripts>().Find(id) is not { } s || context.RequestServices.GetRequiredService<Roles>().ScriptBest(Who.Of(context.User), s) >= ScriptAccess.Run;

    /// <summary>The groups where one of someone's roles allows each of these at the level it needs, and whether that is everywhere, as it is for an administrator.
    /// A script need works in a group where one of their roles both runs that script and has Run there. A script that no longer exists is left to saving, which refuses it.</summary>
    public static (List<string> On, bool Everywhere) Works(HttpContext context, IEnumerable<string> needs)
    {
        var (groups, roles, who) = (context.RequestServices.GetRequiredService<DeviceGroups>(), context.RequestServices.GetRequiredService<Roles>(), Who.Of(context.User));
        var library = context.RequestServices.GetRequiredService<DeviceScripts>();
        List<string> all = [.. needs.Distinct()];
        var scripts = all.Select(ScriptAccess.NeedOf).OfType<string>().ToDictionary(id => id, library.Find);
        bool In(string need, string group) => ScriptAccess.NeedOf(need) is not { } id ? roles.Works(who, need, groups.Chain(group), DeviceGroups.Needs(need))
            : scripts[id] is not { } s || roles.RunsScript(who, s, groups.Chain(group));
        return ([.. groups.All().Where(g => all.All(p => In(p, g.Id))).Select(g => g.Id)], roles.IsAdmin(who));
    }

    /// <summary>Whether someone's roles let them manage workflows and do every step of this one's jobs by hand in each of these groups: what it takes to make it run there (DevicePolicies.cs).</summary>
    public static bool Reaches(HttpContext context, Workflow w, IEnumerable<string> groups) =>
        Works(context, Needs(context, w.Steps).Append(Permissions.Workflows).Where(p => p != Permissions.NetworkScan)) is var (on, everywhere) && (everywhere || groups.All(on.Contains));

    // Whether their reach takes in every group a workflow runs on.
    private static bool Covers(HttpContext context, Workflow w) => Reaches(context, w, context.RequestServices.GetRequiredService<Jobs>().Reaches(w));

    /// <summary>Whether the caller may see what was run on computers: the jobs, and the tasks in a computer's activity.</summary>
    public static bool SeesJobs(HttpContext context) => Seeing(context, Doing);

    // WMI queries: a read on each selected computer as SYSTEM, over the client's open request. Rows go to the page; only the activity log line is kept.
    private static void MapWmi(WebApplication app)
    {
        app.MapPost("/api/devices/wmi", async (WmiForm form, HttpContext context, Clients clients, ClientCommands commands, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsWmi) is { } refused)
            {
                return refused;
            }
            if ((WmiAsk.BadSpace(form.Space) ?? WmiAsk.BadQuery(form.Query)) is { } bad)
            {
                return Results.BadRequest(new { error = bad });
            }
            var ids = (form.Clients ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
            if (ids.Count == 0)
            {
                return Results.BadRequest(new { error = "Select the computers to query." });
            }
            if (ids.Count > WmiMost)
            {
                return Results.BadRequest(new { error = $"You can query up to {WmiMost} computers at a time." });
            }
            var space = WmiAsk.Space(form.Space);
            var query = form.Query!.Trim();
            var found = ids.Select(id => (Id: id, Client: clients.Find(id) is { } c && DeviceGroups.Sees(context, c) ? c : null)).ToList();
            log.Record(context, "clients", "devices.wmi", $"Ran a WMI query on {Few(found.Where(f => f.Client is not null).Select(f => f.Client!.Computer).ToList())}", "ok", $"{space}: {query}");
            // A computer their roles' level doesn't reach answers with why, like one that's offline.
            var answers = await Task.WhenAll(found.Select(f => f.Client is { } c && !DeviceGroups.Can(context, Permissions.SeatsWmi, c) ? Task.FromResult<(AccountAnswer? Answer, string? Error)>((null, DeviceGroups.Why(context, [c])))
                : AskWmi(f.Client, new AccountOrder { Action = AccountOrder.Wmi, Space = space, Query = query }, commands, context.RequestAborted)));
            return Results.Ok(new
            {
                results = found.Zip(answers, (f, a) => new
                {
                    client = f.Id, computer = f.Client?.Computer ?? "", ok = a.Error is null, error = a.Error,
                    columns = a.Answer?.Columns ?? [], kinds = a.Answer?.Kinds ?? [], rows = a.Answer?.Rows ?? [], more = a.Answer?.More ?? false,
                }),
            });
        });

        // The namespaces and classes in a namespace on one computer, for the class list to pick from.
        app.MapPost("/api/devices/wmi/classes", async (WmiForm form, HttpContext context, Clients clients, ClientCommands commands) =>
        {
            if (Access.RefuseUnless(context, Permissions.SeatsWmi) is { } refused)
            {
                return refused;
            }
            if (WmiAsk.BadSpace(form.Space) is { } bad)
            {
                return Results.BadRequest(new { error = bad });
            }
            var space = WmiAsk.Space(form.Space);
            var one = clients.Find(form.Clients?.FirstOrDefault() ?? "");
            if (one is not null && DeviceGroups.Refuse(context, Permissions.SeatsWmi, [one]) is { } above)
            {
                return above;
            }
            var (answer, error) = await AskWmi(one, new AccountOrder { Action = AccountOrder.WmiClasses, Space = space }, commands, context.RequestAborted);
            return error is not null ? Results.BadRequest(new { error }) : Results.Ok(new { space, spaces = answer!.Spaces ?? [], classes = answer.Classes ?? [] });
        });
    }

    // One computer's answer, or why there's none.
    private static async Task<(AccountAnswer? Answer, string? Error)> AskWmi(Client? c, AccountOrder order, ClientCommands commands, CancellationToken stop)
    {
        if (c is null)
        {
            return (null, "That computer is no longer in Devices.");
        }
        if (c.Approved is null)
        {
            return (null, "The computer is pending approval.");
        }
        if (!Version.TryParse(c.Version, out var v) || v < WmiFrom)
        {
            return (null, $"The client version is {c.Version ?? "too old"}. WMI queries require client {WmiFrom} or later. The client updates automatically.");
        }
        if (!commands.Listening(c.Id))
        {
            return (null, "The client isn't connected.");
        }
        var answer = await commands.Send(c.Id, order, stop);
        if (answer is null)
        {
            return (null, $"The client did not respond within {ClientCommands.Answer.TotalSeconds:0} seconds.");
        }
        return answer.Ok ? (answer, null) : (null, answer.Error ?? "The query failed.");
    }

    // FRONT-DESK, FRONT-DESK and OFFICE-PC, or 5 computers.
    private static string Few(List<string> names) => names.Count switch
    {
        0 => "no computers",
        1 => names[0],
        2 => $"{names[0]} and {names[1]}",
        _ => $"{names.Count} computers",
    };
}

/// <summary>A WMI query: computers, namespace (root\cimv2 if empty) and WQL. The class list takes one computer.</summary>
public sealed record WmiForm(List<string>? Clients, string? Space, string? Query);

public sealed record ScriptForm(string? Id, string? Name, string? About, string? Language, string? Text, int? Minutes, List<string>? Categories = null);

public sealed record CategoryForm(string? Name);

public sealed record CategoriesForm(List<string>? Categories);

public sealed record OwnForm(bool Own);

public sealed record ReadForm(string? Path);

public sealed record ScriptLevelForm(string? Role, int Level);

/// <summary>What to run and where: a library script by id, a typed one (Language, Text), or an action. Count is the answer to the "this affects N computers" check.</summary>
public sealed record RunForm(string? Kind, List<string>? Clients, string? Script = null, string? Language = null, string? Text = null, int? Minutes = null, int? Count = null,
    PrinterForm? Printer = null, List<string>? Apps = null, int? Timer = null, Dictionary<string, List<string>>? Set = null);

public sealed record WorkflowOnForm(bool On);
