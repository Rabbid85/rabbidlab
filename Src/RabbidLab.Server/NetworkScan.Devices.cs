using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>the devices we found, and what people change about them</summary>
public sealed partial class NetworkScan
{
    private const int ChecksAtOnce = 32;
    private const int RescansAtOnce = 24;
    private const int LongestText = 64;

    // answered, but not the ping
    private const int NoPing = -1;

    private static readonly TimeSpan PingWait = TimeSpan.FromMilliseconds(ScanSteps.DefaultTimeout);

    /// <summary>what Scan now scanned last</summary>
    public ScanStep? Chosen => Read().Chosen;

    public void Choose(ScanStep scan) => Change(network => network.Chosen = scan);

    public void SetCommunity(string? community) =>
        Change(network => network.Community = PlainText.Line(community, LongestText) ?? "public");

    /// <summary>takes the New mark off</summary>
    public void Known(IReadOnlyCollection<string> ids) => Change(network =>
    {
        foreach (var device in network.Devices.Where(d => ids.Contains(d.Id)))
        {
            device.New = false;
        }
    });

    /// <summary>our own name and type for a device, empty goes back to what was detected</summary>
    public NetDevice? Edit(string id, NetEditForm form)
    {
        if (!string.IsNullOrEmpty(form.Kind) && !NetKinds.Names.ContainsKey(form.Kind))
        {
            throw new ToolProblem("Pick a type from the list.");
        }

        NetDevice? device = null;
        Change(network =>
        {
            device = network.Devices.FirstOrDefault(d => d.Id == id);
            if (device is null)
            {
                return;
            }
            var name = PlainText.Line(form.Name, LongestText);
            var kind = PlainText.Trimmed(form.Kind);
            device.Custom = name == device.Name ? null : name;
            device.CustomKind = kind == device.Kind ? null : kind;
        });
        return device;
    }

    /// <summary>how many were removed</summary>
    public int Forget(IReadOnlyCollection<string> ids)
    {
        var removed = 0;
        Change(network => removed = network.Devices.RemoveAll(d => ids.Contains(d.Id)));
        return removed;
    }

    /// <summary>back to never scanned, how many devices that removed or null while a scan runs</summary>
    public int? Reset()
    {
        lock (gate)
        {
            if (Busy)
            {
                return null;
            }

            var removed = 0;
            Change(network =>
            {
                removed = network.Devices.Count;
                network.Devices.Clear();
                network.Scanned.Clear();
                network.LastScan = null;
                network.Chosen = null;
            });
            return removed;
        }
    }

    public void Supplies(string id, List<PrinterSupply> supplies) => Change(network =>
    {
        if (network.Devices.FirstOrDefault(d => d.Id == id) is { } device)
        {
            device.Supplies = supplies;
        }
    });

    /// <summary>checks what we found on these ranges is still there, gives back the printers that are</summary>
    public async Task<List<NetDevice>> Check(IReadOnlyCollection<string> cidrs, CancellationToken stop)
    {
        // a scan does the same and more
        if (Busy || cidrs.Count == 0)
        {
            return [];
        }

        // the last one seen at an address has it now
        var devices = Read().Devices
            .Where(d => cidrs.Contains(d.Range))
            .GroupBy(d => d.Ip)
            .Select(sameAddress => LastSeen(sameAddress)!)
            .ToList();
        var answers = new ConcurrentDictionary<string, int?>();
        var limits = new ParallelOptions { MaxDegreeOfParallelism = ChecksAtOnce, CancellationToken = stop };
        await Parallel.ForEachAsync(devices, limits, async (device, token) =>
        {
            var ip = IPAddress.Parse(device.Ip);
            var (isUp, ms, _) = await probe.Ping(ip, PingWait, token);
            isUp = isUp || await probe.AnswersPort(ip, token);
            answers[device.Id] = isUp ? ms ?? NoPing : null;
        });

        KeepAnswers(answers);
        return [.. devices.Where(d => answers[d.Id] is not null && (d.CustomKind ?? d.Kind) == "printer")];
    }

    // ping times by device id, null is no answer
    private void KeepAnswers(IReadOnlyDictionary<string, int?> answers)
    {
        var at = clock.GetUtcNow().UtcDateTime;
        Change(network =>
        {
            foreach (var device in network.Devices.Where(d => answers.ContainsKey(d.Id)))
            {
                if (answers[device.Id] is not { } ms)
                {
                    SetOffline(device);
                    continue;
                }
                device.Online = true;
                device.Ping = ms == NoPing ? null : ms;
                device.Last = at;
            }
        });
    }

