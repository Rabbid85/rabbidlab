namespace RabbidLab.Server;

public sealed record AuditKeepForm(int? Days);

public static class AuditApi
{
    private const int OverviewDays = 14;
    private const int OverviewRows = 50;

    public static void AddAudit(this IServiceCollection services)
    {
        services.AddSingleton<ISecurityLog>(_ => OperatingSystem.IsWindows() ? new WindowsSecurityLog() : new NoSecurityLog());
        services.AddSingleton<IAuditDirectory>(provider => provider.GetRequiredService<DirectoryTools>());
        services.AddSingleton<AuditStore>();
        services.AddSingleton<AuditReader>();
        services.AddSingleton<AuditCollector>();
        services.AddHostedService(provider => provider.GetRequiredService<AuditCollector>());
    }

    public static void MapAuditApi(this WebApplication app)
    {
        app.MapGet("/api/ad/audit", GetAudit);
        app.MapGet("/api/ad/audit/newest", GetNewest);
        app.MapGet("/api/ad/history", GetHistory);
        app.MapPost("/api/ad/audit/keep", SetKeep);
    }

    private static Task<IResult> GetAudit(
        int? days,
        bool? again,
        HttpContext context,
        AuditReader reader,
        AuditCollector collector,
        IAuditDirectory directory) =>
        UsersApi.Try(context, Permissions.AdView, async () =>
        {
            var keep = collector.KeepDays;
            var page = await reader.ReadRecent(Math.Clamp(days ?? keep, 1, keep), again == true, context.RequestAborted);
            return Results.Ok(new
            {
                rows = page.Rows.Take(AuditReader.MostRows),
                dcs = AuditView.Dcs(collector.Dcs(), page.Rows),
                keep,
                more = page.More,
                windows = OperatingSystem.IsWindows(),
                account = directory.ServiceAccount is not null,
            });
        }, change: false, whole: true);

    private static Task<IResult> GetNewest(HttpContext context, AuditReader reader, AuditCollector collector) =>
        UsersApi.Try(context, Permissions.AdView, async () =>
        {
            var page = await reader.ReadRecent(Math.Min(collector.KeepDays, OverviewDays), false, context.RequestAborted);
            var groups = page.Rows.Where(row => row.Attribute.Equals("member", StringComparison.OrdinalIgnoreCase));
            return Results.Ok(new
            {
                changes = page.Rows.Take(OverviewRows),
                groups = groups.Take(OverviewRows),
            });
        }, change: false, whole: true);

    private static Task<IResult> GetHistory(
        string? dn,
        HttpContext context,
        AuditReader reader,
        AuditCollector collector,
        ChangeJournal journal) =>
        UsersApi.Try(context, Permissions.AdView, async () =>
        {
            if (string.IsNullOrWhiteSpace(dn))
            {
                return Results.BadRequest(new { error = "Select an object to show its history." });
            }

            var rows = await reader.ReadHistory(dn, context.RequestAborted);

            // so the page knows which ones this person can undo
            var changes = rows
                .Select(row => row.Change)
                .OfType<string>()
                .Distinct()
                .Select(journal.Find)
                .OfType<Change>()
                .ToDictionary(change => change.Id, change => journal.Brief(context, change));
            return Results.Ok(new { rows, keep = collector.KeepDays, changes });
        }, change: false);

    private static IResult SetKeep(
        AuditKeepForm form,
        HttpContext context,
        SettingsStore settings,
        AuditStore store,
        ActivityLog activity)
    {
        if (Access.RefuseUnless(context, Permissions.AdConnect) is { } refused)
        {
            return refused;
        }

        if (form.Days is not ({ } days and (30 or 90 or 365)))
        {
            return Results.BadRequest(new { error = "Select 30 days, 90 days or 1 year." });
        }

        settings.Change(saved => saved.AuditDays = days);
        store.Prune(days, now: true);
        var length = days == 365 ? "1 year" : $"{days} days";
        activity.Record(context, "users", "ad.audit.keep", $"Set the AD audit to keep changes for {length}");
        return Results.Ok(new { keep = days });
    }
}
