using System.Net;

namespace RabbidLab.Server;

/// <summary>finds devices on the ranges it's given and keeps them in network.json, scan jobs say what and when</summary>
public sealed partial class NetworkScan(
    DataFolder folder,
    INetProbe probe,
    Clients clients,
    ActivityLog log,
    TimeProvider clock,
    ILogger<NetworkScan> logger)
{
    private readonly JsonFile<NetworkFile> file = folder.Json<NetworkFile>("network.json", JsonStyle.Indented);
    private readonly Lock gate = new();
    private ScanProgress? current;

    /// <summary>a scan finished, a job may be waiting for it</summary>
    public event Action? Ended;

    /// <summary>how many devices answered the last finished scan</summary>
    public int LastFound { get; private set; }

    public bool Busy => current is not null;

    /// <summary>false when one is already running or there's nothing to scan</summary>
    public bool Start(string by, IReadOnlyList<NetRange> ranges, ScanOptions? options = null)
    {
        var usable = ranges.Where(range => Cidr.Normal(range.Cidr) is not null).DistinctBy(range => range.Cidr).ToList();
        ScanProgress progress;
        lock (gate)
        {
            if (Busy || usable.Count == 0)
            {
                return false;
            }
            progress = new ScanProgress
            {
                By = by,
                Started = clock.GetUtcNow().UtcDateTime,
                Ranges = usable,
                Options = options ?? new ScanOptions(),
            };
            current = progress;
        }

        _ = Task.Run(() => Run(progress));
        return true;
    }

    private async Task Run(ScanProgress progress)
    {
        try
        {
            await Scan(progress);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "The network scan failed");
        }
        finally
        {
            // before it's free again, a waiting job reads the count right after
            LastFound = progress.Up.Count;
            lock (gate)
            {
                current = null;
            }
            Ended?.Invoke();
        }
    }

    private async Task Scan(ScanProgress progress)
    {
        var saved = Read();
        var isFirst = saved.LastScan is null;
        var questions = new DeviceQuestions(probe, saved.Community, KnownSystems());
        var sweep = new NetworkSweep(probe, questions, progress, (range, facts) => Keep(range.Cidr, facts, isFirst), logger);
        await sweep.Run();

        var at = clock.GetUtcNow().UtcDateTime;
        var scanned = progress.Ranges.Select(range => range.Cidr).ToHashSet();
        Change(network =>
        {
            foreach (var device in network.Devices.Where(d => scanned.Contains(d.Range) && !progress.Up.ContainsKey(d.Ip)))
            {
                SetOffline(device);
            }
            foreach (var cidr in scanned)
            {
                network.Scanned[cidr] = at;
            }
            network.LastScan = at;
        });
    }

    /// <summary>scans a few devices again right now</summary>
    public async Task Rescan(IReadOnlyCollection<string> ids, CancellationToken stop)
    {
        var saved = Read();
        var questions = new DeviceQuestions(probe, saved.Community, KnownSystems());
        var limits = new ParallelOptions { MaxDegreeOfParallelism = RescansAtOnce, CancellationToken = stop };
        await Parallel.ForEachAsync(saved.Devices.Where(d => ids.Contains(d.Id)), limits, async (device, token) =>
        {
            var ip = IPAddress.Parse(device.Ip);
            var (isUp, ms, ttl) = await probe.Ping(ip, PingWait, token);
            isUp = isUp || await probe.AnswersPort(ip, token);
            var mac = probe.Arp().GetValueOrDefault(device.Ip);
            if (!isUp && mac is null)
            {
                KeepAnswers(new Dictionary<string, int?> { [device.Id] = null });
                return;
            }
            Keep(device.Range, await questions.Ask(questions.Start(ip, ms, ttl, mac), isDeep: false, token), isFirst: false);
        });
    }

    // what Devices says each computer runs
    private Dictionary<string, string> KnownSystems()
    {
        var systems = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var client in clients.All().Where(c => c.Os is not null))
        {
            systems[client.Computer] = client.Os!;
        }
        return systems;
    }
}
