namespace RabbidLab.Server;

/// <summary>a domain controller, read-only ones too</summary>
public sealed record SyncDc(string Name, string Host, string? Site, bool ReadOnly);

/// <summary>one change in AD, On is where it was made and Places says how far it got on each DC</summary>
public sealed record SyncChange(
    string Id,
    string Kind,
    string Name,
    string? Sub,
    string What,
    IReadOnlyList<string> Details,
    string? On,
    DateTime At,
    Dictionary<string, string> Places);

/// <summary>Unreadable is the DC's name and why, More when there was too much to show</summary>
public sealed record SyncScan(IReadOnlyList<SyncChange> Changes, IReadOnlyDictionary<string, string> Unreadable, bool More);

/// <summary>what AD counts up on every change, the higher version wins</summary>
public interface ISyncVersion
{
    int Version { get; }
    DateTime At { get; }
}

/// <summary>an attribute's version and where it was last changed, Dsa is that DC's NTDS Settings</summary>
public sealed record AttrMeta(string Name, int Version, DateTime At, string? Dsa) : ISyncVersion;

/// <summary>the same for one value of a list, a group member mostly</summary>
public sealed record ValueMeta(string Name, string Value, int Version, DateTime At, bool Deleted, string? Dsa) : ISyncVersion
{
    public string Key => $"{Name}|{Value}";
}

/// <summary>an object as one DC has it</summary>
public sealed record SyncSeen(IReadOnlyDictionary<string, AttrMeta> Attrs, IReadOnlyDictionary<string, ValueMeta> Values, LdapRow Row);
