using System.Diagnostics.Eventing.Reader;
using System.Runtime.Versioning;
using System.Security;

namespace RabbidLab.Server;

/// <summary>the PrintService log. It's off by default, someone has to turn it on over there</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPrintLog : IPrintLog
{
    private const string Log = "Microsoft-Windows-PrintService/Operational";

    public IReadOnlyList<string> Read(string host, (string Username, string Password) login, string query, int most)
    {
        try
        {
            using var password = ToSecure(login.Password);
            using var session = SignIn(host, login.Username, password);
            using var config = new EventLogConfiguration(Log, session);
            if (!config.IsEnabled)
            {
                throw new PrintLogProblem(
                    $"The PrintService Operational log is turned off on {host}. On the print server, run: wevtutil sl {Log} /e:true");
            }
            return ReadEvents(session, query, most);
        }
        catch (UnauthorizedAccessException)
        {
            throw new PrintLogProblem($"Access denied. Add {login.Username} to the Event Log Readers group on {host}.");
        }
        catch (EventLogException e)
        {
            throw new PrintLogProblem($"Could not read the print history on {host}: {e.Message.Trim()}");
        }
    }

    private static List<string> ReadEvents(EventLogSession session, string query, int most)
    {
        var events = new List<string>();
        using var reader = new EventLogReader(new EventLogQuery(Log, PathType.LogName, query) { Session = session });
        while (events.Count < most && reader.ReadEvent(TimeSpan.FromSeconds(30)) is { } record)
        {
            using (record)
            {
                events.Add(record.ToXml());
            }
        }
        return events;
    }

    private static EventLogSession SignIn(string host, string username, SecureString password)
    {
        var slash = username.IndexOf('\\');
        var domain = slash > 0 ? username[..slash] : null;
        return new EventLogSession(host, domain, username[(slash + 1)..], password, SessionAuthentication.Default);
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
