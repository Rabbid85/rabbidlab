namespace RabbidLab.Server;

/// <summary>risk-notice.json</summary>
public sealed class RiskNoticeFile
{
    public List<RiskNoticeEntry> People { get; set; } = [];
}

/// <summary>somebody accepted the notice, Wording says which text it was</summary>
public sealed class RiskNoticeEntry : IAccountEntry
{
    public string Source { get; set; } = "";
    public string Username { get; set; } = "";
    public string Wording { get; set; } = "";
    public string Version { get; set; } = "";
    public DateTime At { get; set; }

    /// <summary>a fingerprint per section, so the next text can show what changed. Empty in old files</summary>
    public List<string> Sections { get; set; } = [];
}
