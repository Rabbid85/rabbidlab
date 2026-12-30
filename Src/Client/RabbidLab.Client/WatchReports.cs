using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>tells the server what was seen, and keeps it until the server has it</summary>
internal static class WatchReports
{
    private const int MostWaiting = 200;
    private const int MostRemembered = 2000;
    private const int LongestCommand = 600;

    private static readonly TimeSpan BetweenTries = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SameAgain = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestRequest = TimeSpan.FromSeconds(40);

    private static readonly List<SeenReport> Waiting = new();
    private static readonly Dictionary<string, DateTime> LastTold = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim HasNew = new(0);

    private static string WaitingFile => Folder.Kept("watch-seen.json");

    /// <summary>what the server hadn't got yet when the service stopped</summary>
    public static void Load()
    {
        lock (Waiting)
        {
            Waiting.AddRange(JsonFile.TryRead<List<SeenReport>>(WaitingFile) ?? new List<SeenReport>());
        }
    }

    /// <summary>the same thing again within a minute isn't told</summary>
    public static void Add(SeenReport report)
    {
        report.Path = Sendable(report.Path);
        report.User = Sendable(report.User);
        report.Source = Sendable(report.Source);
        lock (Waiting)
        {
            var now = DateTime.UtcNow;
            if (WasJustTold($"{report.Program}|{report.How}|{report.Path}", now))
            {
                return;
            }

            report.At = now.ToString("o", CultureInfo.InvariantCulture);
            if (Waiting.Count >= MostWaiting)
            {
                Waiting.RemoveAt(0);
            }

            Waiting.Add(report);
            Save();
            if (HasNew.CurrentCount == 0)
            {
                HasNew.Release();
            }
        }
    }

    /// <summary>as much of it as the server gets. An allowed command is compared with this too</summary>
    public static string? ShortCommand(string? command) =>
        Sendable(command?.Length > LongestCommand ? command.Substring(0, LongestCommand) : command);

    /// <summary>runs with the service, and tries again every minute while the server is away</summary>
    public static async Task Send(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await HasNew.WaitAsync(Next().Count > 0 ? BetweenTries : Timeout.InfiniteTimeSpan, stop).ConfigureAwait(false);
                await SendWaiting(Next(), stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or IdentityUnreadableException)
            {
                // the server is away, they wait
            }
            catch (Exception e)
            {
                Problems.Note("watch", $"Could not tell the server about a watched program: {e.Message}");
            }
        }
    }

    private static bool WasJustTold(string what, DateTime now)
    {
        if (LastTold.TryGetValue(what, out var last) && now - last < SameAgain)
        {
            return true;
        }

        if (LastTold.Count > MostRemembered)
        {
            LastTold.Clear();
        }

        LastTold[what] = now;
        return false;
    }

    private static List<SeenReport> Next()
    {
        lock (Waiting)
        {
            return Waiting.ToList();
        }
    }

    private static async Task SendWaiting(List<SeenReport> reports, CancellationToken stop)
    {
        if (reports.Count == 0)
        {
            return;
        }

        var settings = Settings.Read();
        var identity = Identity.Load();
        if (settings.Server is null || identity is null || identity.Server != settings.Server)
        {
            return;
        }

        using var server = new ServerApi(settings.Server, settings.Fingerprint, LongestRequest);
        foreach (var report in reports)
        {
            var (code, _) = await server.Post<Nothing>("api/clients/seen", report, identity.Key, stop).ConfigureAwait(false);

            // one it can't read never gets better, and would hold up all the others
            if (code is not (HttpStatusCode.OK or HttpStatusCode.BadRequest))
            {
                return;
            }

            lock (Waiting)
            {
                Waiting.Remove(report);
                Save();
            }
        }
    }

    // when it can't be written they're still in memory
    private static void Save() => JsonFile.TryWrite(WaitingFile, Waiting);

    // half of a letter that takes two is no valid JSON, Windows allows it in names
    private static string? Sendable(string? text) => text is null ? null : Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));
}
