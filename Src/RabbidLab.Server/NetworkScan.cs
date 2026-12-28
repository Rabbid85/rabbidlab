using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;

namespace RabbidLab.Server;

/// <summary>A range of addresses a scan pings: its name and CIDR. A scan job's ranges have their CIDR as their id.</summary>
public sealed class NetRange
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Cidr { get; set; } = "";
}

/// <summary>A device that answered on the network: what it is (worked out from its replies), ports, name, vendor and SNMP.</summary>
public sealed class NetDevice
{
    public string Id { get; set; } = "";
    public string Ip { get; set; } = "";
    public string? Mac { get; set; }
    public string? Name { get; set; }
    public string? NameFrom { get; set; }
    public string? Vendor { get; set; }
    public string Kind { get; set; } = "unknown";
    public string? Why { get; set; }
    public string? Os { get; set; }
    public string? Custom { get; set; }
    public string? CustomKind { get; set; }
    public List<int> Ports { get; set; } = [];
    public int? Ping { get; set; }
    public int? Ttl { get; set; }
    public string? Snmp { get; set; }
    public DateTime First { get; set; }
    public DateTime Last { get; set; }
    public bool New { get; set; }
    public bool Online { get; set; } = true;
    public string Range { get; set; } = ""; // the CIDR of the range it was found on

    // What it says about itself, when a scan asks (a scan job's Read web pages, certificates and SSH banners): its web page's title, its certificate, its SSH banner,
    // and the product those make it out to be.
    public string? Page { get; set; }
    public string? Certificate { get; set; }
    public string? Ssh { get; set; }
    public string? Product { get; set; }

    /// <summary>A printer's toner and other supplies, read while it is watched.</summary>
    public List<PrinterSupply>? Supplies { get; set; }
}

public sealed class NetworkFile
{
    public string Community { get; set; } = "public";
    public List<NetDevice> Devices { get; set; } = [];
    public DateTime? LastScan { get; set; }

    /// <summary>When each range, by CIDR, was last scanned to the end.</summary>
    public Dictionary<string, DateTime> Scanned { get; set; } = [];

    /// <summary>Before 1.1.547 the ranges were kept here and each device named its range by id. Read once to move devices onto their range's CIDR, then dropped.</summary>
    public List<NetRange>? Ranges { get; set; }

    /// <summary>What Scan now scanned last, chosen again the next time. No job is made for it.</summary>
    public ScanStep? Chosen { get; set; }
}

public sealed record NetSettingsForm(string? Community);
public sealed record NetEditForm(string? Name, string? Kind);
public sealed record NetIdsForm(List<string>? Ids);
public sealed record NetScanForm(string? Range, ScanStep? Scan = null);

/// <summary>What one address said: whether it answered, how fast, its TTL, MAC, names, open ports and SNMP, and when asked, its web page, certificate and SSH banner.</summary>
public sealed record NetFacts(string Ip, bool Alive, int? Ping, int? Ttl, string? Mac, string? Dns, string? NetBios, List<int> Ports, string? SnmpDescr, string? SnmpName,
    bool Gateway, string? Os, NetSays? Says = null);

/// <summary>What a device says about itself: its web page's title and text, its certificate in words, and its SSH banner.</summary>
public sealed record NetSays(string? Title, string? Html, string? Certificate, string? Ssh);

/// <summary>How a scan pings: how long each ping waits, how many pings an address gets and the wait between them, and whether devices are asked what they say about themselves.</summary>
public sealed record ScanOptions(int Timeout = ScanSteps.DefaultTimeout, int Pings = 1, int Gap = 0, bool Deep = false);

/// <summary>A network this server is on: its range, a name, where it comes from in words, and whether it is a VPN connection.</summary>
public sealed record LocalNet(string Cidr, string Name, string From, bool Vpn);

/// <summary>How the scan reaches the network. Tests stand in for it.</summary>
public interface INetProbe
{
    Task<(bool Alive, int? Ms, int? Ttl)> Ping(IPAddress ip, TimeSpan wait, CancellationToken stop);
    Task<bool?> Tcp(IPAddress ip, int port, CancellationToken stop); // true open, false refused (it's there), null no answer
    Dictionary<string, string> Arp();
    Task<string?> Dns(IPAddress ip, CancellationToken stop);
    Task<(string? Name, string? Mac)> NetBios(IPAddress ip, CancellationToken stop);
    Task<(string? Descr, string? Name)> Snmp(IPAddress ip, string community, CancellationToken stop);
    Task<string?> Page(IPAddress ip, int port, bool tls, CancellationToken stop); // the start of its web page
    Task<string?> Certificate(IPAddress ip, int port, CancellationToken stop); // who its certificate is for and from, in words
    Task<string?> Banner(IPAddress ip, int port, CancellationToken stop); // the line an SSH server greets with
    IReadOnlyList<string> Gateways();
    IReadOnlyList<LocalNet> LocalNetworks();
    // Delay between starting one address and the next: 96 in flight at about 3.2 s each (nothing there) is 30 per second.
    TimeSpan Pace => TimeSpan.FromMilliseconds(33);
}

/// <summary>Network discovery: every address in the ranges a scan is given is pinged; hosts that block ping are found by open port or ARP. Identified by ports, names, MAC vendor,
/// SNMP and TTL, and when asked by their web page, certificate and SSH banner. Stored in network.json. Read-only. What is scanned and when is up to scan jobs (Jobs, ScanSteps).</summary>
public sealed partial class NetworkScan(DataFolder folder, INetProbe probe, Clients clients, ActivityLog log, TimeProvider clock, ILogger<NetworkScan> logger)
{
    public static readonly int[] PortList = [21, 22, 23, 53, 80, 88, 135, 139, 389, 443, 445, 515, 554, 631, 902, 3389, 5000, 5001, 5985, 8000, 8080, 9100, 62078];
    // The first ports tried on an address that doesn't answer ping: Windows, remote access and the web.
    private static readonly int[] Knock = [445, 3389, 135, 22, 80, 443];
    public static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>
    {
        ["router"] = "Router", ["switch"] = "Switch", ["ap"] = "Access point", ["server"] = "Server", ["pc"] = "PC", ["printer"] = "Printer", ["camera"] = "Camera",
        ["phone"] = "Phone or tablet", ["nas"] = "NAS", ["iot"] = "Smart device", ["unknown"] = "Unknown",
    };
    private const int AtOnce = 96, Identify = 24, WatchAtOnce = 32;
    // The longest one device's questions may take, and with its web page, certificate and SSH banner too.
    private static readonly TimeSpan IdentifyFor = TimeSpan.FromSeconds(6), IdentifyDeepFor = TimeSpan.FromSeconds(10);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<NetworkFile> file = folder.Json<NetworkFile>("network.json", Json);
    private readonly object gate = new();
    private Running? now;

