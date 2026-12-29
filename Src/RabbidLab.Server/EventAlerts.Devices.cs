using System.Collections.Concurrent;

namespace RabbidLab.Server;

public sealed partial class EventAlerts
{
    private const string UpdateKey = "update|";

    // rule|computer|disk, told already and still going on
    private readonly ConcurrentDictionary<string, bool> told = new();
    private bool hasPolled;

    // what's wrong with one computer right now, or that it's fine
    private sealed record DeviceState(string Key, bool IsBad, string Title, string Text);

    /// <summary>offline, full disks and missing updates. One alert each, and again only after it was fine</summary>
    public async Task Poll(IReadOnlyList<Client> clients, Func<string, DeviceInventory?> inventoryOf, CancellationToken stop)
    {
        // after a restart it's old news
        var isFirst = !hasPolled;
        hasPolled = true;

        var seen = new HashSet<string>();
        foreach (var rule in Rules().Where(rule => rule.On && rule.Event is "dev.offline" or "dev.disk" or "dev.updates"))
        {
            foreach (var client in clients.Where(client => client.Approved is not null))
            {
                foreach (var state in StatesOf(rule, client, inventoryOf))
                {
                    var key = $"{rule.Id}|{client.Id}|{state.Key}";
                    seen.Add(key);
                    if (!state.IsBad)
                    {
                        told.TryRemove(key, out _);
                        continue;
                    }

                    var fact = new AlertFact(rule.Event, state.Title, state.Text, Computer: client.Computer, Os: client.Os, At: Now);
                    if (told.TryAdd(key, true) && !isFirst && RuleMatch.Matches(rule, fact))
                    {
                        await Fire(rule, fact, stop);
                    }
                }
            }
        }

        // the computer or the alert is gone
        foreach (var key in told.Keys.Where(key => !seen.Contains(key) && !key.StartsWith(UpdateKey, StringComparison.Ordinal)))
        {
            told.TryRemove(key, out _);
        }
        DropOldCounts();
    }

    private IEnumerable<DeviceState> StatesOf(EventRule rule, Client client, Func<string, DeviceInventory?> inventoryOf)
    {
        var name = client.Computer;
        if (rule.Event == "dev.offline")
        {
            var minutes = (Now - client.LastSeen).TotalMinutes;
            return
            [
                new("", minutes >= rule.After, $"{name} stopped checking in", $"Its client last checked in {Math.Round(minutes)} minutes ago."),
            ];
        }

        if (inventoryOf(client.Id) is not { } inventory)
        {
            return [];
        }
        if (rule.Event == "dev.disk")
        {
            return inventory.Disks.Where(disk => disk.Total > 0).Select(disk =>
            {
                var used = (int) Math.Round(100.0 * (disk.Total - disk.Free) / disk.Total);
                return new DeviceState(
                    disk.Name,
                    used >= rule.Percent,
                    $"{disk.Name} on {name} is {used}% full",
                    $"{Gigabytes(disk.Free)} free of {Gigabytes(disk.Total)}.");
            });
        }
        if (inventory.MissingChecked is null)
        {
            return [];
        }

        // defender gets new definitions all day long
        var missing = inventory.Missing.Where(update => !update.Definition).ToList();
        var title = $"{name} is missing {PlainText.Count(missing.Count, "update", "updates")}";
        return [new("", missing.Count > 0, title, string.Join(", ", missing.Take(5).Select(update => update.Kb)))];
    }

    private static string Gigabytes(long bytes) => $"{Math.Round(bytes / 1073741824.0)} GB";
}
