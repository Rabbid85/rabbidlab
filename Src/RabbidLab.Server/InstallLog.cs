using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what a computer's install log said the last time somebody read it</summary>
public sealed class InstallLogRead
{
    public DateTime Read { get; set; }
    public string By { get; set; } = "";

    /// <summary>null when there's no log, so the installer never ran there</summary>
    public DateTime? Written { get; set; }

    /// <summary>msiexec's result, 0 is fine and 1603 is the usual no. Null when it isn't in the log</summary>
    public int? Status { get; set; }
    public string? Version { get; set; }
    public string? Reason { get; set; }
    public string? Tail { get; set; }
}

/// <summary>makes sense of the log msiexec /l*v leaves behind</summary>
public static partial class InstallLog
{
    /// <summary>under the computer's Windows folder, the GPO's task puts it there</summary>
    public const string File = @"Temp\RabbidLab-Client-install.log";

    /// <summary>how much of the end to read, a whole one is about 100 KB</summary>
    public const int MostBytes = 256 * 1024;

    private const int TailLines = 40;
    private const int LineLength = 300;
    private const int ReasonLength = 400;

    [GeneratedRegex(@"(?:Product Version: (?<version>[\d.]+?)\.? .*)?Installation success or error status: (?<status>\d+)")]
    private static partial Regex StatusLine();

    // "Installation failed." and "Configuration completed" are how every log ends, no reason in those
    [GeneratedRegex(@"Product: [^-]+ -- (?!Installation |Configuration )(?<text>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorLine();

    public static InstallLogRead Parse(RemoteFileEnd? file, DateTime now, string by)
    {
        var read = new InstallLogRead { Read = now, By = by };
        if (file is null)
        {
            return read;
        }

        var lines = Lines(file);
        read.Written = file.Written;
        read.Tail = string.Join('\n', lines.TakeLast(TailLines).Select(line => Cut(line, LineLength)));

        // the last one counts, a log can hold more than one try
        if (lines.Select(line => StatusLine().Match(line)).LastOrDefault(m => m.Success) is { } status)
        {
            read.Status = int.Parse(status.Groups["status"].Value, CultureInfo.InvariantCulture);
            read.Version = status.Groups["version"].Success ? status.Groups["version"].Value : null;
        }

        if (read.Status != 0 && lines.Select(line => ErrorLine().Match(line)).LastOrDefault(m => m.Success) is { } error)
        {
            read.Reason = Cut(error.Groups["text"].Value, ReasonLength);
        }

        return read;
    }

    /// <summary>what to do about it, null when nothing's wrong</summary>
    public static string? Advice(InstallLogRead? log)
    {
        if (log is null or { Written: null } or { Status: 0 })
        {
            return null;
        }

        if (Says(log, ".NET Framework"))
        {
            return "Install .NET Framework 4.8 on this computer, then click Deploy again.";
        }

        if (Says(log, "Error 1920"))
        {
            return "The client service did not start. Clients before version 1.1.444 require .NET Framework 4.7.2, "
                + $"which Windows Server 2016 does not have. Update {Product.Title}, then click Deploy again.";
        }

        return log.Status switch
        {
            1618 => "Another installation was running on this computer. Click Deploy again to retry.",
            1619 or 1620 => "This computer could not open the installer in SYSVOL. Check that it can reach the domain's SYSVOL share, then click Deploy again.",
            1625 => "A policy on this computer blocks the installation.",
            null => "The log does not show a result. The installation may still be running, or it was interrupted.",
            _ => "After you fix the cause, click Deploy again. A computer only retries when the GPO changes.",
        };
    }

    /// <summary>msiexec writes UTF-16, and the end of a file has no byte order mark to tell by</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes is [0xFF, 0xFE, ..])
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        // plain text in UTF-16 is every other byte zero
        var highBytes = bytes.Take(400).Where((_, i) => i % 2 == 1).ToList();
        var isWide = highBytes.Count > 0 && highBytes.Count(b => b == 0) * 2 > highBytes.Count;
        return (isWide ? Encoding.Unicode : Encoding.UTF8).GetString(bytes);
    }

    private static List<string> Lines(RemoteFileEnd file)
    {
        var lines = Decode(file.Bytes)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        // started halfway through the file, so the first line is half a line
        if (file.Length > file.Bytes.Length && lines.Count > 0)
        {
            lines.RemoveAt(0);
        }

        return lines;
    }

    private static bool Says(InstallLogRead log, string words) =>
        log.Reason?.Contains(words, StringComparison.OrdinalIgnoreCase) == true;

    private static string Cut(string text, int longest) => text.Length > longest ? text[..longest] + "…" : text;
}
