using System.Text;

namespace RabbidLab.Server;

/// <summary>whatever a change needs, plus a domain admin login when the service account isn't allowed</summary>
public sealed record GpoForm(
    string? Name = null,
    string? From = null,
    string? Link = null,
    string? Gpo = null,
    string? Target = null,
    bool? Computer = null,
    bool? User = null,
    string? Filter = null,
    string? Trustee = null,
    bool? Apply = null,
    string? Comment = null,
    string? Backup = null,
    bool Add = false,
    bool Remove = false,
    bool? Enabled = null,
    bool? Enforced = null,
    int? Order = null,
    bool? Blocked = null,
    string? Id = null,
    string? Description = null,
    string? Query = null,
    string? Space = null,
    string? Username = null,
    string? Password = null)
{
    public GpoLogin Login => new(Username, Password);
}

public static class GroupPolicyApi
{
    public static void MapGroupPolicyApi(this WebApplication app)
    {
        app.MapGet("/api/gpo", ReadAll);
        app.MapGet("/api/gpo/{id}", Read);
        app.MapGet("/api/gpo/{id}/report", ReadReport);

        app.MapPost("/api/gpo", Create);
        app.MapPost("/api/gpo/{id}/rename", Rename);
        app.MapPost("/api/gpo/{id}/status", SetStatus);
        app.MapPost("/api/gpo/{id}/wmi", SetWmiFilter);
        app.MapPost("/api/gpo/{id}/apply", SetApply);
        app.MapPost("/api/gpo/{id}/delete", Delete);
        app.MapPost("/api/gpo/{id}/backup", Backup);

        app.MapPost("/api/gpo/backup-all", BackupAll);
        app.MapPost("/api/gpo/restore", Restore);
        app.MapPost("/api/gpo/link", Link);
        app.MapPost("/api/gpo/block", Block);
        app.MapPost("/api/gpo/wmi-filters", SaveWmiFilter);
        app.MapPost("/api/gpo/wmi-filters/{id}/delete", DeleteWmiFilter);

        app.MapGet("/api/gpo/gpmc", ReadGpmc);
        app.MapPost("/api/gpo/gpmc/install", InstallGpmc);

        app.MapClientDeployApi();
    }

    internal static Task<IResult> View(HttpContext context, Func<Task<IResult>> work) =>
        UsersApi.Try(context, Permissions.GpoView, work, change: false);

    /// <summary>login tells the page to ask for a domain admin</summary>
    internal static Task<IResult> Change(HttpContext context, string permission, Func<Task<IResult>> work) =>
        UsersApi.Try(
            context,
            permission,
            async () =>
            {
                try
                {
                    return await work();
                }
                catch (GpoNeedsLogin e)
                {
                    return Results.Json(new { error = e.Message, login = true }, statusCode: StatusCodes.Status403Forbidden);
                }
            },
            confirm: true);

    internal static IResult Bad(string problem) => Results.BadRequest(new { error = problem });

    private static IResult Done() => Results.Ok(new { });

    private static Task<IResult> ReadAll(HttpContext context, IGroupPolicy policies) =>
        View(context, async () => Results.Ok(await policies.GroupPolicy(context.RequestAborted)));

    private static Task<IResult> Read(string id, HttpContext context, IGroupPolicy policies) =>
        View(context, async () => Results.Ok(await policies.GpoDetail(id, context.RequestAborted)));

    private static Task<IResult> ReadReport(string id, HttpContext context, IGroupPolicy policies) =>
        View(context, async () =>
        {
            var (html, name) = await policies.GpoReport(id, context.RequestAborted);
            var fileName = string.Join('-', name.Split(Path.GetInvalidFileNameChars()));
            return Results.File(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", $"{fileName}.html");
        });

    private static Task<IResult> Create(GpoForm form, HttpContext context, IGroupPolicy policies, ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var stop = context.RequestAborted;
            var (id, warning) = await policies.NewGpo(form.Name ?? "", form.From, form.Link, form.Login, stop);

            var name = form.Name?.Trim();
            var source = string.IsNullOrWhiteSpace(form.From) ? "" : $" as a copy of {await policies.GpoName(form.From, stop)}";
            log.Record(
                context,
                "users",
                "gpo.new",
                $"Created the GPO {name}{source}",
                warning is null ? "ok" : "warning",
                warning,
                target: name);
            if (!string.IsNullOrWhiteSpace(form.Link) && warning is null)
            {
                log.Record(context, "users", "gpo.link", $"Linked {name} to {policies.PlaceName(form.Link)}", target: name);
            }

            return Results.Ok(new { id, warning });
        });

