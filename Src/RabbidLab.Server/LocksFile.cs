namespace RabbidLab.Server;

/// <summary>signin-locks.json</summary>
public sealed class LocksFile
{
    /// <summary>names and browsers are hashed with this one, it's encrypted itself</summary>
    public string? Secret { get; set; }

    public List<LockEntry> Names { get; set; } = [];

    public List<KnownBrowser> Browsers { get; set; } = [];
}

/// <summary>the wrong passwords of one name</summary>
public sealed class LockEntry
{
    /// <summary>the name's key, or a hash of it when that's no account here</summary>
    public string Id { get; set; } = "";

    /// <summary>empty when it's no account here, it may be somebody's password</summary>
    public string Name { get; set; } = "";

    public int Wrong { get; set; }

    /// <summary>when the last wrong one came</summary>
    public DateTime Last { get; set; }

    public string? From { get; set; }

    /// <summary>no try before this</summary>
    public DateTime? Wait { get; set; }

    /// <summary>since when, null while it isn't</summary>
    public DateTime? Locked { get; set; }

    /// <summary>tries to unlock it with the right code and a wrong password</summary>
    public int Unlocks { get; set; }
}

/// <summary>a browser that signed in as this account before, Id is a hash of what's in its cookie</summary>
public sealed class KnownBrowser
{
    public string Id { get; set; } = "";

    /// <summary>the account's key</summary>
    public string Key { get; set; } = "";

    public DateTime At { get; set; }
}