    private static void SetOffline(NetDevice device)
    {
        device.Online = false;
        device.Ping = null;
    }

    private void Keep(string cidr, NetFacts facts, bool isFirst)
    {
        var at = clock.GetUtcNow().UtcDateTime;
        NetDevice? joined = null;
        Change(network =>
        {
            var device = Find(network.Devices, facts);
            var isKnown = device is not null;
            if (device is null)
            {
                // everything is new to the first scan, so it marks nothing
                device = new NetDevice { Id = Ids.New(), First = at, New = !isFirst };
                network.Devices.Add(device);
                joined = isFirst ? null : device;
            }

            device.Ip = facts.Ip;
            device.Mac = facts.Mac ?? device.Mac;
            device.Range = cidr;
            device.Ping = facts.Ping;
            device.Ttl = facts.Ttl ?? device.Ttl;
            device.Last = at;
            device.Online = true;
            if (!isKnown || !facts.RanOutOfTime)
            {
                Describe(device, facts);
            }

            // whoever had this address before is gone from it
            foreach (var other in network.Devices.Where(d => d.Ip == facts.Ip && d != device))
            {
                SetOffline(other);
            }
        });

        if (joined is not null)
        {
            LogNew(joined);
        }
    }

    // by MAC first, it may have a new address
    private static NetDevice? Find(List<NetDevice> devices, NetFacts facts)
    {
        var sameCard = devices.FirstOrDefault(d =>
            facts.Mac is not null && string.Equals(d.Mac, facts.Mac, StringComparison.OrdinalIgnoreCase));
        return sameCard ?? LastSeen(devices.Where(d => d.Ip == facts.Ip && (d.Mac is null || facts.Mac is null)));
    }

    private static NetDevice? LastSeen(IEnumerable<NetDevice> sameAddress) => sameAddress.MaxBy(d => (d.Online, d.Last));

    private static void Describe(NetDevice device, NetFacts facts)
    {
        if (facts.Name is { } name)
        {
            device.Name = name;
            device.NameFrom = facts.NameFrom;
        }
        device.Vendor = MacVendors.Find(device.Mac) ?? device.Vendor;
        (device.Kind, device.Why) = NetKinds.Classify(facts, MacVendors.Find(facts.Mac));
        device.Os = facts.Os ?? device.Os;
        device.Ports = facts.Ports;
        device.Snmp = facts.SnmpDescr ?? device.Snmp;
        if (facts.Says is { } says)
        {
            device.Page = says.Title;
            device.Certificate = says.Certificate;
            device.Ssh = says.Ssh;
            device.Product = says.Html is null ? null : KnownSites.Describe(device.Name, null, $"{says.Title} {says.Html}");
        }
    }

    // alerts watch for this one
    private void LogNew(NetDevice device)
    {
        var known = new[] { NetKinds.Names[device.Kind], device.Vendor, device.Mac }.Where(text => !string.IsNullOrWhiteSpace(text));
        log.Record(
            "Network scan",
            device.Ip,
            "network",
            "network.new",
            $"{device.Name ?? device.Ip} ({device.Ip}) joined the network",
            "ok",
            string.Join(" · ", known),
            target: device.Name ?? device.Ip);
    }

    private NetworkFile Read()
    {
        lock (file.Gate)
        {
            if (file.Read().Ranges is not null)
            {
                Change(_ => { });
            }
            return file.Read();
        }
    }

    // always on a copy, someone may be reading the other one
    private void Change(Action<NetworkFile> change)
    {
        lock (file.Gate)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(file.Read(), JsonStyle.Indented);
            var network = JsonSerializer.Deserialize<NetworkFile>(json, JsonStyle.Indented)!;
            UseCidrs(network);
            change(network);
            file.Save(network);
        }
    }

    // old files kept a list of ranges, and devices named theirs by id
    private static void UseCidrs(NetworkFile network)
    {
        foreach (var range in network.Ranges ?? [])
        {
            foreach (var device in network.Devices.Where(d => d.Range == range.Id))
            {
                device.Range = range.Cidr;
            }
        }
        network.Ranges = null;
    }
}
