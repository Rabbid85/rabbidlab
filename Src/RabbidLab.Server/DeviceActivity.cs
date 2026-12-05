using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>One thing that happened on a computer: when, its kind (task, update, link, help, watch), how it went (ok or bad), what, the detail, and who or what did it.</summary>
public sealed record DeviceEvent(DateTime At, string Kind, string Tone, string Title, string? Detail, string? By);

/// <summary>
/// Each computer's activity, for the Activity tab of its side panel: what was run on it and how it ended, its client's
/// updates and software changes, when it went offline and came back, and its help requests, with who or what did each.
/// The client's own window used to list this at the computer, without the names ("This should be our way too eh?", of
/// Datto keeping it in the console). A file for each computer in the data folder's DeviceActivity folder, one JSON line
/// an entry, kept 180 days.
/// </summary>
public sealed partial class DeviceActivity
{
    public const int Days = 180;
    public const string Task = "task";
    public const string Update = "update";
    public const string Link = "link";
    public const string Help = "help";
    public const string Watch = "watch";

    /// <summary>Who did what a computer or the server did by itself.</summary>
    public const string Automatic = "Automatic";

    /// <summary>The most entries one read gives back, newest first.</summary>
    public const int Most = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string dir;
    private readonly TimeProvider clock;
    private readonly ILogger<DeviceActivity> log;
    private readonly Lock gate = new();
    private readonly Dictionary<string, DateTime> trimmed = []; // when each computer's file last lost its old entries