    private static Task<IResult> Rename(
        string id,
        GpoForm form,
        HttpContext context,
        IGroupPolicy policies,
        ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var before = await policies.GpoName(id, context.RequestAborted);
            await policies.RenameGpo(id, form.Name ?? "", form.Login, context.RequestAborted);
            log.Record(context, "users", "gpo.rename", $"Renamed the GPO {before} to {form.Name?.Trim()}", target: form.Name?.Trim());
            return Done();
        });

    private static Task<IResult> SetStatus(
        string id,
        GpoForm form,
        HttpContext context,
        IGroupPolicy policies,
        ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var computer = form.Computer ?? true;
            var user = form.User ?? true;
            await policies.SetGpoStatus(id, computer, user, form.Login, context.RequestAborted);

            var name = await policies.GpoName(id, context.RequestAborted);
            log.Record(context, "users", "gpo.status", $"Set the GPO status of {name} to {StatusText(computer, user)}", target: name);
            return Done();
        });

    private static string StatusText(bool computer, bool user) => (computer, user) switch
    {
        (true, true) => "Enabled",
        (true, false) => "User configuration settings disabled",
        (false, true) => "Computer configuration settings disabled",
        _ => "All settings disabled",
    };

    private static Task<IResult> SetWmiFilter(
        string id,
        GpoForm form,
        HttpContext context,
        IGroupPolicy policies,
        ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var filter = await policies.SetGpoWmi(id, form.Filter, form.Login, context.RequestAborted);

            var name = await policies.GpoName(id, context.RequestAborted);
            var title = filter is null ? $"Removed the WMI filter from {name}" : $"Applied the WMI filter {filter} to {name}";
            log.Record(context, "users", "gpo.wmi", title, target: name);
            return Done();
        });

    private static Task<IResult> SetApply(
        string id,
        GpoForm form,
        HttpContext context,
        IGroupPolicy policies,
        ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var apply = form.Apply ?? true;
            await policies.SetGpoApply(id, form.Trustee ?? "", apply, form.Login, context.RequestAborted);

            var trustee = form.Trustee?.Trim();
            var name = await policies.GpoName(id, context.RequestAborted);
            var change = apply ? $"Added {trustee} to" : $"Removed {trustee} from";
            log.Record(context, "users", "gpo.apply", $"{change} security filtering on {name}", target: name);
            return Done();
        });

    private static Task<IResult> Delete(
        string id,
        GpoForm form,
        HttpContext context,
        IGroupPolicy policies,
        ActivityLog log) =>
        Change(context, Permissions.GpoDelete, async () =>
        {
            var name = await policies.GpoName(id, context.RequestAborted);
            await policies.DeleteGpo(id, form.Login, ActivityLog.Who(context), context.RequestAborted);
            log.Record(context, "users", "gpo.delete", $"Deleted the GPO {name} and its links. A backup was created first", target: name);
            return Done();
        });

    private static Task<IResult> Backup(
        string id,
        GpoForm form,
        HttpContext context,
        IGroupPolicy policies,
        ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var backup = await policies.BackupGpo(id, form.Comment, form.Login, ActivityLog.Who(context), context.RequestAborted);
            log.Record(context, "users", "gpo.backup", $"Backed up the GPO {backup.Name}", target: backup.Name);
            return Results.Ok(backup);
        });

    private static Task<IResult> BackupAll(GpoForm form, HttpContext context, IGroupPolicy policies, ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var (done, failed) = await policies.BackupAll(form.Comment, form.Login, ActivityLog.Who(context), context.RequestAborted);
            var warning = failed.Count > 0 ? $"Could not back up: {string.Join(", ", failed)}" : null;
            log.Record(context, "users", "gpo.backup", $"Backed up {done} GPOs", warning is null ? "ok" : "warning", warning);
            return Results.Ok(new { done, failed });
        });

    private static Task<IResult> Restore(GpoForm form, HttpContext context, IGroupPolicy policies, ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var id = await policies.RestoreGpo(form.Backup ?? "", form.Login, ActivityLog.Who(context), context.RequestAborted);
            var name = await policies.GpoName(id, context.RequestAborted);
            log.Record(context, "users", "gpo.restore", $"Restored the GPO {name} from a backup", target: name);
            return Results.Ok(new { id });
        });

    private static Task<IResult> Link(GpoForm form, HttpContext context, IGroupPolicy policies, ActivityLog log) =>
        Change(context, Permissions.GpoLink, async () =>
        {
            var gpo = form.Gpo ?? "";
            var target = form.Target ?? "";
            var change = new GpoLinkChange(form.Add, form.Remove, form.Enabled, form.Enforced, form.Order);
            await policies.Link(gpo, target, change, form.Login, context.RequestAborted);

            var name = await policies.GpoName(gpo, context.RequestAborted);
            log.Record(context, "users", "gpo.link", LinkText(change, name, policies.PlaceName(target)), target: name);
            return Done();
        });

    private static string LinkText(GpoLinkChange change, string name, string place)
    {
        if (change.Add)
        {
            return $"Linked {name} to {place}{(change.Enforced == true ? " (enforced)" : "")}";
        }

        if (change.Remove)
        {
            return $"Unlinked {name} from {place}";
        }

        if (change.Order is { } order)
        {
            return $"Changed the link order of {name} on {place} to {order}";
        }

        return change.Enabled is { } isEnabled
            ? $"{(isEnabled ? "Enabled" : "Disabled")} the link of {name} on {place}"
            : $"Set the link of {name} on {place} to {(change.Enforced == true ? "enforced" : "not enforced")}";
    }

    private static Task<IResult> Block(GpoForm form, HttpContext context, IGroupPolicy policies, ActivityLog log) =>
        Change(context, Permissions.GpoLink, async () =>
        {
            var target = form.Target ?? "";
            var isBlocked = form.Blocked ?? true;
            await policies.SetBlocked(target, isBlocked, form.Login, context.RequestAborted);

            var place = policies.PlaceName(target);
            var title = isBlocked ? $"Blocked inheritance on {place}" : $"Removed the inheritance block on {place}";
            log.Record(context, "users", "gpo.block", title, target: place);
            return Done();
        });

    private static Task<IResult> SaveWmiFilter(GpoForm form, HttpContext context, IGroupPolicy policies, ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            var edit = new WmiFilterEdit(form.Id, form.Name, form.Description, form.Query, form.Space);
            var id = await policies.SaveWmiFilter(edit, form.Login, ActivityLog.Who(context), context.RequestAborted);

            var word = string.IsNullOrWhiteSpace(form.Id) ? "Created" : "Changed";
            log.Record(
                context,
                "users",
                "gpo.wmifilter",
                $"{word} the WMI filter {form.Name?.Trim()}",
                "ok",
                form.Query,
                target: form.Name?.Trim());
            return Results.Ok(new { id });
        });

    private static Task<IResult> DeleteWmiFilter(
        string id,
        GpoForm form,
        HttpContext context,
        IGroupPolicy policies,
        ActivityLog log) =>
        Change(context, Permissions.GpoChange, async () =>
        {
            await policies.DeleteWmiFilter(id, form.Login, context.RequestAborted);
            log.Record(context, "users", "gpo.wmifilter", $"Deleted the WMI filter {form.Name?.Trim() ?? id}", target: form.Name?.Trim());
            return Done();
        });

    private static Task<IResult> ReadGpmc(HttpContext context, DirectoryTools tools, GpmcSetup setup) =>
        View(context, () => Task.FromResult(Results.Ok(setup.Now(tools.Gpmc.Here))));

    private static Task<IResult> InstallGpmc(HttpContext context, DirectoryTools tools, GpmcSetup setup, ActivityLog log) =>
        Change(context, Permissions.GpoChange, () => Task.FromResult(StartInstall(context, tools, setup, log)));

    private static IResult StartInstall(HttpContext context, DirectoryTools tools, GpmcSetup setup, ActivityLog log)
    {
        if (!GpmcSetup.Can)
        {
            return Bad($"Group Policy Management can be installed only when {Product.Title} runs on Windows.");
        }

        if (tools.Gpmc.Here)
        {
            return Bad("Group Policy Management is already installed on this server.");
        }

        if (!setup.Start(ActivityLog.Who(context), ActivityLog.Address(context)))
        {
            return Bad("Group Policy Management is already being installed.");
        }

        log.Record(context, "users", "gpo.gpmc.start", "Started installing Group Policy Management on this server", "ok", GpmcSetup.Command);
        return Results.Ok(setup.Now(false));
    }
}
