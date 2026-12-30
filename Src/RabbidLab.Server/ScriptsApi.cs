namespace RabbidLab.Server;

/// <summary>no Id makes a new one</summary>
public sealed record ScriptForm(
    string? Id,
    string? Name,
    string? About,
    string? Language,
    string? Text,
    int? Minutes,
    List<string>? Categories = null);

public sealed record CategoryForm(string? Name);

public sealed record CategoriesForm(List<string>? Categories);

public sealed record OwnForm(bool Own);

public sealed record ScriptLevelForm(string? Role, int Level);

/// <summary>the script library, its categories, and which role gets to do what with a script</summary>
public static class ScriptsApi
{
    private const string Gone = "That script no longer exists.";

    public static void MapScriptsApi(this WebApplication app)
    {
        app.MapGet("/api/devices/scripts", List);
        app.MapGet("/api/devices/scripts/access", ListLevels);
        app.MapPost("/api/devices/scripts", Save);
        app.MapPost("/api/devices/scripts/{id}/delete", Delete);
        app.MapPost("/api/devices/scripts/categories", AddCategory);
        app.MapPost("/api/devices/scripts/{id}/categories", Move);
        app.MapPost("/api/devices/scripts/{id}/own", SetOwnLevels);
        app.MapPost("/api/devices/scripts/{id}/level", SetLevel);
    }

    // only what their roles run, and the text only when they may view it
    private static IResult List(HttpContext context, DeviceScripts scripts, Jobs jobs, Roles roles)
    {
        if (!DeviceAccess.HasAny(context, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows))
        {
            return Access.NotAllowed();
        }

        var who = Who.Of(context.User);
        var seesRoles = Access.Can(context, Permissions.AccessView);
        var shownRoles = seesRoles ? roles.Snapshot().Roles.Where(role => role.Id != Roles.Admin).ToList() : null;
        var managed = seesRoles && Access.Can(context, Permissions.AccessRoles) ? roles.Managed(who) : new HashSet<string>();

        object Row(DeviceScript script, int level) => new
        {
            id = script.Id,
            name = script.Name,
            about = script.About,
            language = script.Language,
            minutes = script.Minutes,
            by = script.By,
            changed = script.Changed,
            builtIn = script.BuiltIn,
            text = level >= ScriptAccess.View ? script.Text : null,
            topic = script.Topic,
            says = script.Says,
            options = ScriptOptions.Shown(script),
            categories = script.Categories,
            own = script.Own,
            level,
            roles = shownRoles?.Select(role => new
            {
                id = role.Id,
                name = role.Name,
                level = ScriptAccess.Of(role, script),
                categories = ScriptAccess.InCategories(role, script.Categories),
                manage = managed.Contains(role.Id),
            }),
            jobs = jobs.Using(script.Id).Select(job => job.Name),
        };

        return Results.Ok(scripts.All()
            .Select(script => (Script: script, Level: roles.ScriptBest(who, script)))
            .Where(row => row.Level >= ScriptAccess.Run)
            .Select(row => Row(row.Script, row.Level)));
    }

    // for the role editor, nobody can give more than they have
    private static IResult ListLevels(HttpContext context, DeviceScripts scripts, Roles roles)
    {
        if (!DeviceAccess.HasAny(context, Permissions.ScriptsRun, Permissions.ScriptsEdit, Permissions.Workflows, Permissions.AccessView))
        {
            return Access.NotAllowed();
        }

        var who = Who.Of(context.User);
        var library = scripts.All();
        return Results.Ok(new
        {
            levels = ScriptAccess.LevelNames,
            categories = scripts.Categories().Select(category => new
            {
                name = category,
                scripts = library.Count(script => script.Categories.Contains(category)),
                mine = roles.CategoryBest(who, category),
            }),
            mine = roles.CategoryBest(who, null),
            scripts = library.Select(script => new
            {
                id = script.Id,
                name = script.Name,
                categories = script.Categories,
                own = script.Own,
                mine = roles.ScriptBest(who, script),
            }),
            add = Access.Can(context, Permissions.ScriptsEdit),
        });
    }