    /// <summary>A scan finished. The jobs worker listens, so a run waiting on it moves on at once.</summary>
    public event Action? Ended;

    /// <summary>How many devices answered the last scan that finished.</summary>
    public int LastFound { get; private set; }

    /// <summary>A scan under way: who started it, and how far each range has got.</summary>
    private sealed class Running
    {
        public required string By { get; init; }
        public required DateTime Started { get; init; }
        public required List<NetRange> Ranges { get; init; }
        public required ScanOptions Options { get; init; }
        public ConcurrentDictionary<string, int> Done { get; } = new(); // how many addresses of each range are finished with
        public ConcurrentDictionary<string, int> At { get; } = new(); // how many have had their turn: where the ping has got to
        public ConcurrentDictionary<string, byte> Up { get; } = new(); // the addresses that have answered
        public ConcurrentDictionary<string, byte> Busy { get; } = new(); // the addresses being pinged or identified just now
        public int Found;
        public int Asked; // devices identified so far
        public bool Identifying;
    }

    public bool Busy => now is not null;

    // --- Ranges ---

    /// <summary>How many host addresses a CIDR has, without listing them. 0 if it isn't one Rabbid Lab scans.</summary>
    public static int Size(string cidr) => Normal(cidr) is { } n ? (1 << (32 - int.Parse(n[(n.IndexOf('/') + 1)..], System.Globalization.CultureInfo.InvariantCulture))) - 2 : 0;

