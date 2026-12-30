using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>who changed what, one JSON line each in activity.jsonl. A full file moves to activity.1.jsonl</summary>
public sealed partial class ActivityLog(DataFolder folder, ILogger<ActivityLog> log)
{
    public event Action<ActivityEntry>? Recorded;

    private readonly string file = Path.Combine(folder.Path, "activity.jsonl");
    private readonly string older = Path.Combine(folder.Path, "activity.1.jsonl");
    private readonly Lock gate = new();

    public long RotateAt { get; set; } = 5 * 1024 * 1024;

    public static string? Address(HttpContext context) =>
        context.Connection.RemoteIpAddress is { } ip ? Addresses.Normal(ip).ToString() : null;

    /// <summary>the logon name, or the address of someone not signed in</summary>
    public static string Who(HttpContext context) =>
        context.User.Identity?.Name is { Length: > 0 } name
            ? name
            : "Unknown user from " + (Address(context) ?? "an unknown address");

    /// <summary>their full name when we know it, for lines people read</summary>
    public static string DisplayName(HttpContext context) => PersonName.Shown(context.User.FindFirst("name")?.Value ?? Who(context));

    /// <summary>target is the name of what it was about, a change in AD knows that itself</summary>
    public void Record(
        HttpContext context,
        string area,
        string action,
        string title,
        string result = "ok",
        string? detail = null,
        string? target = null) =>
        Record(Who(context), Address(context), area, action, title, result, detail, target);

    public void Record(
        string by,
        string? from,
        string area,
        string action,
        string title,
        string result,
        string? detail = null,
        string? target = null)
    {
        // an AD change made by this request gets the same title in the change journal
        var change = ChangeNote.Current?.Keep(by, from, title);
        var about = change?.Object.Name ?? target;
        var entry = new ActivityEntry(DateTime.UtcNow, by, from, area, action, title, result, detail, change?.Id, about);

        var ending = detail is null ? "" : " - " + detail;
        log.LogInformation("{Title} ({Action}) by {By}: {Result}{Detail}", title, action, by, result, ending);

        try
        {
            lock (gate)
            {
                Write(entry);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The activity log could not be written");
        }

        Recorded?.Invoke(entry);
    }

    private void Write(ActivityEntry entry)
    {
        var current = new FileInfo(file);
        if (current.Exists && current.Length >= RotateAt)
        {
            File.Move(file, older, overwrite: true);
        }
        File.AppendAllText(file, JsonSerializer.Serialize(entry, JsonStyle.Compact) + "\n");
    }

    /// <summary>another one once something was written</summary>
    public string Stamp()
    {
        lock (gate)
        {
            var current = new FileInfo(file);
            return current.Exists ? $"{current.Length}-{current.LastWriteTimeUtc.Ticks}" : "";
        }
    }

    /// <summary>newest first</summary>
    public IReadOnlyList<ActivityEntry> Recent(int count = 100) => ReadSafely(() =>
    {
        var lines = LastLines(file, count);
        if (lines.Count < count)
        {
            lines.AddRange(LastLines(older, count - lines.Count));
        }
        return Entries(lines);
    });

    private List<ActivityEntry> ReadSafely(Func<List<ActivityEntry>> read)
    {
        try
        {
            lock (gate)
            {
                return read();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The activity log could not be read");
            return [];
        }
    }

    // newest first, both files. The older one is skipped when it ended before that
    private List<ActivityEntry> ReadSince(DateTime? since) => ReadSafely(() =>
    {
        var entries = ReadFile(file);
        if (since is null || File.GetLastWriteTimeUtc(older) >= since)
        {
            entries.AddRange(ReadFile(older));
        }
        return entries;
    });

    private static List<ActivityEntry> ReadFile(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var entries = Entries(File.ReadLines(path));
        entries.Reverse();
        return entries;
    }

    private static List<ActivityEntry> Entries(IEnumerable<string> lines)
    {
        var entries = new List<ActivityEntry>();
        foreach (var line in lines)
        {
            try
            {
                if (line.Length > 0 && JsonSerializer.Deserialize<ActivityEntry>(line, JsonStyle.Compact) is { } entry)
                {
                    entries.Add(entry);
                }
            }
            catch (JsonException)
            {
                // half a line, from a crash or a full disk
            }
        }
        return entries;
    }

    // newest first, from the end of the file so a big one doesn't get read whole
    private static List<string> LastLines(string path, int count)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long size = 256 * 1024;
        while (true)
        {
            var start = Math.Max(0, stream.Length - size);
            var bytes = new byte[stream.Length - start];
            stream.Position = start;
            stream.ReadExactly(bytes);

            var lines = Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (start > 0)
            {
                // starts halfway through this one
                lines.RemoveAt(0);
            }
            if (lines.Count >= count || start == 0)
            {
                lines.Reverse();
                return [.. lines.Take(count)];
            }
            size *= 4;
        }
    }
}
