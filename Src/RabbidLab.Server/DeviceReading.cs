namespace RabbidLab.Server;

/// <summary>what a device has, as far as it told us. Sizes are bytes, states are ok, warn or bad</summary>
public sealed record DeviceReading
{
    private const int MostOnPage = 8;

    /// <summary>such as VMware ESXi 8.0.3 or TrueNAS 25.10</summary>
    public string? Os { get; init; }
    public string? Model { get; init; }

    /// <summary>seconds since it started</summary>
    public double? Up { get; init; }

    /// <summary>serial numbers, service tag and UUID, to find the iDRAC that belongs to it</summary>
    public List<string> Serials { get; init; } = [];

    /// <summary>Pools, Volumes, Datastores or Drives</summary>
    public string? StoresName { get; init; }
    public List<StoreReading> Stores { get; init; } = [];
    public MemoryReading? Memory { get; init; }

    /// <summary>percent in use</summary>
    public double? Cpu { get; init; }
    public int? Cores { get; init; }
    public List<DiskReading> Disks { get; init; } = [];
    public List<RunningReading> Vms { get; init; } = [];
    public List<RunningReading> Apps { get; init; } = [];
    public HardwareReading? Hardware { get; init; }

    /// <summary>bits per second, down and up</summary>
    public TrafficReading? Internet { get; init; }

    /// <summary>Cluster or Network, with a few lines under it</summary>
    public string? FactsName { get; init; }
    public List<Fact> Facts { get; init; } = [];
    public List<ScheduleReading> Snapshots { get; init; } = [];
    public List<ScheduleReading> Replication { get; init; } = [];

    /// <summary>the hosts of a vCenter, so they don't need a sign-in of their own</summary>
    public List<HostReading> Hosts { get; init; } = [];

    /// <summary>how many there are, the page itself only gets the biggest ones</summary>
    public RunningCount? VmCount { get; init; }
    public RunningCount? AppCount { get; init; }

    /// <summary>small enough to send for every sensor</summary>
    public DeviceReading ForPage() => this with
    {
        Vms = Biggest(Vms),
        Apps = Biggest(Apps),
        VmCount = RunningCount.Of(Vms),
        AppCount = RunningCount.Of(Apps),
        Snapshots = [],
        Replication = [],
        Hosts = [],
    };

    private static List<RunningReading> Biggest(List<RunningReading> all) =>
    [
        .. all.OrderByDescending(item => item.On).ThenByDescending(item => item.Memory ?? 0).Take(MostOnPage),
    ];
}

public sealed record Fact(string Name, string Value);

/// <summary>a pool, a volume, a datastore or a drive</summary>
public sealed record StoreReading(string Name, double Size, double Used)
{
    public string State { get; init; } = "ok";

    /// <summary>in the device's own words when it isn't fine, such as Degraded</summary>
    public string? Problem { get; init; }

    /// <summary>such as RAIDZ2 or NFS</summary>
    public string? Layout { get; init; }
    public DateTime? Scrubbed { get; init; }

    /// <summary>getting full, going by the limit of its sensor</summary>
    public string Full { get; init; } = "ok";

    public StoreReading WithLimit(int warnFree)
    {
        var free = Size > 0 ? 100 * (Size - Used) / Size : 100;
        if (free < warnFree / 2.0)
        {
            return this with { Full = "bad" };
        }
        return free < warnFree ? this with { Full = "warn" } : this;
    }
}

/// <summary>Cache is given back when something needs it, so it isn't in Parts</summary>
public sealed record MemoryReading(double Total, List<MemoryPart> Parts, double Cache = 0)
{
    private const int TooFull = 90;

    /// <summary>it only told us the percent, so Total is 100</summary>
    public bool IsPercent { get; init; }

    public double Percent => Total > 0 ? Math.Round(100 * Parts.Sum(part => part.Size) / Total) : 0;

    public ProbePart AsPart() =>
        new("memory", "Memory", $"{Percent:0} % used", Percent >= TooFull ? "warn" : "ok");
}

public sealed record MemoryPart(string Name, double Size);

public sealed record DiskReading(string Name)
{
    public string State { get; init; } = "ok";
    public string? Problem { get; init; }
    public double? Celsius { get; init; }
    public double? Size { get; init; }
    public string? Model { get; init; }
    public string? Serial { get; init; }

    /// <summary>pool or volume it's in</summary>
    public string? Store { get; init; }
}

/// <summary>a VM or an app</summary>
public sealed record RunningReading(string Name, bool On, double? Memory = null, double? Cpu = null);

public sealed record RunningCount(int On, int All)
{
    public static RunningCount? Of(List<RunningReading> all) =>
        all.Count == 0 ? null : new RunningCount(all.Count(item => item.On), all.Count);
}

public sealed record HardwareReading
{
    public double? Watts { get; init; }
    public double? Inlet { get; init; }
    public OkCount? Fans { get; init; }
    public OkCount? Supplies { get; init; }
}

public sealed record OkCount(int Ok, int All)
{
    public string State { get; init; } = "ok";
}

public sealed record TrafficReading(double Down, double Up);

/// <summary>a snapshot or replication task</summary>
public sealed record ScheduleReading(string Name)
{
    public string? To { get; init; }
    public DateTime? Last { get; init; }
    public string? Result { get; init; }
    public string State { get; init; } = "ok";
    public string? Kept { get; init; }
}

/// <summary>Addresses starts with its name in vCenter</summary>
public sealed record HostReading(List<string> Addresses, DeviceReading Reading)
{
    public string Name => Addresses[0];
}