    /// <summary>Host addresses in a CIDR (no network or broadcast address). Null if it isn't IPv4 CIDR or is too big.</summary>
    public static List<IPAddress>? Addresses(string cidr)
    {
        var slash = cidr.IndexOf('/');
        if (slash < 0 || !IPAddress.TryParse(cidr[..slash].Trim(), out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || !int.TryParse(cidr[(slash + 1)..].Trim(), out var bits) || bits is < 20 or > 30)
        {
            return null;
        }
        var mask = uint.MaxValue << (32 - bits);
        var start = BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes()) & mask;
        var size = 1u << (32 - bits);
        var list = new List<IPAddress>((int) size - 2);
        for (var i = 1u; i < size - 1; i++)
        {
            var b = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, start + i);
            list.Add(new IPAddress(b));
        }
        return list;
    }

    /// <summary>A CIDR written the usual way, with its network address: 10.10.1.7/24 is 10.10.1.0/24. Null when it's no good.</summary>
    public static string? Normal(string? cidr)
    {
        if (string.IsNullOrWhiteSpace(cidr) || Addresses(cidr.Trim()) is null)
        {
            return null;
        }
        var slash = cidr.IndexOf('/');
        var bits = int.Parse(cidr[(slash + 1)..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
        var mask = uint.MaxValue << (32 - bits);
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, BinaryPrimitives.ReadUInt32BigEndian(IPAddress.Parse(cidr[..slash].Trim()).GetAddressBytes()) & mask);
        return $"{new IPAddress(b)}/{bits}";
    }

    /// <summary>Whether an address is inside a range, worked out from the numbers.</summary>
    public static bool InRange(string ip, string cidr)
    {
        if (Normal(cidr) is not { } n || !IPAddress.TryParse(ip, out var a) || a.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }
        var bits = int.Parse(n[(n.IndexOf('/') + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        var mask = uint.MaxValue << (32 - bits);
        var start = BinaryPrimitives.ReadUInt32BigEndian(IPAddress.Parse(n[..n.IndexOf('/')]).GetAddressBytes());
        return (BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes()) & mask) == start;
    }

    // The file, with devices found before 1.1.547 moved from their range's old id onto its CIDR (once).
    private NetworkFile Loaded()
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Ranges is null)
            {
                return f;
            }
            var next = Copy(f);
            foreach (var d in next.Devices)
            {
                d.Range = next.Ranges!.FirstOrDefault(r => r.Id == d.Range)?.Cidr ?? d.Range;
            }
            next.Ranges = null;
            file.Save(next);
            return next;
        }
    }

    private static NetworkFile Copy(NetworkFile f) => JsonSerializer.Deserialize<NetworkFile>(JsonSerializer.Serialize(f, Json), Json)!;

    // --- Scanning ---

    /// <summary>Starts a scan of these ranges. False if one is already running or there is nothing to scan.</summary>
    public bool Start(string by, IReadOnlyList<NetRange> ranges, ScanOptions? options = null)
    {
        var list = ranges.Where(r => Normal(r.Cidr) is not null).DistinctBy(r => r.Cidr).ToList();
        Running run;
        lock (gate)
        {
            if (now is not null || list.Count == 0)
            {
                return false;
            }
            run = now = new Running { By = by, Started = clock.GetUtcNow().UtcDateTime, Ranges = list, Options = options ?? new ScanOptions() };
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Scan(run, CancellationToken.None);
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "The network scan failed");
            }
            finally
            {
                lock (gate)
                {
                    now = null;
                }
                LastFound = run.Found;
                Ended?.Invoke();
            }
        });
        return true;
    }

    /// <summary>The whole scan, for tests: waits until it's done.</summary>
    public async Task<bool> Run(string by, IReadOnlyList<NetRange> ranges, ScanOptions? options = null)
    {
        if (!Start(by, ranges, options))
        {
            return false;
        }
        while (Busy)
        {
            await Task.Delay(20);
        }
        return true;
    }

    private async Task Scan(Running run, CancellationToken stop)
    {
        var gateways = probe.Gateways();
        var oses = Oses();
        var known = Loaded();
        var first = known.LastScan is null;
        var community = known.Community;
        var options = run.Options;
        var identifyFor = options.Deep ? IdentifyDeepFor : IdentifyFor;
        var asking = new ConcurrentBag<Task>();
        using var gate = new SemaphoreSlim(Identify);
        // This server's ARP table, re-read at most once a second. A device that blocks ping and every port still answers ARP, so it is found as the sweep passes.
        var arpGate = new object();
        var arpNow = probe.Arp();
        var arpAt = Environment.TickCount64;
        Dictionary<string, string> Arp()
        {
            lock (arpGate)
            {
                if (Environment.TickCount64 - arpAt > 1000)
                {
                    arpNow = probe.Arp();
                    arpAt = Environment.TickCount64;
                }
                return arpNow;
            }
        }
        // Identify each device as soon as it answers, a few at a time while the ping sweep continues, so it shows on the page right away. A slow one gets identifyFor at most, then is stored with what is known. It never holds up the scan.
        async Task Identify1(NetRange r, IPAddress ip, int? ms, int? ttl)
        {
            await gate.WaitAsync(stop);
            var key = ip.ToString();
            run.Busy[key] = 0;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(identifyFor);
            try
            {
                Keep(r, await Ask(ip, ms, ttl, Arp(), gateways, community, oses, options.Deep, limit.Token).WaitAsync(identifyFor, stop), first);
            }
            catch (Exception e) when (!stop.IsCancellationRequested && e is System.TimeoutException or OperationCanceledException)
            {
                Keep(r, new NetFacts(key, true, ms, ttl, Arp().GetValueOrDefault(key), null, null, [], null, null, gateways.Contains(key), null), first, partial: true);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogDebug(e, "Could not identify {Ip}", ip);
            }
            finally
            {
                run.Busy.TryRemove(key, out _);
                Interlocked.Increment(ref run.Asked);
                gate.Release();
            }
        }
        // One address: its pings, then a knock on a few ports if it blocks ping.
        async Task Ping1(NetRange r, IPAddress ip, SemaphoreSlim room)
        {
            var key = ip.ToString();
            run.Busy[key] = 0;
            (bool Up, int? Ms, int? Ttl) reply = (false, null, null);
            bool? tcp = null;
            try
            {
                for (var n = 0; n < options.Pings && !reply.Up; n++)
                {
                    if (n > 0 && options.Gap > 0)
                    {
                        await Task.Delay(options.Gap, stop);
                    }
                    reply = await probe.Ping(ip, TimeSpan.FromMilliseconds(options.Timeout), stop);
                }
                if (!reply.Up)
                {
                    foreach (var port in Knock)
                    {
                        if ((tcp = await probe.Tcp(ip, port, stop)) is not null)
                        {
                            break;
                        }
                    }
                }
            }
            finally
            {
                run.Busy.TryRemove(key, out _);
                run.Done.AddOrUpdate(r.Id, 1, (_, n) => n + 1);
                room.Release();
            }
            // Started after its ping is done with Busy, so the two never take each other's mark away.
            if ((reply.Up || tcp is not null || Arp().ContainsKey(key)) && run.Up.TryAdd(key, 0))
            {
                Interlocked.Increment(ref run.Found);
                asking.Add(Identify1(r, ip, reply.Ms, reply.Ttl));
            }
        }
        // Addresses start one per Pace with at most AtOnce in flight. A live host answers in milliseconds and a dead address takes seconds, so At is where the sweep really is and the page's beam follows it.
        var pace = probe.Pace;
        foreach (var r in run.Ranges)
        {
            var list = Addresses(r.Cidr) ?? [];
            run.Done[r.Id] = 0;
            run.At[r.Id] = 0;
            var room = new SemaphoreSlim(AtOnce);
            var pings = new List<Task>(list.Count);
            var began = Stopwatch.GetTimestamp();
            for (var i = 0; i < list.Count; i++)
            {
                await room.WaitAsync(stop);
                // Its turn is i paces after the first. A timer wakes late, so a turn that's already due starts at once.
                var wait = (pace * i) - Stopwatch.GetElapsedTime(began);
                if (wait > TimeSpan.FromMilliseconds(4))
                {
                    await Task.Delay(wait, stop);
                }
                run.At[r.Id] = i + 1;
                pings.Add(Ping1(r, list[i], room));
            }
            await Task.WhenAll(pings);
        }
        // Anything that answered ARP only after its own turn (rare): found now.
        var arp = probe.Arp();
        foreach (var r in run.Ranges)
        {
            foreach (var (ip, _) in arp.Where(a => !run.Up.ContainsKey(a.Key) && InRange(a.Key, r.Cidr)))
            {
                if (run.Up.TryAdd(ip, 0))
                {
                    Interlocked.Increment(ref run.Found);
                    asking.Add(Identify1(r, IPAddress.Parse(ip), null, null));
                }
            }
        }
        run.Identifying = true;
        await Task.WhenAll(asking);
        // Whatever didn't answer in these ranges is offline now.
        lock (file.Gate)
        {
            var f = Copy(file.Read());
            foreach (var d in f.Devices.Where(d => run.Ranges.Any(r => r.Cidr == d.Range) && !run.Up.ContainsKey(d.Ip)))
            {
                d.Online = false;
                d.Ping = null;
            }
            f.LastScan = clock.GetUtcNow().UtcDateTime;
            foreach (var r in run.Ranges)
            {
                f.Scanned[r.Cidr] = f.LastScan.Value;
            }
            file.Save(f);
        }
    }

    /// <summary>Asks one address everything: its ports, names, MAC and SNMP, and when deep, its web page, certificate and SSH banner.</summary>
    private async Task<NetFacts> Ask(IPAddress ip, int? ms, int? ttl, Dictionary<string, string> arp, IReadOnlyList<string> gateways, string community, Dictionary<string, string> oses,
        bool deep, CancellationToken stop)
    {
        var ports = new ConcurrentBag<int>();
        await Parallel.ForEachAsync(PortList, new ParallelOptions { MaxDegreeOfParallelism = 12, CancellationToken = stop }, async (p, token) =>
        {
            if (await probe.Tcp(ip, p, token) == true)
            {
                ports.Add(p);
            }
        });
        var dns = await probe.Dns(ip, stop);
        var (nb, nbMac) = await probe.NetBios(ip, stop);
        var windows = ports.Contains(445) || ports.Contains(135);
        var (descr, sysName) = windows ? (null, null) : await probe.Snmp(ip, community, stop);
        var mac = arp.GetValueOrDefault(ip.ToString()) ?? nbMac;
        var name = Short(dns) ?? nb ?? Short(sysName);
        var open = ports.Order().ToList();
        return new NetFacts(ip.ToString(), true, ms, ttl, mac, dns, nb, open, descr, sysName, gateways.Contains(ip.ToString()),
            name is null ? null : oses.GetValueOrDefault(name.ToUpperInvariant()), deep ? await Says(ip, open, stop) : null);
    }

    // The ports a device's web page is read from, secure ones first, and where its certificate is read.
    private static readonly (int Port, bool Tls)[] WebPorts = [(443, true), (5001, true), (80, false), (8080, false), (8000, false), (5000, false)];

    /// <summary>What a device says about itself: its web page (the first web port that answers), its certificate on 443 or 5001, and its SSH banner.</summary>
    private async Task<NetSays> Says(IPAddress ip, List<int> ports, CancellationToken stop)
    {
        string? html = null;
        foreach (var (port, tls) in WebPorts.Where(w => ports.Contains(w.Port)))
        {
            if ((html = await probe.Page(ip, port, tls, stop)) is not null)
            {
                break;
            }
        }
        var certPort = new[] { 443, 5001 }.FirstOrDefault(ports.Contains);
        var certificate = certPort > 0 ? await probe.Certificate(ip, certPort, stop) : null;
        var ssh = ports.Contains(22) ? await probe.Banner(ip, 22, stop) : null;
        return new NetSays(Title(html), html, certificate, ssh);
    }

    /// <summary>A web page's title, tidied: no tags or line breaks, at most 120 characters. Null when it has none.</summary>
    public static string? Title(string? html)
    {
        if (html is null || TitleTag().Match(html) is not { Success: true } m)
        {
            return null;
        }
        var text = WhiteSpace().Replace(WebUtility.HtmlDecode(m.Groups[1].Value), " ").Trim();
        return text.Length == 0 ? null : text[..Math.Min(120, text.Length)];
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"<title[^>]*>(.*?)</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline)]
    private static partial System.Text.RegularExpressions.Regex TitleTag();

    [System.Text.RegularExpressions.GeneratedRegex(@"\s+")]
    private static partial System.Text.RegularExpressions.Regex WhiteSpace();

    // The operating systems Devices knows, by computer name.
    private Dictionary<string, string> Oses()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in clients.All().Where(c => c.Os is not null))
        {
            map[c.Computer.ToUpperInvariant()] = c.Os!;
        }
        return map;
    }

    private static string? Short(string? name) => string.IsNullOrWhiteSpace(name) || IPAddress.TryParse(name, out _) ? null : name.Split('.')[0];

    // Merges a found device into the list: one known by MAC (or address) is updated; a new one is marked New (except on the very first scan) and logged, which alerts can watch. partial: it only answered (identification timed out), so a known device keeps its ports, type and names.
    private void Keep(NetRange r, NetFacts facts, bool first, bool partial = false)
    {
        var at = clock.GetUtcNow().UtcDateTime;
        var (kind, why) = Classify(facts, Vendor(facts.Mac));
        NetDevice? added = null;
        lock (file.Gate)
        {
            var f = Copy(file.Read());
            var d = f.Devices.FirstOrDefault(x => facts.Mac is not null && string.Equals(x.Mac, facts.Mac, StringComparison.OrdinalIgnoreCase))
                ?? f.Devices.FirstOrDefault(x => x.Ip == facts.Ip && (x.Mac is null || facts.Mac is null));
            if (d is null)
            {
                d = new NetDevice { Id = Guid.NewGuid().ToString("N")[..12], First = at, New = !first };
                f.Devices.Add(d);
                added = d;
            }
            d.Ip = facts.Ip;
            d.Mac = facts.Mac ?? d.Mac;
            d.Range = r.Cidr;
            if (partial && added is null)
            {
                d.Ping = facts.Ping;
                d.Ttl = facts.Ttl ?? d.Ttl;
                d.Last = at;
                d.Online = true;
                file.Save(f);
                return;
            }
            var name = Short(facts.Dns) ?? facts.NetBios ?? Short(facts.SnmpName);
            if (name is not null)
            {
                d.Name = name;
                d.NameFrom = Short(facts.Dns) is not null ? "DNS" : facts.NetBios is not null ? "NetBIOS" : "SNMP";
            }
            d.Vendor = Vendor(d.Mac) ?? d.Vendor;
            d.Kind = kind;
            d.Why = why;
            d.Os = facts.Os ?? d.Os;
            d.Ports = facts.Ports;
            d.Ping = facts.Ping;
            d.Ttl = facts.Ttl ?? d.Ttl;
            d.Snmp = facts.SnmpDescr ?? d.Snmp;
            if (facts.Says is { } says)
            {
                d.Page = says.Title;
                d.Certificate = says.Certificate;
                d.Ssh = says.Ssh;
                d.Product = says.Html is null && says.Title is null ? null : KnownSites.Describe(d.Name, null, $"{says.Title} {says.Html}");
            }
            d.Last = at;
            d.Online = true;
            file.Save(f);
        }
        if (added is { New: true })
        {
            log.Record("Network scan", facts.Ip, "network", "network.new", $"{added.Name ?? facts.Ip} ({facts.Ip}) joined the network", "ok",
                string.Join(" · ", new[] { Kinds.GetValueOrDefault(kind), added.Vendor, added.Mac }.Where(x => !string.IsNullOrWhiteSpace(x))));
        }
    }

    /// <summary>Scans a few devices again, now: their ping, ports and names.</summary>
    public async Task Rescan(IReadOnlyCollection<string> ids, CancellationToken stop)
    {
        var f = Loaded();
        var arp = probe.Arp();
        var gateways = probe.Gateways();
        var oses = Oses();
        foreach (var d in f.Devices.Where(d => ids.Contains(d.Id)).ToList())
        {
            var ip = IPAddress.Parse(d.Ip);
            var (up, ms, ttl) = await probe.Ping(ip, TimeSpan.FromMilliseconds(ScanSteps.DefaultTimeout), stop);
            if (!up && await probe.Tcp(ip, 445, stop) is null && await probe.Tcp(ip, 80, stop) is null && !probe.Arp().ContainsKey(d.Ip))
            {
                Answered(new Dictionary<string, int?> { [d.Id] = null });
                continue;
            }
            Keep(new NetRange { Id = d.Range, Cidr = d.Range }, await Ask(ip, ms, ttl, arp, gateways, f.Community, oses, deep: false, stop), first: false);
        }
    }

    /// <summary>Checks that the devices found on these ranges still answer: a ping, then a knock on the ports most devices have open. Never while a scan runs, which does the same.
    /// Returns the printers that answered, so their supplies can be read.</summary>
    public async Task<List<NetDevice>> Check(IReadOnlyCollection<string> cidrs, CancellationToken stop)
    {
        if (Busy || cidrs.Count == 0)
        {
            return [];
        }
        var devices = Loaded().Devices.Where(d => cidrs.Contains(d.Range)).ToList();
        var answers = new ConcurrentDictionary<string, int?>();
        var up = new ConcurrentBag<string>();
        await Parallel.ForEachAsync(devices, new ParallelOptions { MaxDegreeOfParallelism = WatchAtOnce, CancellationToken = stop }, async (d, token) =>
        {
            var ip = IPAddress.Parse(d.Ip);
            var (alive, ms, _) = await probe.Ping(ip, TimeSpan.FromMilliseconds(ScanSteps.DefaultTimeout), token);
            if (!alive)
            {
                foreach (var port in Knock)
                {
                    if (await probe.Tcp(ip, port, token) is not null)
                    {
                        alive = true;
                        break;
                    }
                }
            }
            answers[d.Id] = alive ? ms ?? -1 : null;
            if (alive)
            {
                up.Add(d.Id);
            }
        });
        Answered(answers);
        return [.. devices.Where(d => up.Contains(d.Id) && (d.CustomKind ?? d.Kind) == "printer")];
    }

    // Puts what a check heard on each device: its ping time (-1 when it answered but blocks ping) or null when it did not answer.
    private void Answered(IReadOnlyDictionary<string, int?> answers)
    {
        var at = clock.GetUtcNow().UtcDateTime;
        lock (file.Gate)
        {
            var f = Copy(file.Read());
            foreach (var d in f.Devices.Where(d => answers.ContainsKey(d.Id)))
            {
                var ms = answers[d.Id];
                d.Online = ms is not null;
                d.Ping = ms is >= 0 ? ms : null;
                if (ms is not null)
                {
                    d.Last = at;
                }
            }
            file.Save(f);
        }
    }

    /// <summary>Keeps what a watched printer said about its toner and other supplies.</summary>
    public void Supplies(string id, List<PrinterSupply> supplies)
    {
        lock (file.Gate)
        {
            var f = Copy(file.Read());
            if (f.Devices.FirstOrDefault(d => d.Id == id) is { } d)
            {
                d.Supplies = supplies;
                file.Save(f);
            }
        }
    }

    // --- Identification ---

    private static readonly Lazy<Dictionary<string, string>> Oui = new(() =>
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var s = typeof(NetworkScan).Assembly.GetManifestResourceStream("oui.tsv.gz");
        if (s is null)
        {
            return map;
        }
        using var gz = new GZipStream(s, CompressionMode.Decompress);
        using var reader = new StreamReader(gz, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t');
            if (tab == 6)
            {
                map[line[..6]] = line[7..];
            }
        }
        return map;
    });

    /// <summary>NIC vendor from the MAC's OUI. "private" for a randomised MAC (phones on Wi-Fi).</summary>
    public static string? Vendor(string? mac)
    {
        var hex = new string((mac ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length < 6)
        {
            return null;
        }
        if ((Convert.ToByte(hex[..2], 16) & 0x02) != 0)
        {
            return "Private address";
        }
        return Oui.Value.GetValueOrDefault(hex[..6]);
    }

    private static bool Has(string? text, params string[] words) => text is not null && words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Classifies a device from its answers, with the reason: gateway role, SNMP description, ports, vendor, the OS Devices knows for its name, and ping TTL (128 = Windows; 64 = Linux, macOS, iOS, Android; 255 = network gear).</summary>
    public static (string Kind, string Why) Classify(NetFacts f, string? vendor)
    {
        var p = f.Ports;
        bool Open(params int[] ports) => ports.Any(p.Contains);
        if (f.Gateway)
        {
            return ("router", "It is the default gateway.");
        }
        if (Has(f.SnmpDescr, "printer", "laserjet", "jetdirect", "officejet", "brother", "epson", "canon", "kyocera", "xerox", "ricoh", "lexmark", "konica", "sharp mx") || Open(9100, 631, 515))
        {
            return ("printer", Open(9100, 631, 515) ? "Printing ports 9100, 631 or 515 are open." : "SNMP reports a printer.");
        }
        if (Open(554) || Has(vendor, "hikvision", "dahua", "reolink", "axis comm", "amcrest", "hanwha", "vivotek", "uniview"))
        {
            return ("camera", Open(554) ? "The RTSP video port 554 is open." : $"{vendor} makes cameras.");
        }
        if (Open(902) || Has(f.SnmpDescr, "esxi", "vmware esx"))
        {
            return ("server", "VMware ESXi answers on port 902.");
        }
        if (Has(vendor, "synology", "qnap", "asustor", "western digital", "buffalo") || (Open(5000, 5001) && Open(445)))
        {
            return ("nas", Has(vendor, "synology", "qnap", "asustor", "western digital", "buffalo") ? $"{vendor} makes NAS devices." : "Ports 5000 and 445 are open, as on a NAS.");
        }
        if (Has(f.SnmpDescr, "access point", "uap", "unifi ap", "aironet", "instant on ap", "wap"))
        {
            return ("ap", "SNMP reports a wireless access point.");
        }
        if (Has(f.SnmpDescr, "switch", "cisco ios", "edgeswitch", "unifi switch", "procurve", "aruba", "junos", "routeros", "netgear", "tp-link", "dell networking"))
        {
            return ("switch", "SNMP reports network gear.");
        }
        // Windows: from what Devices knows of it, else its ports and TTL.
        var windowsTtl = f.Ttl is > 64 and <= 128;
        if (f.Os is not null || Open(135, 445, 3389) || windowsTtl)
        {
            if (Has(f.Os, "server") || Open(88, 389, 53) && Open(445))
            {
                return ("server", Has(f.Os, "server") ? $"{f.Os}." : "Domain controller ports 53, 88 and 389 are open.");
            }
            if (f.Os is not null)
            {
                return ("pc", $"{f.Os}.");
            }
            return ("pc", Open(135, 445, 3389) ? "Windows ports 135, 445 or 3389 are open." : "It answers ping with TTL 128, as Windows does.");
        }
        if (Has(vendor, "ubiquiti", "cisco", "aruba", "juniper", "mikrotik", "fortinet", "netgear", "tp-link", "d-link", "zyxel", "meraki", "ruckus", "extreme"))
        {
            return (Has(vendor, "ruckus") ? "ap" : "switch", $"{vendor} makes network gear.");
        }
        if (f.Ttl is > 128)
        {
            return ("switch", "It answers ping with TTL 255, as network gear does.");
        }
        if (Has(vendor, "espressif", "tuya", "shelly", "sonos", "nest", "ring", "ecobee", "philips lighting", "signify", "amazon technologies", "roku", "lifx", "wiz"))
        {
            return ("iot", $"{vendor} makes smart devices.");
        }
        if (Has(vendor, "apple", "samsung", "google", "xiaomi", "oneplus", "huawei", "motorola", "oppo", "vivo", "realme", "nothing technology") || vendor == "Private address")
        {
            return ("phone", vendor == "Private address" ? "It uses a private Wi-Fi address, as phones and tablets do." : $"{vendor} makes phones and tablets, and no computer ports are open.");
        }
        if (Has(vendor, "raspberry"))
        {
            return ("iot", "A Raspberry Pi.");
        }
        return ("unknown", "Nothing it answered says what it is.");
    }

    // --- What the page reads and changes ---

    /// <summary>What the Network page shows: every device, the ranges the turned-on scan jobs and the last Scan now cover (and any a scan running now covers), how a scan is going, and the scan jobs as given.</summary>
    public object View(bool settings, IReadOnlyList<NetRange> covered, object? jobs = null)
    {
        var f = Loaded();
        var run = now;
        // A device is managed when an approved client has its name; the page opens that computer in Devices.
        var managed = clients.All().Where(c => c.Approved is not null).GroupBy(c => c.Computer.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First().Id);
        string? ClientOf(NetDevice d) => (d.Custom ?? d.Name) is { } n ? managed.GetValueOrDefault(n.ToUpperInvariant()) : null;
        var ranges = covered.Concat(f.Chosen is null ? [] : ScanSteps.Ranges(f.Chosen)).Concat(run?.Ranges ?? []).DistinctBy(r => r.Cidr);
        return new
        {
            devices = f.Devices.OrderBy(d => IpOrder(d.Ip)).Select(d =>
            {
                var client = ClientOf(d);
                return new
                {
                    d.Id, d.Ip, d.Mac, name = d.Custom ?? d.Name, reported = d.Name, d.NameFrom, d.Vendor, kind = d.CustomKind ?? d.Kind, detected = d.Kind, d.Why, d.Os, custom = d.Custom is not null || d.CustomKind is not null,
                    d.Ports, d.Ping, d.Ttl, d.Snmp, d.First, d.Last, isNew = d.New, d.Online, d.Range, d.Page, d.Certificate, d.Ssh, d.Product, d.Supplies,
                    client, managed = client is not null,
                };
            }),
            ranges = ranges.Select(r => new
            {
                id = r.Cidr, r.Name, r.Cidr, size = Size(r.Cidr), done = run?.Done.GetValueOrDefault(r.Cidr), at = run?.At.GetValueOrDefault(r.Cidr), last = f.Scanned.TryGetValue(r.Cidr, out var last) ? last : (DateTime?) null,
            }),
            scan = run is null ? null : new
            {
                run.By, run.Started, ranges = run.Ranges.Select(r => r.Cidr), run.Found, asked = run.Asked, run.Identifying, busy = run.Busy.Keys.ToList(), up = run.Up.Keys.ToList(),
            },
            lastScan = f.LastScan,
            chosen = f.Chosen,
            community = settings ? f.Community : null,
            jobs,
        };
    }

    private static uint IpOrder(string ip) => IPAddress.TryParse(ip, out var a) && a.AddressFamily == AddressFamily.InterNetwork ? BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes()) : uint.MaxValue;

    public void Known(IReadOnlyCollection<string> ids)
    {
        lock (file.Gate)
        {
            var f = Copy(file.Read());
            f.Devices.Where(d => ids.Contains(d.Id)).ToList().ForEach(d => d.New = false);
            file.Save(f);
        }
    }

    /// <summary>A name and type of our own for a device, over what it reported; empty puts back what was detected.</summary>
    public NetDevice? Edit(string id, NetEditForm form)
    {
        if (form.Kind is { Length: > 0 } k && !Kinds.ContainsKey(k))
        {
            throw new ToolProblem("Pick a type from the list.");
        }
        lock (file.Gate)
        {
            var f = Copy(file.Read());
            var d = f.Devices.FirstOrDefault(x => x.Id == id);
            if (d is null)
            {
                return null;
            }
            d.Custom = string.IsNullOrWhiteSpace(form.Name) || form.Name.Trim() == d.Name ? null : form.Name.Trim()[..Math.Min(64, form.Name.Trim().Length)];
            d.CustomKind = string.IsNullOrWhiteSpace(form.Kind) || form.Kind == d.Kind ? null : form.Kind;
            file.Save(f);
            return d;
        }
    }

    public void Forget(IReadOnlyCollection<string> ids)
    {
        lock (file.Gate)
        {
            var f = Copy(file.Read());
            f.Devices.RemoveAll(d => ids.Contains(d.Id));
            file.Save(f);
        }
    }

    /// <summary>What Scan now scanned last, or null.</summary>
    public ScanStep? Chosen => Loaded().Chosen;

    public void Choose(ScanStep scan)
    {
        lock (file.Gate)
        {
            var f = Copy(Loaded());
            f.Chosen = scan;
            file.Save(f);
        }
    }

    /// <summary>Resets to never scanned: every discovered device goes, with hand-set names and types, and the next scan marks nothing new. Scan jobs and the community stay. Null while a scan runs; otherwise how many were removed.</summary>
    public int? Reset()
    {
        lock (gate)
        {
            if (now is not null)
            {
                return null;
            }
            lock (file.Gate)
            {
                var f = Copy(Loaded());
                var removed = f.Devices.Count;
                f.Devices.Clear();
                f.LastScan = null;
                f.Chosen = null;
                f.Scanned.Clear();
                file.Save(f);
                return removed;
            }
        }
    }

    /// <summary>Saves the SNMP community devices are asked with. Empty puts back public.</summary>
    public void SetCommunity(string? community)
    {
        lock (file.Gate)
        {
            var f = Copy(Loaded());
            f.Community = string.IsNullOrWhiteSpace(community) ? "public" : community.Trim()[..Math.Min(64, community.Trim().Length)];
            file.Save(f);
        }
    }
}

