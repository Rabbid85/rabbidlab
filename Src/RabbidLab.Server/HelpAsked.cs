using System.Collections.Concurrent;

namespace RabbidLab.Server;

/// <summary>which computers sent a help request lately. Reads the activity log once and then listens to it</summary>
public sealed class HelpAsked
{
    public const int Days = 30;
    public const string Action = "client.help";

    private readonly ConcurrentDictionary<string, bool> senders = [];

    public HelpAsked(ActivityLog log, TimeProvider clock)
    {
        log.Recorded += Note;
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-Days);
        log.FindAll(new ActivityFilter(Find: "Help request from", Since: since)).ForEach(Note);
    }

    public bool Has(Client client) => senders.ContainsKey($"The client on {client.Computer}");

    private void Note(ActivityEntry entry)
    {
        if (entry.Action == Action)
        {
            senders[entry.By] = true;
        }
    }
}
