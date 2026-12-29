namespace RabbidLab.Server;

/// <summary>Groups holds only the ones we asked about</summary>
public sealed record DirectoryUser(
    string Username,
    string Name,
    IReadOnlyList<string> Groups,
    long? PasswordSet = null);

/// <summary>how an account looks right now</summary>
public sealed record DirectoryAccount(
    bool Found,
    bool Enabled,
    long? PasswordSet,
    IReadOnlyList<string> Groups);

/// <summary>Kind is group or user</summary>
public sealed record DirectoryEntry(string Kind, string Name, string? Display, string? Description);

/// <summary>More means there were more than we send</summary>
public sealed record DirectoryList(List<DirectoryEntry> Entries, bool More);

/// <summary>Short is CONTOSO for contoso.com, null when the domain won't say</summary>
public sealed record DomainName(string Name, string? Short);

/// <summary>AD is unreachable or doesn't want to talk to us</summary>
public sealed class DirectoryProblem(string message) : Exception(message);

/// <summary>AD for signing in, these don't need the service account</summary>
public interface IDirectory
{
    /// <summary>null for a wrong password. Groups in groups count, and so does the primary group</summary>
    Task<DirectoryUser?> SignIn(
        string domain,
        string host,
        IReadOnlyCollection<string> groups,
        string username,
        string password,
        CancellationToken stop);

    /// <summary>only groups while nothing is typed, null when the domain won't answer</summary>
    Task<DirectoryList?> Search(string domain, string host, string? search, CancellationToken stop);

    /// <summary>this one first, then its forest and the domains it trusts</summary>
    Task<IReadOnlyList<DomainName>> Domains(string domain, CancellationToken stop);

    /// <summary>for somebody already signed in, null when the domain won't answer</summary>
    Task<DirectoryAccount?> Recheck(
        string domain,
        string host,
        string username,
        IReadOnlyCollection<string> groups,
        CancellationToken stop);

    /// <summary>0 never locks anybody out, null when the domain won't answer</summary>
    Task<int?> LockoutThreshold(string domain, CancellationToken stop);

    /// <summary>finds who a company sign-in is, by is sid, email or account. Null when it's nobody, two people or a disabled account</summary>
    Task<DirectoryUser?> Match(
        string domain,
        string host,
        string by,
        string value,
        IReadOnlyCollection<string> groups,
        CancellationToken stop);
}
