namespace RabbidLab.Server;

/// <summary>ad-audit-state.json, how far each domain controller's log was read</summary>
public sealed class AuditStateFile
{
    public Dictionary<string, AuditDcState> Dcs { get; set; } = [];
}

/// <summary>Last is a record number, Checked is when we last looked whether the log was cleared</summary>
public sealed class AuditDcState
{
    public const string Read = "read";
    public const string Waiting = "waiting";

    public long Last { get; set; }
    public DateTime? LastAt { get; set; }
    public DateTime? FirstRead { get; set; }
    public DateTime? LastRead { get; set; }
    public DateTime? Checked { get; set; }
    public string State { get; set; } = Waiting;
    public string? Problem { get; set; }
    public int Fails { get; set; }
    public DateTime? NextTry { get; set; }
}