/// <summary>The network as Windows reaches it: ping, TCP connects, the ARP table, DNS, NetBIOS, SNMP, and a device's web page, certificate and SSH banner.</summary>
public sealed class WindowsNetProbe : INetProbe
{
    private const int MostPage = 65536; // read of a web page, enough for its title and what it is
    private static readonly TimeSpan Ask = TimeSpan.FromSeconds(3); // the longest a page, certificate or banner is waited for

    public async Task<(bool Alive, int? Ms, int? Ttl)> Ping(IPAddress ip, TimeSpan wait, CancellationToken stop)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(ip, wait, cancellationToken: stop);
            return reply.Status == IPStatus.Success ? (true, (int) reply.RoundtripTime, reply.Options?.Ttl) : (false, null, null);
        }
        catch (PingException)
        {
            return (false, null, null);
        }
    }

    // A device's own page is read whatever its certificate: most are self-signed. Nothing is sent but the request.
    private static readonly HttpClient Web = new(new SocketsHttpHandler
    {
        SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
        ConnectTimeout = Ask,
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 3,
        UseCookies = false,
    }) { Timeout = Ask };

    public async Task<string?> Page(IPAddress ip, int port, bool tls, CancellationToken stop)
    {
        try
        {
            using var response = await Web.GetAsync($"{(tls ? "https" : "http")}://{ip}:{port}/", HttpCompletionOption.ResponseHeadersRead, stop);
            await using var body = await response.Content.ReadAsStreamAsync(stop);
            var buffer = new byte[MostPage];
            var read = 0;
            while (read < buffer.Length && await body.ReadAsync(buffer.AsMemory(read), stop) is var n and > 0)
            {
                read += n;
            }
            return Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException && !stop.IsCancellationRequested)
        {
            return null;
        }
    }

    public async Task<string?> Certificate(IPAddress ip, int port, CancellationToken stop)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wait.CancelAfter(Ask);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(ip, port, wait.Token);
            System.Security.Cryptography.X509Certificates.X509Certificate2? seen = null;
            await using var ssl = new System.Net.Security.SslStream(tcp.GetStream(), false, (_, cert, _, _) =>
            {
                seen = cert is null ? null : new System.Security.Cryptography.X509Certificates.X509Certificate2(cert);
                return true;
            });
            await ssl.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions { TargetHost = ip.ToString() }, wait.Token);
            using var cert = seen;
            if (cert is null)
            {
                return null;
            }
            var to = cert.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);
            var from = cert.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, true);
            var self = string.Equals(cert.Subject, cert.Issuer, StringComparison.OrdinalIgnoreCase) ? "self-signed" : $"from {from}";
            return $"For {to}, {self}, until {cert.NotAfter:MMM d, yyyy}";
        }
        catch (Exception e) when (e is SocketException or IOException or System.Security.Authentication.AuthenticationException || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            return null;
        }
    }

    public async Task<string?> Banner(IPAddress ip, int port, CancellationToken stop)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wait.CancelAfter(Ask);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(ip, port, wait.Token);
            var buffer = new byte[256];
            var read = await tcp.GetStream().ReadAsync(buffer, wait.Token);
            var line = Encoding.ASCII.GetString(buffer, 0, read).Split('\n')[0].Trim();
            return line.Length == 0 ? null : line;
        }
        catch (Exception e) when (e is SocketException or IOException || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            return null;
        }
    }

    public async Task<bool?> Tcp(IPAddress ip, int port, CancellationToken stop)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wait.CancelAfter(400);
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(ip, port, wait.Token);
            return true;
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return false; // something is there: it said no
        }
        catch (Exception e) when (e is SocketException || (e is OperationCanceledException && !stop.IsCancellationRequested))
        {
            return null;
        }
    }

    public Dictionary<string, string> Arp() => OperatingSystem.IsWindows() ? ArpTable() : [];

    [SupportedOSPlatform("windows")]
    private static Dictionary<string, string> ArpTable()
    {
        var size = 0;
        _ = GetIpNetTable(IntPtr.Zero, ref size, false);
        if (size <= 0)
        {
            return [];
        }
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetIpNetTable(buffer, ref size, false) != 0)
            {
                return [];
            }
            var bytes = new byte[size];
            Marshal.Copy(buffer, bytes, 0, size);
            return ArpRows(bytes);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Parses MIB_IPNETTABLE: a count, then 24-byte rows (index, MAC length, 8 bytes of MAC, address, type). Returns dynamic and static rows with a real MAC.</summary>
    public static Dictionary<string, string> ArpRows(byte[] bytes)
    {
        var map = new Dictionary<string, string>();
        if (bytes.Length < 4)
        {
            return map;
        }
        var n = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        for (var i = 0; i < n && 4 + (i + 1) * 24 <= bytes.Length; i++)
        {
            var row = bytes.AsSpan(4 + i * 24, 24);
            var len = BinaryPrimitives.ReadInt32LittleEndian(row[4..]);
            var type = BinaryPrimitives.ReadInt32LittleEndian(row[20..]);
            var mac = row.Slice(8, Math.Min(6, Math.Max(0, len)));
            if (len != 6 || type is not (3 or 4) || mac.ToArray().All(b => b == 0) || mac.ToArray().All(b => b == 0xFF) || (mac[0] & 1) != 0)
            {
                continue;
            }
            var ip = new IPAddress(row.Slice(16, 4));
            map[ip.ToString()] = string.Join(':', mac.ToArray().Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
        }
        return map;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetIpNetTable(IntPtr table, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order);

    public async Task<string?> Dns(IPAddress ip, CancellationToken stop)
    {
        var look = System.Net.Dns.GetHostEntryAsync(ip.ToString(), stop);
        try
        {
            await Task.WhenAny(look, Task.Delay(1500, stop));
        }
        catch (OperationCanceledException)
        {
            // Stopped: no name.
        }
        if (look.IsCompletedSuccessfully)
        {
            return look.Result.HostName;
        }
        _ = look.ContinueWith(t => _ = t.Exception, TaskScheduler.Default); // no name for it; a late failure isn't left unobserved
        return null;
    }

    public async Task<(string? Name, string? Mac)> NetBios(IPAddress ip, CancellationToken stop)
    {
        using var udp = new UdpClient();
        try
        {
            await udp.SendAsync(NbStat, new IPEndPoint(ip, 137), stop);
            var got = udp.ReceiveAsync(stop).AsTask();
            await Task.WhenAny(got, Task.Delay(900, stop));
            if (got.IsCompletedSuccessfully)
            {
                return NbStatAnswer(got.Result.Buffer);
            }
            _ = got.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            return (null, null);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException)
        {
            return (null, null);
        }
    }

    /// <summary>A NetBIOS node status request for "*", the question nbtstat -A asks.</summary>
    public static readonly byte[] NbStat = Build();

    private static byte[] Build()
    {
        var b = new byte[50];
        b[0] = 0x52;
        b[1] = 0x4C; // transaction id
        b[5] = 1; // one question
        b[12] = 0x20;
        b[13] = (byte) 'C';
        b[14] = (byte) 'K';
        for (var i = 15; i < 45; i++)
        {
            b[i] = (byte) 'A';
        }
        b[47] = 0x21; // NBSTAT
        b[49] = 0x01; // IN
        return b;
    }

    /// <summary>The computer's name (the first unique name of type 00) and the MAC the answer ends with.</summary>
    public static (string? Name, string? Mac) NbStatAnswer(byte[] r)
    {
        if (r.Length < 57)
        {
            return (null, null);
        }
        var count = r[56];
        string? name = null;
        for (var i = 0; i < count && 57 + (i + 1) * 18 <= r.Length; i++)
        {
            var at = 57 + i * 18;
            var suffix = r[at + 15];
            var group = (r[at + 16] & 0x80) != 0;
            if (suffix == 0 && !group)
            {
                name = Encoding.ASCII.GetString(r, at, 15).Trim();
                break;
            }
        }
        var macAt = 57 + count * 18;
        string? mac = r.Length >= macAt + 6 && r.AsSpan(macAt, 6).ToArray().Any(b => b != 0)
            ? string.Join(':', r.AsSpan(macAt, 6).ToArray().Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture))) : null;
        return (string.IsNullOrWhiteSpace(name) ? null : name, mac);
    }

    public Task<(string? Descr, string? Name)> Snmp(IPAddress ip, string community, CancellationToken stop) => Task.Run<(string?, string?)>(() =>
    {
        try
        {
            var reply = Messenger.Get(VersionCode.V2, new IPEndPoint(ip, 161), new OctetString(community),
                [new Variable(new ObjectIdentifier("1.3.6.1.2.1.1.1.0")), new Variable(new ObjectIdentifier("1.3.6.1.2.1.1.5.0"))], 700);
            string? Text(int i) => i < reply.Count && reply[i].Data is OctetString s && s.ToString().Trim() is { Length: > 0 } t ? t[..Math.Min(200, t.Length)] : null;
            return (Text(0), Text(1));
        }
        catch (Exception e) when (e is Lextm.SharpSnmpLib.Messaging.TimeoutException or SocketException or SnmpException or ErrorException)
        {
            return (null, null);
        }
    }, stop);

    public IReadOnlyList<string> Gateways() => [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
        .SelectMany(n => n.GetIPProperties().GatewayAddresses).Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork).Select(g => g.Address.ToString()).Distinct()];

    // Words in a network adapter's name or description that make it a VPN connection.
    private static readonly string[] VpnWords = ["vpn", "wireguard", "anyconnect", "fortinet", "forticlient", "globalprotect", "pangp", "openvpn", "tap-windows", "zerotier", "tailscale",
        "wintun", "pulse secure", "juniper", "sonicwall", "check point", "nordlynx", "cloudflare warp"];

    /// <summary>The IPv4 networks this server is on, as ranges: a network bigger than /22 becomes the /24 around this server. A VPN connection is marked, so it is never chosen by itself.</summary>
    public IReadOnlyList<LocalNet> LocalNetworks()
    {
        var list = new List<LocalNet>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
            var vpn = n.NetworkInterfaceType is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel
                || VpnWords.Any(w => n.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || n.Description.Contains(w, StringComparison.OrdinalIgnoreCase));
            foreach (var u in n.GetIPProperties().UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !u.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal)))
            {
                var bits = Math.Max(u.PrefixLength, 22) is var b && u.PrefixLength < 22 ? 24 : b;
                if (NetworkScan.Normal($"{u.Address}/{bits}") is not { } cidr || list.Any(x => x.Cidr == cidr))
                {
                    continue;
                }
                var others = list.Count(x => !x.Vpn);
                var name = vpn ? n.Name : others == 0 ? "This network" : $"Network {others + 1}";
                var from = $"{(vpn ? "VPN connection" : n.Name)} on {Environment.MachineName}, address {u.Address}";
                list.Add(new LocalNet(cidr, name, from, vpn));
            }
        }
        return list;
    }
}
