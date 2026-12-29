using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using RabbidLab.Updater;
using Queue = System.Threading.Channels.Channel;

namespace RabbidLab.Server;

/// <summary>feeds the alerts: logs as they come in, computers and updates every 30 seconds</summary>
public sealed class EventAlertWorker(
    EventAlerts alerts,
    SignInLearning learning,
    ActivityLog activity,
    AuditCollector audit,
    IAuditDirectory directory,
    Clients clients,
    Inventories inventories,
    UpdateEngine updates,
    ILogger<EventAlertWorker> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan KeepLookup = TimeSpan.FromMinutes(10);

    private readonly Channel<AlertFact> queue = Queue.CreateUnbounded<AlertFact>();
    private readonly ConcurrentDictionary<string, (DateTime At, IPAddress[] Addresses)> lookups = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        activity.Recorded += entry =>
        {
            if (AlertFacts.FromActivity(entry) is { } fact)
            {
                queue.Writer.TryWrite(fact);
            }
        };
        audit.Seen += ReadSecurityLog;

        while (!stop.IsCancellationRequested)
        {
            await HandleQueue(stop);
            await Safely(() => alerts.Poll(clients.All(), inventories.Get, stop));
            if (updates.State is { Status: UpdateStatus.Failed, Available: { } version } state)
            {
                await Safely(() => alerts.UpdateFailed(version, state.Message ?? "", stop));
            }
            await Safely(() => alerts.SendHeld(stop));
        }
        learning.Save(force: true);
    }

    private void ReadSecurityLog(IReadOnlyList<SecurityEvent> events)
    {
        foreach (var fact in AlertFacts.FromAudit(AuditEntries.From(events), directory.ServiceAccount))
        {
            queue.Writer.TryWrite(fact);
        }

        foreach (var fact in SignInFacts.From(events, NameOf, IsAt))
        {
            queue.Writer.TryWrite(Learn(fact));
        }
        learning.Save();
    }

    private AlertFact Learn(AlertFact fact)
    {
        if (fact.Event != "ad.signin" || fact.Subject is null || fact.At is not { } at)
        {
            return fact;
        }
        return fact with { Flags = learning.See(fact.Subject, fact.Computer ?? fact.Address ?? "", at) };
    }

    private async Task HandleQueue(CancellationToken stop)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(stop);
        turn.CancelAfter(Every);
        try
        {
            while (await queue.Reader.WaitToReadAsync(turn.Token))
            {
                while (queue.Reader.TryRead(out var fact))
                {
                    await Safely(() => alerts.Handle(fact, stop));
                }
            }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            // 30 seconds are up
        }
    }

    private async Task Safely(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "An alert could not be checked or sent");
        }
    }

    private string? NameOf(string address) => clients.All().FirstOrDefault(client => client.Address == address)?.Computer;

    private bool IsAt(string computer, string text) =>
        IPAddress.TryParse(text, out var address)
        && AddressesOf(computer).Any(one => Addresses.Normal(one).Equals(address));

    private IPAddress[] AddressesOf(string computer)
    {
        if (lookups.TryGetValue(computer, out var known) && DateTime.UtcNow - known.At < KeepLookup)
        {
            return known.Addresses;
        }

        IPAddress[] addresses = [];
        try
        {
            addresses = Dns.GetHostAddresses(computer);
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            // not in DNS, remember that too
        }
        lookups[computer] = (DateTime.UtcNow, addresses);
        return addresses;
    }
}
