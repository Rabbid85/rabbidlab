namespace RabbidLab.Server;

/// <summary>one range a scan pings</summary>
public sealed class ScanTarget
{
    public string Cidr { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>the group it was picked from, null when typed in</summary>
    public string? Site { get; set; }
}

/// <summary>what a scan covers and how, in a job's step or from Scan now</summary>
public sealed class ScanStep
{
    public List<ScanTarget> Targets { get; set; } = [];

    /// <summary>ms each ping waits</summary>
    public int Timeout { get; set; } = ScanSteps.DefaultTimeout;

    /// <summary>tries before an address counts as empty</summary>
    public int Pings { get; set; } = 1;

    /// <summary>ms between two tries</summary>
    public int Gap { get; set; }

    /// <summary>check what it finds every 15 minutes between runs</summary>
    public bool Watch { get; set; }

    /// <summary>ask for the web page, certificate and SSH banner too</summary>
    public bool Deep { get; set; }
}
