namespace RabbidLab.Server;

/// <summary>an event and which computer it's from</summary>
public sealed record DeviceNote(string Client, DeviceEvent Event);

// what computers do without anyone asking. The activity log doesn't have it, so the Activity page reads it here
public sealed partial class DeviceActivity
{
    public const string WentOffline = "Went offline";
    public const string BackOnline = "Back online";
    public const string ClientUpdated = "Client updated";
    public const string InventoryReceived = "Inventory received";
    public const string SoftwareChanged = "Software changed";
    public const string SignedIn = "Signed in";
    public const string SignedOut = "Signed out";

    private const int MostAlone = 20_000;
    private const int SpareAlone = 1_000;

    private static readonly string[] AloneTitles =
    [
        WentOffline,
        BackOnline,
        ClientUpdated,
        InventoryReceived,
        SoftwareChanged,
        SignedIn,
        SignedOut,
    ];

    // kept in memory, reading every computer's file again would take too long
    private List<DeviceNote>? alone;

    // starts at the time, so it never repeats a number from before a restart
    private long changes = DateTime.UtcNow.Ticks;

    /// <summary>another number once a computer did something by itself</summary>
    public long Changes => Interlocked.Read(ref changes);

    /// <summary>every computer's, in no order</summary>
    public IReadOnlyList<DeviceNote> Alone(DateTime since)
    {
        lock (gate)
        {
            alone ??= ReadAlone();
            var oldest = Now.AddDays(-Days);
            return [.. alone.Where(note => note.Event.At >= since && note.Event.At >= oldest)];
        }
    }

    private List<DeviceNote> ReadAlone()
    {
        try
        {
            var files = Directory.Exists(directory) ? Directory.GetFiles(directory, "*.jsonl") : [];
            return NewestOf(files.SelectMany(AloneIn));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The computers' activity could not be read");
            return [];
        }
    }

    // most lines are something else, and looking for the words is a lot faster than parsing them
    private static IEnumerable<DeviceNote> AloneIn(string path)
    {
        var client = Path.GetFileNameWithoutExtension(path);
        return File.ReadLines(path)
            .Where(line => AloneTitles.Any(line.Contains))
            .Select(Parse)
            .OfType<DeviceEvent>()
            .Where(entry => AloneTitles.Contains(entry.Title))
            .Select(entry => new DeviceNote(client, entry));
    }

    private static List<DeviceNote> NewestOf(IEnumerable<DeviceNote> notes) =>
        [.. notes.OrderByDescending(note => note.Event.At).Take(MostAlone)];

    // under the lock, both of these
    private void KeepAlone(string client, DeviceEvent entry)
    {
        if (!AloneTitles.Contains(entry.Title))
        {
            return;
        }

        Interlocked.Increment(ref changes);
        alone?.Add(new DeviceNote(client, entry));
        if (alone?.Count > MostAlone + SpareAlone)
        {
            alone = NewestOf(alone);
        }
    }

    private void ForgetAlone(string client)
    {
        Interlocked.Increment(ref changes);
        alone?.RemoveAll(note => note.Client == client);
    }
}
