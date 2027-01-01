using System.Globalization;

namespace RabbidLab.Server;

public static class DirectoryActionsApi
{
    public static void MapDirectoryActionsApi(this WebApplication app)
    {
        MapObjects(app);
        MapUsers(app);
    }

    private static void MapObjects(WebApplication app)
    {
        app.MapPost("/api/ad/computers", (NewAdComputer form, HttpContext context, IDirectoryActions tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdCreate, async () =>
            {
                var computer = await tools.CreateComputer(form, context.RequestAborted);
                var place = computer.Where.Length > 0 ? computer.Where : "the domain";
                log.Record(
                    context,
                    "users",
                    "ad.computer.create",
                    $"Created the computer account {computer.Name} in {place}",
                    target: computer.Name);
                return Results.Ok(computer);
            }));

        app.MapPost("/api/ad/ous", (NewAdOu form, HttpContext context, IDirectoryActions tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdCreate, async () =>
            {
                var ou = await tools.CreateOu(form, context.RequestAborted);
                log.Record(context, "users", "ad.ou.create", $"Created the OU {ou.Path}", target: ou.Name);
                return Results.Ok(ou);
            }));

        app.MapPost("/api/ad/object/move", (ObjectMoveForm form, HttpContext context, IDirectoryActions tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdChange, async () =>
            {
                var where = await tools.MoveObject(form.Dn ?? "", form.Ou ?? "", context.RequestAborted);
                log.Record(context, "users", "ad.move", $"Moved {Ldap.Name(form.Dn!)} to {where}", target: Ldap.Name(form.Dn!));
                return Results.Ok(new { where });
            }));

        app.MapPost("/api/ad/object/groups", (ObjectGroupsForm form, HttpContext context, IDirectoryActions tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdGroups, async () =>
            {
                var add = PlainText.Filled(form.Add);
                var remove = PlainText.Filled(form.Remove);
                var warning = await tools.ChangeMemberOf(form.Dn ?? "", add, remove, context.RequestAborted);
                log.Record(
                    context,
                    "users",
                    "ad.memberof",
                    $"Changed group membership for {Ldap.Name(form.Dn!)}",
                    warning is null ? "ok" : "warning",
                    DescribeGroups(add, remove, warning),
                    target: Ldap.Name(form.Dn!));
                return Results.Ok(new { warning });
            }));

        app.MapPost("/api/ad/object/edit", (ObjectEdit form, HttpContext context, IDirectoryActions tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdChange, async () =>
            {
                var changed = await tools.EditObject(form, context.RequestAborted);
                RecordEdit(context, log, Ldap.Name(form.Dn!), changed);
                return Results.Ok(new { changed });
            }));
    }

    private static void MapUsers(WebApplication app)
    {
        app.MapPost("/api/ad/users/{username}/flag", (
            string username,
            FlagForm form,
            HttpContext context,
            IDirectoryActions tools,
            ActivityLog log) =>
            UsersApi.Try(context, PermissionFor(form.Flag), async () =>
            {
                var option = AccountOptions.Get(form.Flag);
                await tools.SetFlag(username, option.Id, form.On, context.RequestAborted);
                log.Record(
                    context,
                    "users",
                    $"ad.flag.{option.Id}.{(form.On ? "on" : "off")}",
                    option.Describe(username, form.On),
                    target: username);
                return Results.Ok();
            }));

        app.MapPost("/api/ad/users/{username}/expiry", (
            string username,
            ExpiryForm form,
            HttpContext context,
            IDirectoryActions tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdChange, async () =>
            {
                var last = ReadDay(form.Date);
                await tools.SetExpiry(username, last, context.RequestAborted);
                if (last is null)
                {
                    log.Record(context, "users", "ad.expiry.clear", $"Removed {username}'s account expiration", target: username);
                }
                else
                {
                    log.Record(
                        context,
                        "users",
                        "ad.expiry",
                        $"Set {username}'s account to expire at the end of {last:yyyy-MM-dd}",
                        target: username);
                }

                return Results.Ok();
            }));

        app.MapPost("/api/ad/users/{username}/edit", (
            string username,
            UserEdit form,
            HttpContext context,
            IDirectoryActions tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdChange, async () =>
            {
                var changed = await tools.Edit(username, form, context.RequestAborted);
                RecordEdit(context, log, username, changed);
                return Results.Ok(new { changed });
            }));

        app.MapPost("/api/ad/users/{username}/rename", (
            string username,
            AdRenameForm form,
            HttpContext context,
            IDirectoryActions tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdChange, async () =>
            {
                await tools.Rename(username, form.Name ?? "", context.RequestAborted);
                log.Record(context, "users", "ad.rename", $"Renamed {username} to {form.Name!.Trim()}", target: username);
                return Results.Ok();
            }));

        app.MapPost("/api/ad/users/{username}/move", (
            string username,
            AdMoveForm form,
            HttpContext context,
            IDirectoryActions tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdChange, async () =>
            {
                var where = await tools.Move(username, form.Ou ?? "", context.RequestAborted);
                log.Record(context, "users", "ad.move", $"Moved {username} to {where}", target: username);
                return Results.Ok(new { where });
            }));
    }

    // whoever may reset a password may also ask for a new one
    private static string PermissionFor(string? flag) =>
        string.Equals(flag?.Trim(), AccountOptions.MustChange, StringComparison.OrdinalIgnoreCase)
            ? Permissions.AdPassword
            : Permissions.AdChange;

    private static DateOnly? ReadDay(string? date)
    {
        if (string.IsNullOrWhiteSpace(date))
        {
            return null;
        }

        return DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : throw new ToolProblem("Select the account expiration date.");
    }

    private static void RecordEdit(HttpContext context, ActivityLog log, string name, List<string> changed)
    {
        if (changed.Count > 0)
        {
            log.Record(
                context,
                "users",
                "ad.edit",
                $"Edited properties of {name}",
                detail: $"Changed {string.Join(", ", changed)}",
                target: name);
        }
    }

    private static string DescribeGroups(List<string> add, List<string> remove, string? warning)
    {
        var parts = new List<string>();
        if (add.Count > 0)
        {
            parts.Add($"added to {string.Join(", ", add.Select(Ldap.Name))}");
        }

        if (remove.Count > 0)
        {
            parts.Add($"removed from {string.Join(", ", remove.Select(Ldap.Name))}");
        }

        var text = string.Join("; ", parts);
        return warning is null ? text : $"{text}. {warning}";
    }
}
