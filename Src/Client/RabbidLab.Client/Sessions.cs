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

/// <summary>A sign-in or a sign-out, as the server takes it (api/clients/session).</summary>
[DataContract]
internal sealed class SessionReport
{
    [DataMember(Name = "what")] public string What { get; set; } = "";
    [DataMember(Name = "user")] public string User { get; set; } = "";
    [DataMember(Name = "at")] public string At { get; set; } = "";
}

/// <summary>
/// Tells the server the moment someone signs in to this computer or out of it, at the screen or over Remote Desktop.
/// Windows tells the service (a session change); who it was is asked of Windows at sign-in and remembered for the
/// sign-out, when Windows no longer says. Locking, unlocking and switching between people already signed in are neither.
/// What can't be sent waits, a day at most, and goes with the next check-in.
/// </summary>
internal static class Sessions
{
    /// <summary>The first server that takes them.</summary>
    private static readonly Version Since = new(1, 1, 507);
    private static readonly Dictionary<int, string> Known = new(); // session -> who is signed in to it
    private static readonly List<SessionReport> Waiting = new();
    private static int sending;

    /// <summary>As the service starts: who is signed in already. They signed in before, so nothing is told.</summary>
    public static void Start()
    {
        lock (Known)
        {
            foreach (var session in Machine.Sessions())
            {
                if (Machine.UserOf(session) is { } user)
                {
                    Known[session] = user;
                }
            }
        }
    }

    /// <summary>Windows says a session changed.</summary>
    public static void Changed(SessionChangeReason reason, int session)
    {
        string? user = null;
        var what = "";
        lock (Known)
        {
            if (reason == SessionChangeReason.SessionLogon)
            {
                user = Machine.UserOf(session);
                if (user is not null)
                {
                    Known[session] = user;
                    what = "in";
                }
            }
            else if (reason == SessionChangeReason.SessionLogoff && Known.TryGetValue(session, out user))
            {
                Known.Remove(session);
                what = "out";
            }
        }
        // Only a server that takes them is told; an older one would be asked the same thing for a day.
        if (user is null || what.Length == 0 || !System.Version.TryParse(Status.Read()?.ServerVersion, out var server) || server < Since)
        {
            return;
        }
        lock (Waiting)
        {
            if (Waiting.Count >= 50)
            {
                Waiting.RemoveAt(0);
            }
            Waiting.Add(new SessionReport { What = what, User = user, At = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) });
        }
        _ = Send(CancellationToken.None);
    }

    /// <summary>Sends what waits: at once when it happens, and again after each check-in for what could not go.</summary>
    public static async Task Send(CancellationToken stop)
    {
        if (Interlocked.Exchange(ref sending, 1) == 1)
        {
            return;
        }
        try
        {
            List<SessionReport> batch;
            lock (Waiting)
            {
                Waiting.RemoveAll(r => DateTime.TryParse(r.At, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) && DateTime.UtcNow - at.ToUniversalTime() > TimeSpan.FromDays(1));
                batch = Waiting.ToList();
            }
            var settings = Settings.Read();
            var me = Identity.Load();
            if (batch.Count == 0 || settings.Server is null || me is null || me.Server != settings.Server)
            {
                return;
            }
            using var api = new ServerApi(settings.Server, settings.Fingerprint, TimeSpan.FromSeconds(20));
            foreach (var report in batch)
            {
                var (code, _) = await api.Post<Nothing>("api/clients/session", report, me.Key, stop).ConfigureAwait(false);
                if (code is not (HttpStatusCode.OK or HttpStatusCode.BadRequest))
                {
                    return; // not this server's computer just now: tried again after the next check-in
                }
                lock (Waiting)
                {
                    Waiting.Remove(report);
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or IdentityUnreadableException)
        {
            // The server is away: sent after the next check-in that reaches it.
        }
        finally
        {
            Interlocked.Exchange(ref sending, 0);
        }
    }
}
