namespace RabbidLab.Server;

/// <summary>checks a scan, tidies it for saving and puts it in words</summary>
public static class ScanSteps
{
    public const int DefaultTimeout = 1000;

    /// <summary>the group ranges typed in are listed under</summary>
    public const string TypedGroup = "Added by hand";

    private const int MostTargets = 128;
    private const int MostAddresses = 65536; // sixteen /20s
    private const int LongestName = 64;

    /// <summary>null when it can be saved</summary>
    public static string? Problem(ScanStep? scan)
    {
        if (scan?.Targets is not { Count: > 0 } targets)
        {
            return "Choose the ranges each Scan the network step scans.";
        }
        if (targets.Count > MostTargets)
        {
            return $"A scan can take up to {MostTargets} ranges.";
        }
        foreach (var cidr in targets.Select(target => target?.Cidr))
        {
            if (Cidr.Normal(cidr) is null)
            {
                return $"{cidr} is not a range Rabbid Lab can scan. Enter IPv4 ranges from /20 to /30, such as 10.10.1.0/24.";
            }
        }
        if (Kept(scan).Targets.Sum(target => Cidr.Size(target.Cidr)) > MostAddresses)
        {
            return $"A scan can ping up to {MostAddresses:N0} addresses. Split the ranges between two jobs.";
        }
        if (scan.Timeout is < 100 or > 10000 || scan.Pings is < 1 or > 5 || scan.Gap is < 0 or > 5000)
        {
            return "Ping settings: a timeout from 100 to 10,000 ms, 1 to 5 pings, and a delay from 0 to 5,000 ms.";
        }
        return null;
    }

    /// <summary>the way it's saved, each range once</summary>
    public static ScanStep Kept(ScanStep scan) => new()
    {
        Targets = [.. scan.Targets.Select(Kept).OfType<ScanTarget>().DistinctBy(target => target.Cidr)],
        Timeout = scan.Timeout,
        Pings = scan.Pings,
        Gap = scan.Gap,
        Watch = scan.Watch,
        Deep = scan.Deep,
    };

    private static ScanTarget? Kept(ScanTarget target)
    {
        if (Cidr.Normal(target.Cidr) is not { } cidr)
        {
            return null;
        }
        return new ScanTarget
        {
            Cidr = cidr,
            Name = PlainText.Line(target.Name, LongestName) ?? cidr,
            Site = PlainText.Line(target.Site, LongestName),
        };
    }

    /// <summary>what it covers in a few words, such as HQ-ATL and BR-CHI</summary>
    public static string Label(IReadOnlyList<ScanTarget> targets)
    {
        if (targets.Count == 0)
        {
            return "the network";
        }
        if (targets.Count == 1 && targets[0].Site is null)
        {
            return targets[0].Cidr;
        }

        var sites = targets.Select(target => target.Site ?? "added ranges").Distinct().ToList();
        return sites.Count < 4 ? PlainText.Listed(sites) : $"{sites[0]}, {sites[1]} and {sites.Count - 2} more sites";
    }

    public static List<NetRange> Ranges(ScanStep scan) =>
        [.. scan.Targets.Select(target => new NetRange { Name = target.Name, Cidr = target.Cidr })];

    public static ScanOptions Options(ScanStep scan) => new(scan.Timeout, scan.Pings, scan.Gap, scan.Deep);

    /// <summary>the Scan steps in these jobs</summary>
    public static IEnumerable<ScanStep> Of(IEnumerable<Job> jobs) =>
        jobs.SelectMany(job => job.Steps).Where(step => step.Kind == Jobs.Scan).Select(step => step.Scan).OfType<ScanStep>();

    /// <summary>every range these jobs scan, once</summary>
    public static List<NetRange> Covered(IEnumerable<Job> jobs) => [.. Of(jobs).SelectMany(Ranges).DistinctBy(range => range.Cidr)];
}
