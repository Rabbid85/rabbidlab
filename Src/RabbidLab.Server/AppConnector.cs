namespace RabbidLab.Server;

/// <summary>an app refused something or could not be reached, in words for the page</summary>
public sealed class AppProblem(string message) : Exception(message)
{
    /// <summary>whether this went wrong on the way to an app. anything else is a bug of ours</summary>
    public static bool IsFault(Exception problem) =>
        problem is AppProblem or HttpRequestException or OperationCanceledException or IOException;

    public static string Reason(Exception problem, string app) =>
        problem is OperationCanceledException ? $"{app} did not answer in time." : problem.Message;
}

/// <summary>a box in the connect window. Secret ones are kept encrypted and never go back to a browser</summary>
public sealed record ConnectorField(string Key, string Label, string Hint = "", bool Secret = false, bool Long = false);

/// <summary>how to reach an app, with its secret decrypted for this one call</summary>
public sealed record AppLink(IReadOnlyDictionary<string, string> Settings, string? Secret)
{
    public string this[string key] => Settings.GetValueOrDefault(key)?.Trim() ?? "";
}

public sealed record AppSnapshot(List<AppAccount> Accounts, List<AppGroup> Groups);

/// <summary>what an app gets to know when we make someone an account</summary>
public sealed record AppPerson(string Username, string Name, string Email, string First, string Last);

/// <summary>one kind of app we can connect to, each in a file of its own</summary>
public interface IAppConnector
{
    string Kind { get; }
    string Name { get; }
    string About { get; }

    /// <summary>what it calls an account: user, operator, login</summary>
    string Account { get; }

    /// <summary>group or role</summary>
    string Group { get; }
    IReadOnlyList<ConnectorField> Fields { get; }
    bool CanCreate { get; }

    /// <summary>why these settings can't work, or null</summary>
    string? Bad(AppLink link);

    Task<AppSnapshot> Read(AppLink link, CancellationToken stop);

    /// <summary>gives back the id of the new account</summary>
    Task<string> Create(AppLink link, AppPerson who, CancellationToken stop);

    Task AddMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop);

    Task RemoveMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop);

    Task Disable(AppLink link, AppAccount account, CancellationToken stop);
}