    public DeviceActivity(DataFolder folder, TimeProvider clock, DeviceJobs jobs, ILogger<DeviceActivity> log)
    {
        dir = Path.Combine(folder.Path, "DeviceActivity");
        this.clock = clock;
        this.log = log;
        jobs.Ended += Ended;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // A client's id is the only part of the file's name that comes from outside: hex, as Clients makes it.
    [GeneratedRegex("^[0-9a-f]{8,64}$")]
    private static partial Regex Id();

    private string? PathOf(string client) => Id().IsMatch(client) ? Path.Combine(dir, client + ".jsonl") : null;

    /// <summary>Writes one entry for a computer. at: when it happened, when that is not now (a computer is seen to have gone offline only once it is back).</summary>
    public void Note(string client, string kind, string title, string? detail = null, string? by = null, bool bad = false, DateTime? at = null)
    {
        if (PathOf(client) is not { } file)
        {
            return;
        }
        var entry = new DeviceEvent(at ?? Now, kind, bad ? "bad" : "ok", title, detail, by);
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(dir);
                File.AppendAllText(file, JsonSerializer.Serialize(entry, Json) + "\n");
                Trim(client, file);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "A computer's activity could not be written");
        }
    }

    // Once a day, a computer's file loses what is older than it is kept for.
    private void Trim(string client, string file)
    {
        if (trimmed.TryGetValue(client, out var last) && Now - last < TimeSpan.FromDays(1))
        {
            return;
        }
        trimmed[client] = Now;
        var keep = Now.AddDays(-Days);
        var lines = File.ReadAllLines(file);
        var kept = lines.Where(l => Parse(l) is { } e && e.At >= keep).ToList();
        if (kept.Count < lines.Length)
        {
            File.WriteAllLines(file, kept);
        }
    }

    private static DeviceEvent? Parse(string line)
    {
        try
        {
            return line.Length == 0 ? null : JsonSerializer.Deserialize<DeviceEvent>(line, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A computer's entries between two moments, newest first. tasks: whether the caller may see what was run on it.</summary>
    public IReadOnlyList<DeviceEvent> Read(string client, DateTime since, DateTime until, bool tasks = true)
    {
        if (PathOf(client) is not { } file)
        {
            return [];
        }
        string[] lines;
        try
        {
            lock (gate)
            {
                lines = File.Exists(file) ? File.ReadAllLines(file) : [];
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "A computer's activity could not be read");
            return [];
        }
        var oldest = Now.AddDays(-Days);
        // Newest first; of two written at the same moment, the one written last.
        return [.. lines.Reverse().Select(Parse).OfType<DeviceEvent>().Where(e => e.At >= oldest && e.At >= since && e.At <= until && (tasks || e.Kind != Task))
            .OrderByDescending(e => e.At).Take(Most)];
    }

    /// <summary>A computer was removed from Devices: its activity goes with it.</summary>
    public void Forget(string client)
    {
        if (PathOf(client) is not { } file)
        {
            return;
        }
        try
        {
            lock (gate)
            {
                File.Delete(file);
                trimmed.Remove(client);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "A computer's activity could not be deleted");
        }
    }

    // --- What gets written ---------------------------------------------------------------------------------------------

    // A job ended on a computer (DeviceJobs): what ran, who started it, and how it went there.
    private void Ended(DeviceJob job, JobTarget on)
    {
        var (title, bad) = on.State switch
        {
            DeviceJobs.Done => ("Task completed", false),
            DeviceJobs.Failed => ("Task failed", true),
            DeviceJobs.Refused => ("Task refused", true),
            DeviceJobs.NoAnswer => ("Task did not report back", true),
            DeviceJobs.Cancelled => ("Task cancelled", false),
            _ => ("Task expired", true),
        };
        var took = on.Steps.Sum(s => s.Seconds);
        var how = on.State switch
        {
            DeviceJobs.Done => $"Finished in {Seconds(took)}.",
            DeviceJobs.Expired => "The computer was not online to take it in time.",
            DeviceJobs.Refused => on.Problem ?? "The computer refused it.",
            _ => on.Problem,
        };
        Note(on.Client, Task, title, string.Join(" ", new[] { Sentence(job.Title), how }.Where(s => !string.IsNullOrWhiteSpace(s))), job.By, bad);
    }

    private static string Sentence(string text) => text.Length == 0 || ".!?".Contains(text[^1]) ? text : text + ".";

    private static string Seconds(double seconds) => seconds < 1.5 ? "1 second" : seconds < 90 ? $"{Math.Round(seconds)} seconds" : $"{Math.Round(seconds / 60)} minutes";

    /// <summary>How long a computer was away, in words.</summary>
    public static string Span(TimeSpan t) =>
        t.TotalMinutes < 1.5 ? "1 minute" : t.TotalMinutes < 90 ? $"{Math.Round(t.TotalMinutes)} minutes" : t.TotalHours < 36 ? $"{Math.Round(t.TotalHours)} hours" : $"{Math.Round(t.TotalDays)} days";

    /// <summary>
    /// A check-in from a computer that is in Devices: back after being away longer than a restart or an update takes, and
    /// its client on another version than before. seen: when it was last heard from; stopped: its client had said it was stopping.
    /// </summary>
    public void CheckedIn(Client c, string? versionBefore, DateTime seen, bool stopped)
    {
        var gone = c.LastSeen - seen;
        if (gone >= Clients.Online)
        {
            Note(c.Id, Link, "Went offline", stopped ? "Its client stopped." : "It stopped checking in.", bad: true, at: seen);
            Note(c.Id, Link, "Back online", $"Offline for {Span(gone)}.");
        }
        if (versionBefore is { Length: > 0 } && c.Version is { Length: > 0 } && versionBefore != c.Version)
        {
            Note(c.Id, Update, "Client updated", $"From {versionBefore} to {c.Version}.", Automatic);
        }
    }

    /// <summary>An inventory arrived: the first one, or what changed in the installed software since the one before. Nothing when nothing did.</summary>
    public void Inventory(Client c, DeviceInventory? before, DeviceInventory now)
    {
        if (before is null)
        {
            Note(c.Id, Update, "Inventory received", $"{now.Software.Count} programs installed.", Automatic);
            return;
        }
        static Dictionary<string, string?> ByName(DeviceInventory i) => i.Software.Where(p => !string.IsNullOrWhiteSpace(p.Name))
            .GroupBy(p => p.Name!.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Version, StringComparer.OrdinalIgnoreCase);
        var (was, has) = (ByName(before), ByName(now));
        var changes = has.Where(p => !was.ContainsKey(p.Key)).Select(p => $"{p.Key}{(p.Value is { Length: > 0 } v ? " " + v : "")} installed")
            .Concat(has.Where(p => was.TryGetValue(p.Key, out var old) && old != p.Value && p.Value is { Length: > 0 }).Select(p => $"{p.Key} {was[p.Key]} to {p.Value}"))
            .Concat(was.Where(p => !has.ContainsKey(p.Key)).Select(p => $"{p.Key} removed")).ToList();
        if (changes.Count == 0)
        {
            return;
        }
        var said = string.Join("; ", changes.Take(3)) + (changes.Count > 3 ? $"; and {changes.Count - 3} more" : "") + ".";
        Note(c.Id, Update, "Software changed", said.Length > 300 ? said[..299] + "…" : said, Automatic);
    }
}
