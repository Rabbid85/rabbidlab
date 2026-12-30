using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>one thing that happened on a computer. Tone is ok or bad</summary>
public sealed record DeviceEvent(
    DateTime At,
    string Kind,
    string Tone,
    string Title,
    string? Detail,
    string? By);

/// <summary>what happened on each computer, for the side panel. One JSONL file per computer in the DeviceActivity folder</summary>
public sealed partial class DeviceActivity
{
    /// <summary>how long it's kept</summary>
    public const int Days = 180;

    public const string Task = "task";
    public const string Update = "update";
    public const string Link = "link";
    public const string Help = "help";
    public const string Watch = "watch";

    /// <summary>nobody did it, the computer or the server did</summary>
    public const string Automatic = "Automatic";

    /// <summary>most entries in one answer</summary>
    public const int Most = 2000;

    private readonly string directory;
    private readonly TimeProvider clock;
    private readonly ILogger<DeviceActivity> log;
    private readonly Lock gate = new();
    private readonly Dictionary<string, DateTime> trimmed = [];

    public DeviceActivity(DataFolder folder, TimeProvider clock, DeviceJobs jobs, ILogger<DeviceActivity> log)
    {
        directory = Path.Combine(folder.Path, "DeviceActivity");
        this.clock = clock;
        this.log = log;
        jobs.Ended += NoteJob;
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>at is for what we only hear about later, like going offline</summary>
    public void Note(string client, string kind, string title, string? detail = null, string? by = null, bool bad = false, DateTime? at = null)
    {
        if (PathOf(client) is not { } path)
        {
            return;
        }

        var entry = new DeviceEvent(at ?? Now, kind, bad ? "bad" : "ok", title, detail, by);
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(directory);
                File.AppendAllText(path, JsonSerializer.Serialize(entry, JsonStyle.Compact) + "\n");
                KeepAlone(client, entry);
                Trim(client, path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "A computer's activity could not be written");
        }
    }

    /// <summary>newest first. Without tasks it leaves out what was run on the computer</summary>
    public IReadOnlyList<DeviceEvent> Read(string client, DateTime since, DateTime until, bool tasks = true)
    {
        var oldest = Now.AddDays(-Days);

        // reversed first, so of two from the same moment the one written last is on top
        return ReadLines(client)
            .Reverse()
            .Select(Parse)
            .OfType<DeviceEvent>()
            .Where(entry => entry.At >= oldest && entry.At >= since && entry.At <= until)
            .Where(entry => tasks || entry.Kind != Task)
            .OrderByDescending(entry => entry.At)
            .Take(Most)
            .ToList();
    }

    public void Forget(string client)
    {
        if (PathOf(client) is not { } path)
        {
            return;
        }

        try
        {
            lock (gate)
            {
                File.Delete(path);
                trimmed.Remove(client);
                ForgetAlone(client);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "A computer's activity could not be deleted");
        }
    }

    private IEnumerable<string> ReadLines(string client)
    {
        if (PathOf(client) is not { } path)
        {
            return [];
        }

        try
        {
            lock (gate)
            {
                return File.Exists(path) ? File.ReadAllLines(path) : [];
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "A computer's activity could not be read");
            return [];
        }
    }

    // reads the whole file, so once a day is enough
    private void Trim(string client, string path)
    {
        if (trimmed.TryGetValue(client, out var last) && Now - last < TimeSpan.FromDays(1))
        {
            return;
        }

        trimmed[client] = Now;
        var oldest = Now.AddDays(-Days);
        var lines = File.ReadAllLines(path);
        var kept = lines.Where(line => Parse(line) is { } entry && entry.At >= oldest).ToList();
        if (kept.Count < lines.Length)
        {
            File.WriteAllLines(path + ".tmp", kept);
            File.Move(path + ".tmp", path, overwrite: true);
        }
    }

    private static DeviceEvent? Parse(string line)
    {
        try
        {
            return line.Length == 0 ? null : JsonSerializer.Deserialize<DeviceEvent>(line, JsonStyle.Compact);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string? PathOf(string client) => ClientId().IsMatch(client) ? Path.Combine(directory, client + ".jsonl") : null;

    [GeneratedRegex("^[0-9a-f]{8,64}$")]
    private static partial Regex ClientId();
}
