using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace RabbidLab.Client;

/// <summary>errors and warnings Group Policy and its preferences left in the event logs</summary>
internal static class GroupPolicyErrors
{
    private const int MostRead = 300;
    private const int MostReported = 10;
    private const int LongestText = 400;
    private const int SpeedUnknown = 6314;
    private const int ExtensionWarning = 6016;
    private const int ExtensionError = 7016;
    private const uint AlreadyEnrolled = 0x8018000A;
    private const int WarningLevel = 3;
    private const string PreferencesPrefix = "Group Policy ";

    /// <summary>the newest first, each once</summary>
    public static List<GpErrorReport> Read(DateTime since)
    {
        var minute = TimeSpan.FromMinutes(1).TotalMilliseconds;
        var day = TimeSpan.FromDays(1).TotalMilliseconds;
        var milliseconds = (long) Math.Max(minute, Math.Min((DateTime.UtcNow - since).TotalMilliseconds, day));
        var query = $"*[System[(Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= {milliseconds}]]]";

        var found = new List<GpErrorReport>();
        ReadLog("Microsoft-Windows-GroupPolicy/Operational", query, _ => true, found);
        ReadLog("Application", query, source => source.StartsWith("Group Policy", StringComparison.OrdinalIgnoreCase), found);
        return found
            .GroupBy(error => error.Text)
            .Select(same => same.First())
            .OrderByDescending(error => error.When, StringComparer.Ordinal)
            .Take(MostReported)
            .ToList();
    }

    private static void ReadLog(string log, string query, Func<string, bool> isOurs, List<GpErrorReport> found)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query) { ReverseDirection = true });
            for (var read = 0; read < MostRead; read++)
            {
                using var record = reader.ReadEvent();
                if (record is null)
                {
                    return;
                }

                var source = record.ProviderName ?? "";
                if (isOurs(source) && Text(record) is { } text)
                {
                    found.Add(Report(record, source, text));
                }
            }
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException)
        {
            // the other log can still be read
        }
    }

    private static GpErrorReport Report(EventRecord record, string source, string text)
    {
        var isPreferences = source.StartsWith(PreferencesPrefix, StringComparison.Ordinal);
        return new GpErrorReport
        {
            When = (record.TimeCreated ?? DateTime.Now).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
            Source = isPreferences ? source.Substring(PreferencesPrefix.Length) : "Group Policy",
            Text = text.Length > LongestText ? text.Substring(0, LongestText) + "…" : text,
            Warning = record.Level == WarningLevel,
        };
    }

    // null for the ones that aren't a problem
    private static string? Text(EventRecord record)
    {
        // Windows couldn't measure the link's speed, and carries on
        if (record.Id == SpeedUnknown)
        {
            return null;
        }

        // these two read like it went fine, the error is in their data
        if (record.Id is ExtensionWarning or ExtensionError)
        {
            return ExtensionText(record);
        }

        string text;
        try
        {
            text = record.FormatDescription() ?? $"Event {record.Id}";
        }
        catch (EventLogException)
        {
            text = $"Event {record.Id}";
        }

        var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(" ", lines.Select(line => line.Trim()));
    }

    private static string? ExtensionText(EventRecord record)
    {
        string? name = null;
        var error = 1u;
        try
        {
            var xml = record.ToXml();
            name = Data(xml, "CSEExtensionName");
            error = ErrorCode(Data(xml, "ErrorCode"));
        }
        catch (EventLogException)
        {
            // still an error, there's just nothing more to say about it
        }

        if (error is 0 or AlreadyEnrolled)
        {
            return null;
        }

        var part = string.IsNullOrEmpty(name) ? "A Group Policy extension" : name;
        var how = record.Id == ExtensionError ? "failed" : "completed with a warning";
        return $"{part} {how}: error 0x{error:X8}.";
    }

    // some extensions write it as a negative number
    private static uint ErrorCode(string? text) =>
        long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var code) ? unchecked((uint) code) : 1u;

    private static string? Data(string xml, string name)
    {
        var match = Regex.Match(xml, $"<Data Name=['\"]{name}['\"]>([^<]*)</Data>");
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value).Trim() : null;
    }
}
