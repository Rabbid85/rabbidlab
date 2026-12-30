namespace RabbidLab.Server;

/// <summary>mfa.json</summary>
public sealed class MfaFile
{
    public List<MfaEntry> People { get; set; } = [];
    public List<MfaReset> Resets { get; set; } = [];
}

/// <summary>somebody's authenticator app, Used is the last code so it can't be used twice</summary>
public sealed class MfaEntry : IAccountEntry
{
    public string Source { get; set; } = "";
    public string Username { get; set; } = "";
    public string Secret { get; set; } = "";
    public DateTime Since { get; set; }
    public long Used { get; set; }
}

/// <summary>their app was taken off, the next one needs the code this is the hash of</summary>
public sealed class MfaReset : IAccountEntry
{
    public string Source { get; set; } = "";
    public string Username { get; set; } = "";
    public string Hash { get; set; } = "";
    public DateTime Until { get; set; }
}
