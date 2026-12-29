namespace RabbidLab.Server;

/// <summary>More means there's more than MostRows</summary>
public sealed record AuditPage(List<AuditRow> Rows, bool More);

/// <summary>gets the audit's rows together for the page, Overview and a History tab</summary>
public sealed class AuditReader(
    IDirectoryExtras tools,
    IAuditDirectory directory,
    AuditStore store,
    AuditCollector collector,
    ActivityLog activity)
{
    public const int MostRows = 2000;
    private const int MostActivity = 1000;

    /// <summary>reread asks the domain controllers first, that's Refresh</summary>
    public async Task<AuditPage> ReadRecent(int days, bool reread, CancellationToken stop)
    {
        var (changes, more) = await tools.Changes(days, stop);
        if (reread)
        {
            await collector.Round(stop, onlyIfStale: true);
        }

        var entries = store.Since(DateTime.UtcNow.AddDays(-days));
        var newest = entries.TakeLast(MostRows).ToList();
        var rows = AuditView.Rows(newest, changes, OwnActivity(), directory.ServiceAccount);
        return new AuditPage(rows, more || entries.Count > MostRows || rows.Count > MostRows);
    }

    public async Task<List<AuditRow>> ReadHistory(string dn, CancellationToken stop)
    {
        var days = collector.KeepDays;
        var change = await tools.ChangesOf(dn, days, stop);
        var entries = store.Of(dn.Trim(), change?.Guid, DateTime.UtcNow.AddDays(-days));
        var rows = AuditView.Rows(entries, change is null ? [] : [change], OwnActivity(), directory.ServiceAccount);
        return [.. rows.Take(MostRows)];
    }

    private List<ActivityEntry> OwnActivity() =>
        [
            .. activity
                .Recent(MostActivity)
                .Where(entry => entry.Area == "users" && entry.Action.StartsWith("ad.", StringComparison.Ordinal)),
        ];
}
