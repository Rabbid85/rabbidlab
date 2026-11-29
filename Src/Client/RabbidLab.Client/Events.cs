using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>
/// The event log tool in Devices, as SYSTEM: the newest events of the System, Application and Security logs that are of
/// the levels and from the hours asked for. Only a read. In the Security log an audit failure counts as a warning and an
/// audit success as information.
/// </summary>
internal static class Events
{
    private const int Most = 300;
    private const int MostText = 2000;
    private const long AuditFailure = 0x10000000000000;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private static readonly string[] Logs = { "System", "Application", "Security" };
    private static readonly string[] Names = { "", "Critical", "Error", "Warning", "Information" };

    public static bool Is(AccountOrder order) => order.Action == AccountOrder.Events;

    /// <summary>Space has the logs, Name the levels (1 critical, 2 error, 3 warning, 4 information) and Query the hours back.</summary>
    public static AccountAnswer Do(AccountOrder order)
    {
        var logs = Logs.Where(l => (order.Space ?? "").Split(',').Contains(l, StringComparer.OrdinalIgnoreCase)).ToList();
        var levels = (order.Name ?? "").Split(',').Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n is >= 1 and <= 4).Distinct().ToList();
        if (!int.TryParse(order.Query, NumberStyles.None, CultureInfo.InvariantCulture, out var hours) || hours is < 1 or > 24 * 30 || logs.Count == 0 || levels.Count == 0)
        {
            return AccountAnswer.Failed(order.Id, "Select a log, a level and a time.");
        }
        var watch = Stopwatch.StartNew();
        var found = new List<(DateTime At, List<string> Row)>();
        var more = false;
        var problems = new List<string>();
        foreach (var log in logs)
        {
            if (Asked(log, levels, hours) is not { } path)
            {
                continue;
            }
            try
            {
                using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, path) { ReverseDirection = true });
                var taken = 0;
                while (true)
                {
                    using var e = reader.ReadEvent();
                    if (e is null)
                    {
                        break;
                    }
                    if (taken++ >= Most || watch.Elapsed > Limit)
                    {
                        more = true;
                        break;
                    }
                    var at = (e.TimeCreated ?? DateTime.Now).ToUniversalTime();
                    found.Add((at, new List<string> { log, Level(log, e), at.ToString("o", CultureInfo.InvariantCulture), Source(e.ProviderName), e.Id.ToString(CultureInfo.InvariantCulture), Text(e) }));
                }
            }
            catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or InvalidOperationException)
            {
                problems.Add($"The {log} log could not be read: {e.Message.Trim().TrimEnd('.')}.");
            }
        }
        var newest = found.OrderByDescending(f => f.At).ToList();
        return new AccountAnswer
        {
            Ok = true, Columns = new List<string> { "log", "level", "at", "source", "id", "text" }, Rows = newest.Take(Most).Select(f => f.Row).ToList(), More = more || newest.Count > Most,
            Warning = problems.Count == 0 ? null : string.Join(" ", problems),
        };
    }

    // What to ask one log for, or null when none of the levels are in it.
    private static string? Asked(string log, List<int> levels, int hours)
    {
        var since = $"TimeCreated[timediff(@SystemTime) <= {hours * 3600000L}]";
        if (log == "Security")
        {
            // Audit successes are information, audit failures warnings; it has nothing else.
            return levels.Contains(4) ? $"*[System[{since}]]" : levels.Contains(3) ? $"*[System[band(Keywords,{AuditFailure}) and {since}]]" : null;
        }
        var wanted = string.Join(" or ", levels.SelectMany(l => l == 4 ? new[] { "Level=4", "Level=0" } : new[] { $"Level={l}" }));
        return $"*[System[({wanted}) and {since}]]";
    }

    private static string Level(string log, EventRecord e)
    {
        if (log == "Security")
        {
            return ((e.Keywords ?? 0) & AuditFailure) != 0 ? Names[3] : Names[4];
        }
        var level = e.Level ?? 4;
        return level is >= 1 and <= 3 ? Names[level] : Names[4];
    }

    private static string Source(string? provider) =>
        provider is null ? "" : provider.StartsWith("Microsoft-Windows-", StringComparison.OrdinalIgnoreCase) ? provider.Substring(18) : provider;

    // What Windows says about it; when the program that wrote it left no words for it, what it carries.
    private static string Text(EventRecord e)
    {
        string? text = null;
        try
        {
            text = e.FormatDescription();
        }
        catch (Exception x) when (x is EventLogException or InvalidOperationException or UnauthorizedAccessException)
        {
            // No message file for it on this computer.
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            try
            {
                text = string.Join(" ", e.Properties.Select(p => Convert.ToString(p.Value, CultureInfo.InvariantCulture)).Where(v => !string.IsNullOrWhiteSpace(v)));
            }
            catch (Exception x) when (x is EventLogException or InvalidOperationException)
            {
                text = "";
            }
        }
        text = string.Join(" ", (text ?? "").Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l.Length > 0));
        return text.Length > MostText ? text.Substring(0, MostText) + "…" : text;
    }
}
