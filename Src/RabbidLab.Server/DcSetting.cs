namespace RabbidLab.Server;

/// <summary>a security setting we check on every computer, and the policy that fixes it</summary>
public sealed record DcSetting
{
    public required string Key { get; init; }
    public required string Name { get; init; }

    /// <summary>High, Medium or Low</summary>
    public required string Severity { get; init; }
    public required string Recommended { get; init; }
    public required string ReadFrom { get; init; }

    /// <summary>empty when it depends on the kind of computer</summary>
    public string Gpo { get; init; } = "";
    public required string Path { get; init; }
    public required string Policy { get; init; }
    public required string SetTo { get; init; }
    public required string About { get; init; }

    /// <summary>dc, server and pc</summary>
    public required IReadOnlyList<string> Kinds { get; init; }
}

/// <summary>Ok is null when it couldn't be read. Why is denied, unreachable, registry, client or error, the page groups them by it</summary>
public sealed record DcValue(string Value, bool? Ok, string? Problem = null, string? Why = null)
{
    public static DcValue Unread(string? problem, string? why) => new("Could not be read", null, problem, why);
}

/// <summary>what one computer said last. Kind is dc, server or pc</summary>
public sealed class DcReading
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "dc";
    public string? Site { get; set; }
    public DateTime At { get; set; }
    public Dictionary<string, DcValue> Values { get; set; } = [];
}

public sealed class DcReadingsFile
{
    public List<DcReading> Dcs { get; set; } = [];
}
