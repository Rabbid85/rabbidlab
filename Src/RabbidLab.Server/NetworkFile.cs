namespace RabbidLab.Server;

/// <summary>a range of addresses to scan</summary>
public sealed class NetRange
{
    // only old files have one, a range goes by its CIDR now
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Cidr { get; set; } = "";
}

/// <summary>a device that answered, and what we make of it</summary>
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

    /// <summary>the CIDR it was found on</summary>
    public string Range { get; set; } = "";

    /// <summary>its web page's title, this and the next three only when the scan asks</summary>
    public string? Page { get; set; }
    public string? Certificate { get; set; }
    public string? Ssh { get; set; }
    public string? Product { get; set; }

    /// <summary>toner and the rest, for a printer we watch</summary>
    public List<PrinterSupply>? Supplies { get; set; }
}

/// <summary>network.json</summary>
public sealed class NetworkFile
{
    public string Community { get; set; } = "public";
    public List<NetDevice> Devices { get; set; } = [];
    public DateTime? LastScan { get; set; }

    /// <summary>when each CIDR was last scanned to the end</summary>
    public Dictionary<string, DateTime> Scanned { get; set; } = [];

    /// <summary>only old files have these</summary>
    public List<NetRange>? Ranges { get; set; }

    /// <summary>what Scan now scanned last, offered again next time</summary>
    public ScanStep? Chosen { get; set; }
}
