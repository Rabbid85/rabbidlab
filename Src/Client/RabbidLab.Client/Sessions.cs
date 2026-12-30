using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>one sign-in or sign-out, for api/clients/session</summary>
[DataContract]
internal sealed class SessionReport
{
    /// <summary>in or out</summary>
    [DataMember(Name = "what")]
    public string What { get; set; } = "";

    [DataMember(Name = "user")]
    public string User { get; set; } = "";

    /// <summary>ISO 8601</summary>
    [DataMember(Name = "at")]
    public string At { get; set; } = "";
}

/// <summary>tells the server when somebody signs in or out. Locking, unlocking and switching users don't count</summary>
internal static class Sessions
{
    private const int MostWaiting = 50;

    // older servers don't know what to do with these
    private static readonly Version FirstServer = new(1, 1, 507);

    // Windows can't say who it was anymore once they signed out
    private static readonly Dictionary<int, string> SignedIn = new();
    private static readonly List<SessionReport> Waiting = new();
    private static int sending;

    /// <summary>the service starts: whoever is here already signed in before, so nobody is told</summary>
    public static void Start()
    {
        lock (SignedIn)
        {
            foreach (var session in Machine.Sessions())
            {
                if (Machine.UserOf(session) is { } user)
                {
                    SignedIn[session] = user;
                }
            }
        }
    }

    public static void Changed(SessionChangeReason reason, int session)
    {
        if (ReportOf(reason, session) is not { } report)
        {
            return;
        }

        if (!Version.TryParse(Status.Read()?.ServerVersion, out var server) || server < FirstServer)
        {
            return;
        }

        lock (Waiting)
        {
            if (Waiting.Count >= MostWaiting)
            {
                Waiting.RemoveAt(0);
            }

            Waiting.Add(report);
        }

        _ = Send(CancellationToken.None);
    }

    private static SessionReport? ReportOf(SessionChangeReason reason, int session)
    {
        lock (SignedIn)
        {
            if (reason == SessionChangeReason.SessionLogon && Machine.UserOf(session) is { } user)
            {
                SignedIn[session] = user;
                return NewReport("in", user);
            }

            if (reason == SessionChangeReason.SessionLogoff && SignedIn.TryGetValue(session, out var gone))
            {
                SignedIn.Remove(session);
                return NewReport("out", gone);
            }
        }

        return null;
    }

    private static SessionReport NewReport(string what, string user) => new()
    {
        What = what,
        User = user,
        At = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
    };

    /// <summary>right when it happens, and after each check-in for what couldn't go then</summary>
    public static async Task Send(CancellationToken stop)
    {
        if (Interlocked.Exchange(ref sending, 1) == 1)
        {
            // that one picks up what was just added
            return;
        }

        try
        {
            if (Next() is null)
            {
                return;
            }

            var settings = Settings.Read();
            var identity = Identity.Load();
            if (settings.Server is null || identity is null || identity.Server != settings.Server)
            {
                return;
            }

            await SendWaiting(settings, identity, stop).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or IdentityUnreadableException)
        {
            // they go after the next check-in
        }
        finally
        {
            Interlocked.Exchange(ref sending, 0);
        }
    }

    private static async Task SendWaiting(Settings settings, Identity identity, CancellationToken stop)
    {
        using var api = new ServerApi(settings.Server!, settings.Fingerprint, TimeSpan.FromSeconds(20));
        while (Next() is { } report)
        {
            var (code, _) = await api.Post<Nothing>("api/clients/session", report, identity.Key, stop).ConfigureAwait(false);
            if (code is not (HttpStatusCode.OK or HttpStatusCode.BadRequest))
            {
                return;
            }

            lock (Waiting)
            {
                Waiting.Remove(report);
            }
        }
    }

    // the oldest one, null when nothing waits
    private static SessionReport? Next()
    {
        lock (Waiting)
        {
            Waiting.RemoveAll(report => IsOld(report.At));
            return Waiting.FirstOrDefault();
        }
    }

    private static bool IsOld(string at) =>
        DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
        && DateTime.UtcNow - time.ToUniversalTime() > TimeSpan.FromDays(1);
}