    private static IResult Save(
        ScriptForm form, HttpContext context, DeviceScripts scripts, Roles roles, Confirmations confirm, ActivityLog log)
    {
        var who = Who.Of(context.User);
        var old = string.IsNullOrEmpty(form.Id) ? null : scripts.Find(form.Id);
        if (old is null && !string.IsNullOrEmpty(form.Id))
        {
            return Results.NotFound(new { error = Gone });
        }

        if (old is not null && roles.ScriptBest(who, old) < ScriptAccess.Edit)
        {
            return Access.Forbidden($"Your roles cannot edit {old.Name}.");
        }

        // a new one with no category goes in the first one they may edit
        bool CanEditIn(string category) => roles.CategoryBest(who, category) >= ScriptAccess.Edit;
        var categories = form.Categories ?? old?.Categories ?? scripts.Categories().Where(CanEditIn).Take(1).ToList();
        if (categories.Count == 0)
        {
            return Access.Forbidden("Your roles cannot add scripts to any category.");
        }

        var changed = Difference(old?.Categories ?? [], categories);
        if (changed.Find(category => !CanEditIn(category)) is { } notAllowed)
        {
            return Access.Forbidden($"Your roles cannot add or move scripts in {notAllowed}.");
        }

        if (confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        var (script, problem) = scripts.Save(form with { Categories = categories }, ActivityLog.Who(context));
        if (script is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var fingerprint = DeviceActions.Fingerprint([ScriptOptions.Step(script)]);
        log.Record(
            context,
            "clients",
            "script.save",
            $"{(old is null ? "Added" : "Changed")} the script {script.Name}",
            "ok",
            $"SHA-256 {fingerprint}",
            target: script.Name);
        return Results.Ok(new { id = script.Id });
    }

    private static IResult Delete(
        string id, HttpContext context, DeviceScripts scripts, Jobs jobs, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (scripts.Find(id) is not { } script)
        {
            return Results.NotFound(new { error = Gone });
        }

        if (roles.ScriptBest(Who.Of(context.User), script) < ScriptAccess.Delete)
        {
            return Access.Forbidden($"Your roles cannot delete {script.Name}.");
        }

        if (confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        if (BuiltInScripts.Is(id))
        {
            return Results.BadRequest(new { error = "Built-in scripts cannot be deleted." });
        }

        if (jobs.Using(id) is { Count: > 0 } used)
        {
            return Results.BadRequest(new { error = $"The job {used[0].Name} runs this script. Remove the script from the job first." });
        }

        // somebody else was faster
        if (scripts.Delete(id) is null)
        {
            return Results.NotFound(new { error = Gone });
        }

        roles.ForgetScript(id);
        log.Record(context, "clients", "script.delete", $"Deleted the script {script.Name}", target: script.Name);
        return Results.Ok();
    }

    private static IResult AddCategory(CategoryForm form, HttpContext context, DeviceScripts scripts, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.ScriptsEdit) is { } refused)
        {
            return refused;
        }

        if (scripts.AddCategory(form.Name) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        log.Record(context, "clients", "script.category", $"Added the script category {form.Name!.Trim()}", target: form.Name.Trim());
        return Results.Ok();
    }

    // takes edit in every category it leaves or lands in
    private static IResult Move(
        string id, CategoriesForm form, HttpContext context, DeviceScripts scripts, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (scripts.Find(id) is not { } script)
        {
            return Results.NotFound(new { error = Gone });
        }

        var who = Who.Of(context.User);
        var categories = form.Categories ?? [];
        var canMove = roles.ScriptBest(who, script) >= ScriptAccess.Edit
            && Difference(script.Categories, categories).TrueForAll(category => roles.CategoryBest(who, category) >= ScriptAccess.Edit);
        if (!canMove)
        {
            return Access.Forbidden($"Your roles cannot move {script.Name} there.");
        }

        if (confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        if (scripts.Place(id, categories) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var placed = scripts.Find(id)?.Categories ?? categories;
        log.Record(
            context,
            "clients",
            "script.categories",
            $"Put the script {script.Name} in {PlainText.Listed(placed)}",
            target: script.Name);
        return Results.Ok();
    }

    // nobody's level changes when it gets its own, going back can change them
    private static IResult SetOwnLevels(
        string id, OwnForm form, HttpContext context, DeviceScripts scripts, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
        {
            return refused;
        }

        if (scripts.Find(id) is not { } script)
        {
            return Results.NotFound(new { error = Gone });
        }

        if (form.Own == script.Own)
        {
            return Results.Ok();
        }

        if (form.Own)
        {
            roles.GiveOwn(script);
            scripts.SetOwn(id, true);
            log.Record(context, "access", "script.own", $"Gave the script {script.Name} levels of its own", target: script.Name);
            return Results.Ok();
        }

        var (problem, raises) = roles.Back(script, Who.Of(context.User));
        if (problem is not null)
        {
            return Access.Forbidden(problem);
        }

        if (raises && confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        scripts.SetOwn(id, false);
        roles.ForgetScript(id);
        log.Record(context, "access", "script.own", $"Put the script {script.Name} back to its categories", target: script.Name);
        return Results.Ok();
    }

    private static IResult SetLevel(
        string id, ScriptLevelForm form, HttpContext context, DeviceScripts scripts, Roles roles, Confirmations confirm, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.AccessRoles) is { } refused)
        {
            return refused;
        }

        if (scripts.Find(id) is not { } script || roles.Find(form.Role ?? "") is not { } role)
        {
            return Results.NotFound(new { error = "That script or role no longer exists." });
        }

        var before = ScriptAccess.Of(role, script);
        if (form.Level > before && confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        if (roles.SetOwn(role.Id, script, form.Level, Who.Of(context.User)) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var change = $"{script.Name} from {ScriptAccess.LevelNames[before]} to {ScriptAccess.LevelNames[form.Level]}";
        log.Record(context, "access", "role.change", $"Changed the role {role.Name}", detail: change, target: role.Name);
        return Results.Ok();
    }

    private static List<string> Difference(List<string> before, List<string> after) =>
        [.. after.Except(before), .. before.Except(after)];
}
