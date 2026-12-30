namespace RabbidLab.Server;

public sealed partial class DeviceActivity
{
    private const int MaxDetail = 300;

    /// <summary>back after longer than a restart takes, or with another client</summary>
    public void CheckedIn(Client client, LastCheckIn last, string? failedVersion)
    {
        var gone = client.LastSeen - last.Seen;
        if (gone >= Clients.Online)
        {
            Note(client.Id, Link, "Went offline", last.Stopped ? "Its client stopped." : "It stopped checking in.", bad: true, at: last.Seen);
            Note(client.Id, Link, "Back online", $"Offline for {Span(gone)}.");
        }

        if (failedVersion is not null)
        {
            Note(client.Id, Update, "Client rolled back", $"From {failedVersion} to {client.Version}.", Automatic, bad: true);
            return;
        }

        if (last.Version is { Length: > 0 } && client.Version is { Length: > 0 } && last.Version != client.Version)
        {
            Note(client.Id, Update, "Client updated", $"From {last.Version} to {client.Version}.", Automatic);
        }
    }

    /// <summary>an older client than last time means its update was rolled back</summary>
    public static bool IsRollback(string? before, string? now) =>
        Version.TryParse(before, out var last) && Version.TryParse(now, out var current) && current < last;

    /// <summary>the first inventory, or what software changed since the last one</summary>
    public void Inventory(Client client, DeviceInventory? before, DeviceInventory now)
    {
        if (before is null)
        {
            Note(client.Id, Update, "Inventory received", $"{now.Software.Count} programs installed.", Automatic);
            return;
        }

        var changes = SoftwareChanges(VersionsByName(before), VersionsByName(now));
        if (changes.Count == 0)
        {
            return;
        }

        var more = changes.Count > 3 ? $"; and {changes.Count - 3} more" : "";
        var detail = string.Join("; ", changes.Take(3)) + more + ".";
        if (detail.Length > MaxDetail)
        {
            detail = detail[..(MaxDetail - 1)] + "…";
        }

        Note(client.Id, Update, "Software changed", detail, Automatic);
    }

    /// <summary>how long a computer was away, in words</summary>
    public static string Span(TimeSpan time)
    {
        if (time.TotalMinutes < 1.5)
        {
            return "1 minute";
        }

        if (time.TotalMinutes < 90)
        {
            return $"{Math.Round(time.TotalMinutes)} minutes";
        }

        return time.TotalHours < 36 ? $"{Math.Round(time.TotalHours)} hours" : $"{Math.Round(time.TotalDays)} days";
    }

    private static Dictionary<string, string?> VersionsByName(DeviceInventory inventory) =>
        inventory.Software
            .Where(program => !string.IsNullOrWhiteSpace(program.Name))
            .GroupBy(program => program.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Version, StringComparer.OrdinalIgnoreCase);

    // installed, then updated, then removed
    private static List<string> SoftwareChanges(Dictionary<string, string?> before, Dictionary<string, string?> now)
    {
        var changes = new List<string>();
        foreach (var (name, version) in now.Where(program => !before.ContainsKey(program.Key)))
        {
            changes.Add(string.IsNullOrEmpty(version) ? $"{name} installed" : $"{name} {version} installed");
        }

        foreach (var (name, version) in now)
        {
            if (before.TryGetValue(name, out var last) && last != version && !string.IsNullOrEmpty(version))
            {
                changes.Add($"{name} {last} to {version}");
            }
        }

        changes.AddRange(before.Keys.Where(name => !now.ContainsKey(name)).Select(name => $"{name} removed"));
        return changes;
    }

    private void NoteJob(DeviceJob job, JobTarget target)
    {
        var title = target.State switch
        {
            DeviceJobs.Done => "Task completed",
            DeviceJobs.Failed => "Task failed",
            DeviceJobs.Refused => "Task refused",
            DeviceJobs.NoAnswer => "Task did not report back",
            DeviceJobs.Cancelled => "Task cancelled",
            _ => "Task expired",
        };
        var outcome = target.State switch
        {
            DeviceJobs.Done => $"Finished in {Seconds(target.Steps.Sum(step => step.Seconds))}.",
            DeviceJobs.Expired => "The computer was not online to take it in time.",
            DeviceJobs.Refused => target.Problem ?? "The computer refused it.",
            _ => target.Problem,
        };
        var sentences = new[] { WithFullStop(job.Title), outcome }.Where(text => !string.IsNullOrWhiteSpace(text));
        var isBad = target.State is not (DeviceJobs.Done or DeviceJobs.Cancelled);
        Note(target.Client, Task, title, string.Join(" ", sentences), job.By, isBad);
    }

    private static string WithFullStop(string text) => text.Length == 0 || ".!?".Contains(text[^1]) ? text : text + ".";

    private static string Seconds(double seconds)
    {
        if (seconds < 1.5)
        {
            return "1 second";
        }

        return seconds < 90 ? $"{Math.Round(seconds)} seconds" : $"{Math.Round(seconds / 60)} minutes";
    }
}
