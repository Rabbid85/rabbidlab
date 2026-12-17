namespace RabbidLab.Server;

/// <summary>One range a Scan step pings: its CIDR, what it is called, and the site it is listed under (This server, an Active Directory site, or none when it was typed in).</summary>
public sealed class ScanTarget
{
    public string Cidr { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Site { get; set; }
}

/// <summary>What a Scan step scans and how: its ranges, the ping settings, and whether the devices it finds are watched between runs and asked what they are.</summary>
public sealed class ScanStep
{
    public List<ScanTarget> Targets { get; set; } = [];

    /// <summary>How long each ping waits for an answer, in milliseconds.</summary>
    public int Timeout { get; set; } = ScanSteps.DefaultTimeout;

    /// <summary>How many pings an address gets before it counts as not answering.</summary>
    public int Pings { get; set; } = 1;

    /// <summary>The wait between one ping to an address and the next, in milliseconds.</summary>
    public int Gap { get; set; }

    /// <summary>Whether the devices it finds are checked every 15 minutes between runs.</summary>
    public bool Watch { get; set; }

    /// <summary>Whether devices are asked for their web page, certificate and SSH banner.</summary>
    public bool Deep { get; set; }
}

/// <summary>Scan steps: what makes one valid, how one is kept, and what it scans in words.</summary>
public static class ScanSteps
{
    public const int DefaultTimeout = 1000;
    public const int MostTargets = 128;
    public const int MostAddresses = 65536; // sixteen /20s
    public const string Typed = "added ranges"; // how ranges typed in are named in a label
    public const string TypedGroup = "Added by hand"; // and the group they are listed under

    /// <summary>Why a Scan step can't be saved, or null when it can.</summary>
    public static string? Problem(ScanStep? scan)
    {
        if (scan is null || scan.Targets.Count == 0)
        {
            return "Choose the ranges each Scan the network step scans.";
        }
        if (scan.Targets.Count > MostTargets)
        {
            return $"A scan can take up to {MostTargets} ranges.";
        }
        if (scan.Targets.FirstOrDefault(t => NetworkScan.Normal(t.Cidr) is null) is { } bad)
        {
            return $"{bad.Cidr} is not a range Rabbid Lab can scan. Enter IPv4 ranges from /20 to /30, such as 10.10.1.0/24.";
        }
        if (Kept(scan).Targets.Sum(t => NetworkScan.Size(t.Cidr)) > MostAddresses)
        {
            return $"A scan can ping up to {MostAddresses:N0} addresses. Split the ranges between two jobs.";
        }
        if (scan.Timeout is < 100 or > 10000 || scan.Pings is < 1 or > 5 || scan.Gap is < 0 or > 5000)
        {
            return "Ping settings: a timeout from 100 to 10,000 ms, 1 to 5 pings, and a delay from 0 to 5,000 ms.";
        }
        return null;
    }

    /// <summary>A Scan step as it is kept: each range written the usual way and listed once, names cut to size.</summary>
    public static ScanStep Kept(ScanStep scan) => new()
    {
        Targets = [.. scan.Targets.Select(t => (Cidr: NetworkScan.Normal(t.Cidr), t)).Where(x => x.Cidr is not null).DistinctBy(x => x.Cidr)
            .Select(x => new ScanTarget { Cidr = x.Cidr!, Name = Cut(x.t.Name) ?? x.Cidr!, Site = Cut(x.t.Site) })],
        Timeout = scan.Timeout,
        Pings = scan.Pings,
        Gap = scan.Gap,
        Watch = scan.Watch,
        Deep = scan.Deep,
    };

    private static string? Cut(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim()[..Math.Min(64, text.Trim().Length)];

    /// <summary>What a scan covers in a few words: This server, HQ-ATL and BR-CHI, or a typed range on its own.</summary>
    public static string Label(IReadOnlyList<ScanTarget> targets)
    {
        if (targets.Count == 1 && targets[0].Site is null)
        {
            return targets[0].Cidr;
        }
        var sites = targets.Select(t => t.Site ?? Typed).Distinct().ToList();
        return sites.Count switch
        {
            0 => "the network",
            1 => sites[0],
            2 => $"{sites[0]} and {sites[1]}",
            3 => $"{sites[0]}, {sites[1]} and {sites[2]}",
            _ => $"{sites[0]}, {sites[1]} and {sites.Count - 2} more sites",
        };
    }

    /// <summary>The ranges a scan pings, as NetworkScan takes them.</summary>
    public static List<NetRange> Ranges(ScanStep scan) => [.. scan.Targets.Select(t => new NetRange { Id = t.Cidr, Name = t.Name, Cidr = t.Cidr })];

    public static ScanOptions Options(ScanStep scan) => new(scan.Timeout, scan.Pings, scan.Gap, scan.Deep);

    /// <summary>The Scan steps of the jobs given.</summary>
    public static IEnumerable<ScanStep> Of(IEnumerable<Job> jobs) => jobs.SelectMany(j => j.Steps).Where(s => s.Kind == Jobs.Scan && s.Scan is not null).Select(s => s.Scan!);

    /// <summary>Every range the jobs given scan, each once, for the Network page's strips.</summary>
    public static List<NetRange> Covered(IEnumerable<Job> jobs) => [.. Of(jobs).SelectMany(Ranges).DistinctBy(r => r.Cidr)];
}
