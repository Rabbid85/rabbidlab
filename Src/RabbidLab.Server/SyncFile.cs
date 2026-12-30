namespace RabbidLab.Server;

/// <summary>a change that got copied somewhere, or didn't</summary>
public sealed class SyncEvent
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Change { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Sub { get; set; }
    public string What { get; set; } = "";
    public List<string> Details { get; set; } = [];

    /// <summary>ok, bad or notyet</summary>
    public string S { get; set; } = SyncCompare.Ok;

    /// <summary>went to Microsoft 365, not to a DC</summary>
    public bool M { get; set; }
    public string? Why { get; set; }
}

/// <summary>how the last sync with Microsoft 365 went</summary>
public sealed class SyncEntraFile
{
    public string? Server { get; set; }
    public DateTime? At { get; set; }
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public DateTime? Next { get; set; }
    public int? Sent { get; set; }
    public bool Full { get; set; }
}

/// <summary>what sync.json holds</summary>
public sealed class SyncFile
{
    /// <summary>when every DC last had everything</summary>
    public DateTime? Clean { get; set; }
    public DateTime? Last { get; set; }
    public SyncEntraFile? Entra { get; set; }
    public List<SyncEvent> Feed { get; set; } = [];

    /// <summary>what Microsoft 365 got, by id|time, notyet when some DC didn't have it then</summary>
    public Dictionary<string, string> Sent { get; set; } = [];
}
