namespace RabbidLab.Server;

public static class DirectoryExtrasApi
{
    public static void MapDirectoryExtrasApi(this WebApplication app)
    {
        app.MapAuditApi();
        MapDomain(app);
        MapRecycleBin(app);
        MapSetup(app);
        MapAttributes(app);
    }

    private static void MapDomain(WebApplication app)
    {
        app.MapGet("/api/ad/printers", (bool? again, HttpContext context, IDirectoryExtras tools, PrintServers servers) =>
            UsersApi.Try(context, Permissions.AdView, async () =>
            {
                var stop = context.RequestAborted;
                var (published, more) = await tools.Printers(stop);
                var scan = await servers.Read(() => tools.PrintServerCandidates(stop), again == true, stop);
                return Results.Ok(new
                {
                    printers = PrintServers.Together(published, scan),
                    more,
                    servers = scan.Servers,
                    scanning = scan.Scanning,
                    at = scan.At,
                });
            }, change: false));

        app.MapGet("/api/ad/domain", (HttpContext context, IDirectoryExtras tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.DomainSettings(context.RequestAborted)),
                change: false,
                whole: true));

        app.MapPost("/api/ad/domain/{key}", (
            string key,
            DomainSettingForm form,
            HttpContext context,
            IDirectoryExtras tools,
            ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                var settings = await tools.SetDomainSetting(
                    key,
                    form.Value ?? "",
                    form.Username ?? "",
                    form.Password ?? "",
                    context.RequestAborted);
                var changed = settings.FirstOrDefault(setting => setting.Key == key);
                var title = $"Changed the domain setting {changed?.Name ?? key} to {changed?.Now ?? form.Value}";
                log.Record(context, "users", "ad.domain.set", title);
                return Results.Ok(settings);
            }));
    }

    private static void MapRecycleBin(WebApplication app)
    {
        app.MapGet("/api/ad/recycle", (HttpContext context, IDirectoryExtras tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.RecycleBin(context.RequestAborted)),
                change: false,
                whole: true));

        app.MapPost("/api/ad/recycle/restore", (DnForm form, HttpContext context, IDirectoryExtras tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdChange, async () =>
            {
                var dn = await tools.Restore(form.Dn ?? "", context.RequestAborted);
                log.Record(context, "users", "ad.restore", $"Restored {Ldap.Name(dn)} from the AD Recycle Bin", target: Ldap.Name(dn));
                return Results.Ok(new { dn });
            }));

        app.MapPost("/api/ad/recycle/enable", (SetupForm form, HttpContext context, IDirectoryExtras tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                await tools.EnableRecycleBin(form.Username ?? "", form.Password ?? "", context.RequestAborted);
                log.Record(context, "users", "ad.recycle.enable", "Enabled the AD Recycle Bin for the forest");
                return Results.Ok();
            }));
    }

    // there's no service account yet while these are used
    private static void MapSetup(WebApplication app)
    {
        app.MapGet("/api/ad/look/places", (string? domain, HttpContext context, IDirectoryExtras tools) =>
            UsersApi.Try(
                context,
                Permissions.AdConnect,
                async () => Results.Ok(await tools.LookPlaces(domain, context.RequestAborted)),
                change: false));

        app.MapGet("/api/ad/look/accounts", (
            string? domain,
            string? q,
            string? place,
            HttpContext context,
            IDirectoryExtras tools) =>
            UsersApi.Try(
                context,
                Permissions.AdConnect,
                async () => Results.Ok(await tools.LookAccounts(domain, q, place, context.RequestAborted)),
                change: false));

        app.MapPost("/api/ad/look/browse", (LookBrowseForm form, HttpContext context, IDirectoryExtras tools) =>
            UsersApi.Try(context, Permissions.AdConnect, async () =>
            {
                var place = await tools.BrowseAs(
                    form.Domain,
                    form.Username ?? "",
                    form.Password ?? "",
                    form.Dn,
                    context.RequestAborted);
                return Results.Ok(place);
            }, change: false));
    }

    private static void MapAttributes(WebApplication app)
    {
        app.MapGet("/api/ad/browse", (string? dn, HttpContext context, IDirectoryExtras tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.Browse(dn, context.RequestAborted)),
                change: false));

        app.MapGet("/api/ad/object", (string dn, HttpContext context, IDirectoryExtras tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.Attributes(dn, context.RequestAborted)),
                change: false));

        app.MapGet("/api/ad/object/find", (string? q, HttpContext context, IDirectoryExtras tools) =>
            UsersApi.Try(
                context,
                Permissions.AdView,
                async () => Results.Ok(await tools.FindAnything(q, context.RequestAborted)),
                change: false,
                whole: true));

        app.MapPost("/api/ad/object/attribute", (AttributeForm form, HttpContext context, IDirectoryExtras tools, ActivityLog log) =>
            UsersApi.Try(context, Permissions.AdAttributes, async () =>
            {
                var values = form.Values ?? [];
                var changed = await tools.SetAttribute(form.Dn ?? "", form.Name ?? "", values, context.RequestAborted);
                var typed = values.Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
                var verb = typed.Count == 0 ? "Cleared" : "Set";
                log.Record(
                    context,
                    "users",
                    "ad.attribute",
                    $"{verb} {form.Name} on {changed.Name}",
                    detail: typed.Count == 0 ? null : ListValues(typed),
                    target: changed.Name);
                return Results.Ok(changed);
            }));
    }

    private static string ListValues(List<string?> values)
    {
        const int Shown = 10;
        var more = values.Count > Shown ? $" and {values.Count - Shown} more" : "";
        return string.Join("; ", values.Take(Shown)) + more;
    }
}
