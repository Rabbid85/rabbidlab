namespace RabbidLab.Server;

/// <summary>what the Sync page shows</summary>
public sealed partial class SyncEngine
{
    private const int ShownEvents = 200;

    private static readonly TimeSpan ShowResultFor = TimeSpan.FromMinutes(30);

    /// <summary>fresh asks every DC again, while a sync runs it's always what we already know</summary>
    public async Task<object> View(bool fresh, CancellationToken stop)
    {
        var look = last;
        if (look is null || (!IsRunning && (fresh || DateTime.UtcNow - look.At > Fresh)))
        {
            look = await LookAgain(stop);
        }

        var canSync = tools.SyncLogin() is not null;
        var client = look.Server is { } server ? FindClient(server) : null;
        lock (gate)
        {
            var saved = file.Read();
            var recent = Recent();
            return new
            {
                Running = run is { Finished: null },
                run?.What,
                run?.Full,
                run?.Started,
                recent?.Problem,
                recent?.Copied,
                CanSync = canSync,
                Windows = OperatingSystem.IsWindows(),
                Since = Since(saved),
                saved.Last,
                look.Scan.More,
                Dcs = look.Dcs.Select(dc => ToView(dc, look.Scan, recent)).ToList(),
                M365 = look.Server is null ? null : ToView(look.Server, client, saved.Entra, recent),
                look.Entra,
                Changes = look.Scan.Changes.Select(change => ToView(change, saved)).ToList(),
                Feed = saved.Feed.Take(ShownEvents).ToList(),
            };
        }
    }

    // what the last sync said about each row stays up for a while
    private SyncRun? Recent()
    {
        var isOld = run?.Finished is { } finished && DateTime.UtcNow - finished > ShowResultFor;
        return isOld ? null : run;
    }

    private async Task<Look> LookAgain(CancellationToken stop)
    {
        var (_, dcs) = await tools.SyncDcs(stop);
        var scan = await tools.SyncScan(dcs, Since(file.Read()), stop);
        SyncEntra.Found? entra = null;
        try
        {
            entra = await tools.EntraSync(stop);
        }
        catch (Exception e) when (e is LdapRefused or DirectoryProblem)
        {
            // then Microsoft 365 just doesn't show
        }

        var look = new Look(DateTime.UtcNow, dcs, scan, entra);
        lock (gate)
        {
            last = look;
        }

        return look;
    }

    private static object ToView(SyncDc dc, SyncScan scan, SyncRun? recent)
    {
        var missing = CountOn(scan, dc.Name, SyncCompare.Pending);
        var part = recent?.Part(dc.Name) ?? Idle(dc, scan, missing);
        return new
        {
            dc.Name,
            dc.Host,
            dc.Site,
            dc.ReadOnly,
            part.S,
            part.F,
            part.Label,
            part.Error,
            part.Advice,
            Missing = missing,
        };
    }

    private static SyncPart Idle(SyncDc dc, SyncScan scan, int missing)
    {
        if (scan.Unreadable.TryGetValue(dc.Name, out var why))
        {
            return SyncPart.Bad("Unreachable", why, SyncWhy.CheckOnline);
        }

        return new SyncPart("idle", 0, missing > 0 ? $"{Changes(missing)} pending" : "In sync");
    }

    private object ToView(string server, Client? client, SyncEntraFile? entra, SyncRun? recent)
    {
        var part = recent?.Part(SyncRun.M365) ?? NotReady(server, client) ?? Idle(entra);
        return new
        {
            Server = server,
            Client = client is not null,
            Online = client is not null && clients.IsOnline(client),
            part.S,
            part.F,
            part.Label,
            part.Error,
            part.Advice,
            entra?.At,
            entra?.Next,
            entra?.Sent,
        };
    }

    // the page fills in {at}, it knows the time zone
    private static SyncPart Idle(SyncEntraFile? entra) => entra switch
    {
        { Ok: false } => SyncPart.Bad("The last sync failed", entra.Error, null),
        { At: not null } => new SyncPart("idle", 0, "Last synced at {at}"),
        _ => new SyncPart("idle", 0, "Never synced"),
    };

    private static object ToView(SyncChange change, SyncFile saved) => new
    {
        change.Id,
        change.Kind,
        change.Name,
        change.Sub,
        change.What,
        change.Details,
        change.On,
        change.At,
        Places = new Dictionary<string, string>(change.Places, StringComparer.OrdinalIgnoreCase)
        {
            [SyncRun.M365] = GoesToM365(change) ? saved.Sent.GetValueOrDefault(KeyOf(change), SyncCompare.Pending) : "na",
        },
    };
}
