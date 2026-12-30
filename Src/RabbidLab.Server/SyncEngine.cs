using System.Globalization;

namespace RabbidLab.Server;

/// <summary>Sync all, Sync DCs and Sync Microsoft 365, one at a time</summary>
public sealed partial class SyncEngine(
    DirectoryTools tools,
    IReplicator replicator,
    DeviceJobs jobs,
    Clients clients,
    ActivityLog activity,
    DataFolder folder,
    ILogger<SyncEngine> log)
{
    private const int KeptEvents = 500;
    private const int ShownProblems = 3;

    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(5);

    private readonly JsonFile<SyncFile> file = folder.Json<SyncFile>("sync.json", JsonStyle.Compact);
    private readonly Lock gate = new();
    private SyncRun? run;
    private Look? last;

    private bool IsRunning
    {
        get
        {
            lock (gate)
            {
                return run is { Finished: null };
            }
        }
    }

    /// <summary>says why it can't, null when it's off</summary>
    public string? Start(string what, bool full, string by, string? from)
    {
        if (what is not ("all" or "dcs" or "m365"))
        {
            return "Pick Sync all, Sync DCs or Sync Microsoft 365.";
        }

        if (what != "m365" && !OperatingSystem.IsWindows())
        {
            return $"Syncing domain controllers needs {Product.Title} on Windows.";
        }

        if (tools.SyncLogin() is not { } login)
        {
            return "Syncing requires a service account. Set one up in Settings > Active Directory.";
        }

        var started = new SyncRun(what, full, by);
        lock (gate)
        {
            if (run is { Finished: null })
            {
                return "A sync is already running.";
            }

            // the DCs we know wait right away, or the page shows the last sync's for a moment
            AddParts(started, last?.Dcs ?? []);
            run = started;
        }

        var caller = Caller.Current;
        _ = Task.Run(async () =>
        {
            Caller.Set(caller!);
            await Go(started, login, from);
        });
        return null;
    }

    // a day back, or to when every DC last had everything if that's longer ago, but never more than a week
    private static DateTime Since(SyncFile saved)
    {
        var day = DateTime.UtcNow.AddDays(-1);
        var week = DateTime.UtcNow.AddDays(-7);
        if (saved.Clean is not { } clean || clean > day)
        {
            return day;
        }

        return clean < week ? week : clean;
    }

    // nobody waits for this one, whatever goes wrong has to end up on the page and in the log
    private async Task Go(SyncRun current, SyncLogin login, string? from)
    {
        try
        {
            await Sync(current, login);
        }
        catch (Exception e)
        {
            log.LogWarning(e, "The sync stopped");
            current.Stop(e.Message);
        }
        finally
        {
            lock (gate)
            {
                current.Finish();
                last = null;
            }

            var problems = current.Problems;
            activity.Record(
                current.By,
                from,
                "users",
                "ad.sync",
                Describe(current),
                problems.Count == 0 ? "ok" : "failed",
                problems.Count == 0 ? null : string.Join(" ", problems.Take(ShownProblems)));
        }
    }

    private async Task Sync(SyncRun current, SyncLogin login)
    {
        var stop = CancellationToken.None;
        var (_, dcs) = await tools.SyncDcs(stop);
        AddParts(current, dcs);
        var since = Since(file.Read());
        var scan = await tools.SyncScan(dcs, since, stop);
        if (current.SyncsDcs)
        {
            scan = await SyncDcs(current, new DcRound(dcs, login, since), scan, stop);
        }

        if (current.SyncsM365)
        {
            await SyncM365(current, scan, since, stop);
        }

        var hasEverything = scan.Unreadable.Count == 0 && scan.Changes.All(change => !change.Places.ContainsValue(SyncCompare.Pending));
        Update(saved =>
        {
            saved.Last = current.Started;
            if (hasEverything && current.Problems.Count == 0)
            {
                saved.Clean = current.Started;
            }
        });
    }

    private static void AddParts(SyncRun current, List<SyncDc> dcs)
    {
        if (current.SyncsDcs)
        {
            dcs.ForEach(dc => current.Add(dc.Name));
        }

        if (current.SyncsM365)
        {
            current.Add(SyncRun.M365);
        }
    }

    private static string Describe(SyncRun current)
    {
        const string dcs = "Replicated all domain controllers";
        var m365 = $"Microsoft 365 ({(current.Full ? "full" : "delta")})";
        return current.What switch
        {
            "m365" => $"Synced {m365}",
            "all" when !current.HasNoEntra => $"{dcs} and synced {m365}",
            _ => dcs,
        };
    }

    // the page reads the same file object, so it only changes in here
    private void Update(Action<SyncFile> change)
    {
        lock (gate)
        {
            var saved = file.Read();
            change(saved);
            file.Save(saved);
        }
    }

    private void Keep(List<SyncEvent> events)
    {
        if (events.Count > 0)
        {
            Update(saved => saved.Feed = [.. events.Concat(saved.Feed).Take(KeptEvents)]);
        }
    }

    private static SyncEvent NewEvent(SyncChange change, string from, string to, string state, string? why) => new()
    {
        Id = Guid.NewGuid().ToString("N")[..12],
        At = DateTime.UtcNow,
        From = from,
        To = to,
        Change = change.Id,
        Kind = change.Kind,
        Name = change.Name,
        Sub = change.Sub,
        What = change.What,
        Details = [.. change.Details],
        S = state,
        Why = why,
    };

    // Entra Connect leaves computers and OUs alone
    private static bool GoesToM365(SyncChange change) => change.Kind is not ("computer" or "ou" or "other");

    private static string KeyOf(SyncChange change) => $"{change.Id}|{change.At:O}";

    private static DateTime? TimeIn(string key)
    {
        var time = key[(key.IndexOf('|') + 1)..];
        return DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null;
    }

    private sealed record Look(DateTime At, List<SyncDc> Dcs, SyncScan Scan, SyncEntra.Found? Entra)
    {
        /// <summary>null without Entra Connect</summary>
        public string? Server => Entra is { Kind: "connect" } ? Entra.Server : null;
    }
}
