namespace RabbidLab.Server;

/// <summary>one line on the Domain health page</summary>
public sealed record AdSetting
{
    public required string Key { get; init; }

    public string Area { get; init; } = "";

    public required string Name { get; init; }

    public required string Now { get; init; }

    public string Recommended { get; init; } = "";

    /// <summary>good, warn, bad, info, or unknown when it can't be read</summary>
    public required string Tone { get; init; }

    public required string About { get; init; }

    /// <summary>number or switch when it can be changed here</summary>
    public string? Edit { get; init; }

    /// <summary>1 or 0 for a switch</summary>
    public long? Value { get; init; }

    public int? Min { get; init; }

    public int? Max { get; init; }

    public string? Unit { get; init; }

    /// <summary>where to change it when it isn't here</summary>
    public string? How { get; init; }

    /// <summary>50 at most</summary>
    public List<AdMember>? Found { get; init; }

    public string? Fix { get; init; }

    /// <summary>whose check it is, PingCastle and so on</summary>
    public string? Source { get; init; }

    /// <summary>the fix the page has a button for</summary>
    public string? Act { get; init; }
}

/// <summary>the admin who changes it, only used for that one change</summary>
public sealed record DomainSettingForm(string? Value, string? Username, string? Password);
