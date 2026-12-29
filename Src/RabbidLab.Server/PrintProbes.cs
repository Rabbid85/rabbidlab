namespace RabbidLab.Server;

/// <summary>a document in a queue. State is one word, ready to show</summary>
public sealed record PrintJob(
    int Id,
    string Document,
    string? Owner,
    string? Computer,
    string State,
    int Pages,
    int Printed,
    DateTime? Submitted,
    int Position);

/// <summary>a queue on a print server. We read it as this server and change it as the service account</summary>
public interface IPrintQueueProbe
{
    (List<PrintJob> Jobs, string? Problem) Read(string share);

    /// <summary>pause, resume, restart or cancel. null for every job that worked, or why it didn't</summary>
    Dictionary<int, string?> ChangeJobs(string share, IReadOnlyList<int> ids, string action, (string Username, string Password) login);

    /// <summary>pause, resume or purge, that one cancels every job. The answer is why not</summary>
    string? ChangePrinter(string share, string action, (string Username, string Password) login);
}

/// <summary>a print server's own log of what it printed</summary>
public interface IPrintLog
{
    /// <summary>the events as XML, oldest first. Throws PrintLogProblem</summary>
    IReadOnlyList<string> Read(string host, (string Username, string Password) login, string query, int most);
}

public sealed class PrintLogProblem(string message) : Exception(message);

public sealed class NoPrintQueueProbe : IPrintQueueProbe
{
    private const string NotHere = "Print queues can only be read when Rabbid Lab runs on Windows.";

    public (List<PrintJob> Jobs, string? Problem) Read(string share) => ([], NotHere);

    public Dictionary<int, string?> ChangeJobs(
        string share, IReadOnlyList<int> ids, string action, (string Username, string Password) login) =>
        ids.ToDictionary(id => id, _ => (string?) NotHere);

    public string? ChangePrinter(string share, string action, (string Username, string Password) login) => NotHere;
}

public sealed class NoPrintLog : IPrintLog
{
    public IReadOnlyList<string> Read(string host, (string Username, string Password) login, string query, int most) =>
        throw new PrintLogProblem("Print history can only be read when Rabbid Lab runs on Windows.");
}
