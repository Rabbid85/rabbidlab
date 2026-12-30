using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>the Event log tool: the newest events of the System, Application and Security logs. It only reads</summary>
internal static class Events
{
    private const int Most = 300;
    private const int LongestText = 2000;
    private const int LongestTime = 24 * 30;
    private const int Warning = 3;
    private const int Information = 4;
    private const long AuditFailure = 0x10000000000000;
    private const string SecurityLog = "Security";
    private const string SourcePrefix = "Microsoft-Windows-";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);
    private static readonly string[] Logs = { "System", "Application", SecurityLog };
    private static readonly string[] LevelNames = { "", "Critical", "Error", "Warning", "Information" };

    public static bool Is(AccountOrder order) => order.Action == AccountOrder.Events;

    /// <summary>Space has the logs, Name the levels (1 critical to 4 information) and Query the hours to go back</summary>
    public static AccountAnswer Do(AccountOrder order)
    {
        var askedLogs = (order.Space ?? "").Split(',');
        var logs = Logs.Where(log => askedLogs.Contains(log, StringComparer.OrdinalIgnoreCase)).ToList();
        var levels = (order.Name ?? "").Split(',').Select(Number).Where(level => level is >= 1 and <= Information).Distinct().ToList();
        var hours = Number(order.Query);
        if (hours is < 1 or > LongestTime || logs.Count == 0 || levels.Count == 0)
        {
            return AccountAnswer.Failed(order.Id, "Select a log, a level and a time.");
        }

        var found = new List<FoundEvent>();
        var problems = new List<string>();
        var hasMore = false;
        var watch = Stopwatch.StartNew();
        foreach (var log in logs)
        {
            if (Query(log, levels, hours) is not { } query)
            {
                continue;
            }

            try
            {
                hasMore |= Read(log, query, watch, found);
            }
            catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or InvalidOperationException)
            {
                problems.Add($"The {log} log could not be read: {Errors.MessageOf(e)}.");
            }
        }

        return new AccountAnswer
        {
            Ok = true,
            Columns = new List<string> { "log", "level", "at", "source", "id", "text" },
            Rows = found.OrderByDescending(one => one.At).Take(Most).Select(one => one.Row).ToList(),
            More = hasMore || found.Count > Most,
            Warning = problems.Count == 0 ? null : string.Join(" ", problems),
        };
    }

    private static int Number(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    // true when there are more than it took
    private static bool Read(string log, string query, Stopwatch watch, List<FoundEvent> found)
    {
        using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query) { ReverseDirection = true });
        for (var taken = 0; ; taken++)
        {
            using var record = reader.ReadEvent();
            if (record is null)
            {
                return false;
            }

            if (taken >= Most || watch.Elapsed > Limit)
            {
                return true;
            }

            var at = (record.TimeCreated ?? DateTime.Now).ToUniversalTime();
            var row = new List<string>
            {
                log,
                Level(log, record),
                at.ToString("o", CultureInfo.InvariantCulture),
                Source(record.ProviderName),
                record.Id.ToString(CultureInfo.InvariantCulture),
                Text(record),
            };
            found.Add(new FoundEvent(at, row));
        }
    }

    // null when none of the levels are in that log
    private static string? Query(string log, List<int> levels, int hours)
    {
        var since = $"TimeCreated[timediff(@SystemTime) <= {hours * 3600000L}]";
        if (log != SecurityLog)
        {
            // plenty of programs write information as level 0
            var wanted = levels.Select(level => level == Information ? "Level=4 or Level=0" : $"Level={level}");
            return $"*[System[({string.Join(" or ", wanted)}) and {since}]]";
        }

        // Security has no levels, only audits: a success counts as information, a failure as a warning
        if (levels.Contains(Information))
        {
            return $"*[System[{since}]]";
        }

        return levels.Contains(Warning) ? $"*[System[band(Keywords,{AuditFailure}) and {since}]]" : null;
    }

    private static string Level(string log, EventRecord record)
    {
        if (log == SecurityLog)
        {
            var isFailure = ((record.Keywords ?? 0) & AuditFailure) != 0;
            return LevelNames[isFailure ? Warning : Information];
        }

        return record.Level is >= 1 and <= Warning ? LevelNames[record.Level.Value] : LevelNames[Information];
    }

    private static string Source(string? provider)
    {
        if (provider is null)
        {
            return "";
        }

        return provider.StartsWith(SourcePrefix, StringComparison.OrdinalIgnoreCase) ? provider.Substring(SourcePrefix.Length) : provider;
    }

    private static string Text(EventRecord record)
    {
        var text = Description(record);
        if (string.IsNullOrWhiteSpace(text))
        {
            text = Values(record);
        }

        var lines = text!.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0);
        var oneLine = string.Join(" ", lines);
        return oneLine.Length > LongestText ? oneLine.Substring(0, LongestText) + "…" : oneLine;
    }

    private static string? Description(EventRecord record)
    {
        try
        {
            return record.FormatDescription();
        }
        catch (Exception e) when (e is EventLogException or InvalidOperationException or UnauthorizedAccessException)
        {
            // the program that wrote it isn't installed anymore
            return null;
        }
    }

    private static string Values(EventRecord record)
    {
        try
        {
            var values = record.Properties.Select(property => Convert.ToString(property.Value, CultureInfo.InvariantCulture));
            return string.Join(" ", values.Where(value => !string.IsNullOrWhiteSpace(value)));
        }
        catch (Exception e) when (e is EventLogException or InvalidOperationException)
        {
            return "";
        }
    }

    private sealed class FoundEvent
    {
        public FoundEvent(DateTime at, List<string> row)
        {
            At = at;
            Row = row;
        }

        public DateTime At { get; }
        public List<string> Row { get; }
    }
}
