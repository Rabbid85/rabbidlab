namespace RabbidLab.Server;

/// <summary>who to sign in to the domain controllers as, and which ones there are</summary>
public sealed record AuditLogin(string Domain, string User, string Password, IReadOnlyList<SyncDc> Dcs);

/// <summary>what the audit needs from AD</summary>
public interface IAuditDirectory
{
    /// <summary>changes made by this one were made by somebody in Rabbid Lab</summary>
    string? ServiceAccount { get; }

    /// <summary>null in read-only mode, there's no password for the logs then</summary>
    Task<AuditLogin?> AuditLogin(CancellationToken stop);

    /// <summary>display names by username</summary>
    Task<Dictionary<string, string>> DisplayNames(IReadOnlyCollection<string> usernames, CancellationToken stop);
}
