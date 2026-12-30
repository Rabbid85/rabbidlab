using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

namespace RabbidLab.Setup;

/// <summary>what kept the service from starting</summary>
public enum BlockedBy
{
    /// <summary>access denied, and no log says why</summary>
    Unknown,

    /// <summary>an attack surface reduction rule</summary>
    DefenderRule,
    DefenderAntivirus,
    AppLocker,
    ApplicationControl,

    /// <summary>it started and then stopped</summary>
    Crash,

    /// <summary>it runs, but nothing answers on the port</summary>
    NoAnswer,

    /// <summary>Defender refused the exclusion</summary>
    ExclusionRefused,
    WindowsError,
}

/// <summary>why the service didn't start, as far as Windows recorded it</summary>
public sealed class StartProblem
{
    private const int AccessDenied = 5;

    public BlockedBy BlockedBy;
    public string Server;

    /// <summary>the error in words, or the port that doesn't answer</summary>
    public string Error;

    /// <summary>the ID of the Defender rule</summary>
    public string Rule;

    /// <summary>the program's SHA-256, for the ones that allow by hash</summary>
    public string Hash;
    public string ManagedBy;
    public bool LocalExclusionsCount = true;

    /// <summary>Setup had excluded it already</summary>
    public bool WasExcluded;

    /// <summary>access denied means something blocked it, and that is in one of the event logs</summary>
    internal static StartProblem From(Win32Exception error, string server, bool wasExcluded, SetupLog log)
    {
        if (error.NativeErrorCode != AccessDenied)
        {
            return new StartProblem
            {
                BlockedBy = BlockedBy.WindowsError,
                Server = server,
                Error = $"{error.Message.TrimEnd('.')} (error {error.NativeErrorCode})",
            };
        }

        // the event is written a moment after the block
        Thread.Sleep(1500);
        var program = Path.GetFileName(server);
        var blocks = RecentEvents("Microsoft-Windows-Windows Defender/Operational", "EventID=1121 or EventID=1116 or EventID=1117", program)
            .Concat(RecentEvents("Microsoft-Windows-AppLocker/EXE and DLL", "EventID=8004", program))
            .Concat(RecentEvents("Microsoft-Windows-CodeIntegrity/Operational", "EventID=3077 or EventID=3033 or EventID=3034", program))
            .ToList();
        var serviceErrors = RecentEvents("System", "EventID=7000 or EventID=7009 or EventID=7023", Edition.Name);
        foreach (var recorded in blocks.Concat(serviceErrors))
        {
            log.Write("Recorded by Windows: " + recorded.Text);
        }

        var policy = Defender.ReadPolicy();
        log.Write($"Microsoft Defender attack surface reduction is managed by {policy.ManagedBy ?? "this computer"}; exclusions made on the server {(policy.LocalExclusionsCount ? "count" : "do not count")}.");

        var first = blocks.FirstOrDefault();
        var blockedBy = first == null ? BlockedBy.Unknown : BlockedByEvent(first.Id);
        return new StartProblem
        {
            BlockedBy = blockedBy,
            Server = server,
            Rule = first == null ? null : Regex.Match(first.Text, @"\bID:\s*([0-9A-Fa-f-]{36})").Groups[1].Value,

            // reading the file for its hash counts as one more block for a Defender rule
            Hash = blockedBy == BlockedBy.DefenderRule ? null : HashOf(server),
            ManagedBy = policy.ManagedBy,
            LocalExclusionsCount = policy.LocalExclusionsCount,
            WasExcluded = wasExcluded,
        };
    }

    /// <summary>the error .NET logged when the program crashed after that time, or null</summary>
    internal static string CrashReason(string server, DateTime since)
    {
        var program = Path.GetFileName(server);
        var milliseconds = (long) (DateTime.UtcNow - since).TotalMilliseconds + 5000;
        var query = $"*[System[Provider[@Name='.NET Runtime'] and EventID=1026 and TimeCreated[timediff(@SystemTime) <= {milliseconds}]]]";
        string reason = null;
        WindowsEvents.Read("Application", query, newestFirst: true, entry =>
        {
            var text = entry.Properties.Count > 0 ? entry.Properties[0].Value as string ?? "" : "";
            if (text.IndexOf(program, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            // Exception Info: System.IO.IOException: Failed to bind to address ...
            var info = Regex.Match(text, @"Exception Info: (?:[\w.`]+: )?(.+)");
            reason = info.Success ? info.Groups[1].Value.Trim() : "an unhandled error";
            return true;
        });
        return reason;
    }

    private static BlockedBy BlockedByEvent(int id)
    {
        switch (id)
        {
            case 1121:
                return BlockedBy.DefenderRule;
            case 1116:
            case 1117:
                return BlockedBy.DefenderAntivirus;
            case 8004:
                return BlockedBy.AppLocker;
            default:
                return BlockedBy.ApplicationControl;
        }
    }

    private sealed class RecordedEvent
    {
        public int Id;
        public string Text;
    }

    // the last 15 minutes, the newest first, each cut to a readable line
    private static List<RecordedEvent> RecentEvents(string log, string ids, string mentioned)
    {
        var found = new List<RecordedEvent>();
        WindowsEvents.Read(log, $"*[System[({ids}) and TimeCreated[timediff(@SystemTime) <= 900000]]]", newestFirst: true, entry =>
        {
            var text = WindowsEvents.TextOf(entry);
            if (text.IndexOf(mentioned, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var line = string.Join(" ", text.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries));
                var start = line.Length > 500 ? line.Substring(0, 500) + "…" : line;
                found.Add(new RecordedEvent { Id = entry.Id, Text = $"{log}, event {entry.Id}: {start}" });
            }

            return false;
        });
        return found;
    }

    private static string HashOf(string file)
    {
        try
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(file);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return null;
        }
    }
}
