using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>the Activity page as one person sees it: jobs, the activity log, and what computers and sensors did by themselves</summary>
public sealed partial class ActivityList
{
    /// <summary>most lines in one answer, jobs not counted</summary>
    public const int Most = 5000;

    private const int MostJobs = 2000;

    private readonly HttpContext context;
    private readonly QueueView queue;
    private readonly bool seesLog;
    private readonly bool seesComputers;
    private readonly bool seesSensors;
    private readonly ActivityLog log;
    private readonly DeviceActivity devices;
    private readonly Sensors sensors;

    public ActivityList(HttpContext context)
    {
        this.context = context;
        queue = new QueueView(context);
        seesLog = Access.Can(context, Permissions.ActivityView);
        seesComputers = Access.Can(context, Permissions.SeatsView);
        seesSensors = Access.Can(context, Permissions.SensorsView);
        log = Get<ActivityLog>();
        devices = Get<DeviceActivity>();
        sensors = Get<Sensors>();
    }

    public bool SeesAnything => seesLog || queue.SeesAnything;

    private T Get<T>() where T : notnull => context.RequestServices.GetRequiredService<T>();

    /// <summary>known is the stamp of the last answer, since is only for what's over</summary>
    public ActivityAnswer Read(DateTime? since, string? known, int most)
    {
        var jobs = queue.Rows(since, MostJobs);
        var open = jobs.FindAll(QueueView.IsOpen);
        var finished = jobs.FindAll(job => !QueueView.IsOpen(job));

        // before the rest is read, or something written meanwhile would never get there
        var stamp = $"{log.Stamp()}.{devices.Changes}.{sensors.LastStatusChange().Ticks}.{HashOf(finished)}";
        if (stamp == known)
        {
            return new ActivityAnswer(stamp, open, null, null, 0);
        }

        var from = since ?? DateTime.MinValue;
        var entries = LogEntries(since);
        var rows = ComputerRows(from).Concat(SensorRows(from)).ToList();
        var total = entries.Count + rows.Count;

        // the change behind a line is only looked up for what is sent
        var newest = entries.Take(most).ToList();
        var changes = Get<ChangeJournal>().Briefs(context, newest);
        rows.AddRange(newest.Select(entry => LogRow(entry, changes.GetValueOrDefault(entry.Change ?? ""))));

        List<ActivityRow> sorted = [.. rows.OrderByDescending(row => row.At).Take(most)];
        return new ActivityAnswer(stamp, open, finished, sorted, total - sorted.Count);
    }

    private static string HashOf(List<QueueRow> jobs) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(jobs, JsonStyle.Compact)))[..16];

    // --- the activity log ---
    private List<ActivityEntry> LogEntries(DateTime? since)
    {
        if (!seesLog)
        {
            return [];
        }

        var jobs = queue.Ids();
        return log.FindAll(new ActivityFilter(Since: since)).FindAll(entry => !HasJobLine(entry, jobs));
    }

    // a job is on the page already, so what the log says about it running would be there twice
    private bool HasJobLine(ActivityEntry entry, HashSet<string> jobs)
    {
        switch (entry.Action)
        {
            case "job.run" or "jobs.steps" or "workflow.run" or "imaging.reimage":
                var id = JobId().Match(entry.Detail ?? "");
                return id.Success ? jobs.Contains(id.Groups[1].Value) : queue.SeesJobs;
            case "job.failed" or "job.problem" or "job.retry":
                return queue.SeesJobs;
            case "ad.workflow.run":
                return queue.SeesPeople;
            default:
                return false;
        }
    }

    [GeneratedRegex("^(?:Run|Job) ([0-9A-Za-z]+)")]
    private static partial Regex JobId();

    private static ActivityRow LogRow(ActivityEntry entry, ChangeBrief? change)
    {
        var kind = ActivityKinds.Of(entry, change);
        return new ActivityRow
        {
            Id = entry.Change ?? $"{entry.At.Ticks}:{entry.Action}:{entry.By}",
            At = entry.At,
            State = change?.Undone is null ? StateOf(entry.Result) : "undone",
            Name = entry.Title,
            Category = kind.Category,
            Type = kind.Type,
            By = entry.By,
            Target = entry.Target ?? change?.Name ?? (entry.IsSignIn ? entry.By : null),
            Detail = DetailOf(entry),
            From = entry.From,
            Change = change,
        };
    }

    private static string StateOf(string result) => result switch
    {
        "ok" => "done",
        "warn" or "warning" => "warning",
        _ => "failed",
    };

    // where a sign-in came from is the first thing to look at
    private static string? DetailOf(ActivityEntry entry)
    {
        if (!entry.IsSignIn || entry.From is null)
        {
            return entry.Detail;
        }

        return string.IsNullOrEmpty(entry.Detail) ? $"From {entry.From}" : $"{entry.Detail.TrimEnd('.')}, from {entry.From}";
    }

    // --- what nobody did ---
    private IEnumerable<ActivityRow> ComputerRows(DateTime since)
    {
        if (!seesComputers)
        {
            return [];
        }

        var clients = Get<Clients>();
        var names = clients.All().Concat(clients.Gone())
            .Where(client => DeviceGroups.Can(context, Permissions.SeatsView, client))
            .ToDictionary(client => client.Id, client => client.Computer);
        return devices.Alone(since)
            .Where(note => names.ContainsKey(note.Client))
            .Select(note => ComputerRow(note, names[note.Client]));
    }

    private static ActivityRow ComputerRow(DeviceNote note, string computer)
    {
        var entry = note.Event;
        var kind = ActivityKinds.OfComputer(entry.Title);
        return new ActivityRow
        {
            Id = $"{note.Client}:{entry.At.Ticks}:{entry.Title}",
            At = entry.At,
            State = entry.Title switch
            {
                DeviceActivity.WentOffline => "offline",
                DeviceActivity.BackOnline => "online",
                _ => "done",
            },
            Name = entry.Title,
            Category = kind.Category,
            Type = kind.Type,
            By = entry.By ?? DeviceActivity.Automatic,
            Target = computer,
            Detail = entry.Detail,
        };
    }

    private IEnumerable<ActivityRow> SensorRows(DateTime since)
    {
        if (!seesSensors)
        {
            return [];
        }

        return sensors.StatusChanges(since).Select(change => new ActivityRow
        {
            Id = $"{change.Id}:{change.At.Ticks}:{change.What}",
            At = change.At,
            State = change.What == "warn" ? "warning" : change.What,
            Name = change.What == "warn" ? $"{change.Sensor} has a warning" : $"{change.Sensor} is {change.What}",
            Category = ActivityKinds.OfSensor.Category,
            Type = ActivityKinds.OfSensor.Type,
            By = DeviceActivity.Automatic,
            Target = change.Sensor,
            Detail = change.Text,
        });
    }
}
