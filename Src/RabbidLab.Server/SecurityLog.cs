using System.Diagnostics.Eventing.Reader;
using System.Runtime.Versioning;
using System.Security;

namespace RabbidLab.Server;

/// <summary>Query is XPath, Most is how many events to stop at</summary>
public sealed record LogQuestion(string Host, string Query, int Most);

public interface ISecurityLog
{
    /// <summary>events as XML, oldest first</summary>
    Task<IReadOnlyList<string>> Read(AuditLogin login, LogQuestion question, CancellationToken stop);
}

/// <summary>State is denied, unreachable, error or unsupported</summary>
public sealed class SecurityLogProblem(string state, string message) : Exception(message)
{
    public string State { get; } = state;
}

[SupportedOSPlatform("windows")]
public sealed class WindowsSecurityLog : ISecurityLog
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    public Task<IReadOnlyList<string>> Read(AuditLogin login, LogQuestion question, CancellationToken stop) =>
        Task.Run(() => ReadNow(login, question, stop), stop);

    private static IReadOnlyList<string> ReadNow(AuditLogin login, LogQuestion question, CancellationToken stop)
    {
        var dc = SyncWhy.Short(question.Host);
        try
        {
            return ReadEvents(login, question, stop);
        }
        catch (UnauthorizedAccessException)
        {
            throw new SecurityLogProblem("denied", $"Access denied. {login.User} cannot read the Security log on {dc}.");
        }
        catch (EventLogException e) when (e.Message.Contains("RPC", StringComparison.OrdinalIgnoreCase))
        {
            throw new SecurityLogProblem(
                "unreachable",
                $"{dc} could not be reached. Check that it is online and that the firewall allows remote event log management.");
        }
        catch (EventLogException e)
        {
            throw new SecurityLogProblem("error", $"The Security log on {dc} could not be read: {e.Message.Trim().TrimEnd('.')}.");
        }
    }

    private static List<string> ReadEvents(AuditLogin login, LogQuestion question, CancellationToken stop)
    {
        using var password = ToSecure(login.Password);
        using var session = new EventLogSession(
            question.Host,
            login.Domain,
            login.User,
            password,
            SessionAuthentication.Default);
        var query = new EventLogQuery("Security", PathType.LogName, question.Query) { Session = session };
        using var reader = new EventLogReader(query);

        var events = new List<string>();
        while (events.Count < question.Most && !stop.IsCancellationRequested)
        {
            using var entry = reader.ReadEvent(LongestWait);
            if (entry is null)
            {
                break;
            }

            events.Add(entry.ToXml());
        }

        return events;
    }

    private static SecureString ToSecure(string password)
    {
        var secure = new SecureString();
        foreach (var letter in password)
        {
            secure.AppendChar(letter);
        }

        return secure;
    }
}

/// <summary>for Docker and Linux, there's no event log there</summary>
public sealed class NoSecurityLog : ISecurityLog
{
    public Task<IReadOnlyList<string>> Read(AuditLogin login, LogQuestion question, CancellationToken stop) =>
        throw new SecurityLogProblem("unsupported", $"Security logs are read only when {Product.Title} runs on Windows.");
}
