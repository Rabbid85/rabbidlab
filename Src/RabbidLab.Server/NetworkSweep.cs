using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;

namespace RabbidLab.Server;

/// <summary>how a scan pings, and if it asks devices about themselves</summary>
public sealed record ScanOptions(int Timeout = ScanSteps.DefaultTimeout, int Pings = 1, int Gap = 0, bool Deep = false);

/// <summary>a scan under way, the page draws its strips from this</summary>
internal sealed class ScanProgress
{
    public required string By { get; init; }
    public required DateTime Started { get; init; }
    public required List<NetRange> Ranges { get; init; }
    public required ScanOptions Options { get; init; }

    /// <summary>by CIDR, how many addresses are finished with</summary>
    public ConcurrentDictionary<string, int> Done { get; } = new();

    /// <summary>by CIDR, how many have had their turn, that's where the ping is</summary>
    public ConcurrentDictionary<string, int> At { get; } = new();

    /// <summary>addresses that answered</summary>
    public ConcurrentDictionary<string, byte> Up { get; } = new();

    /// <summary>addresses being pinged or asked right now</summary>
    public ConcurrentDictionary<string, byte> Busy { get; } = new();

    /// <summary>devices we're done asking</summary>
    public int Asked;

    public bool Identifying { get; set; }
}

/// <summary>pings every address of a scan and asks whatever answers what it is</summary>
internal sealed class NetworkSweep(
    INetProbe probe,
    DeviceQuestions questions,
    ScanProgress progress,
    Action<NetRange, NetFacts> keep,
    ILogger logger)
{
    private const int PingsAtOnce = 96;
    private const int QuestionsAtOnce = 24;

    // timers fire late, so a turn this close starts now
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(4);

    private readonly ScanOptions options = progress.Options;
    private readonly TimeSpan questionTime = TimeSpan.FromSeconds(progress.Options.Deep ? 10 : 6);
    private readonly ConcurrentBag<Task> asking = [];
    private readonly SemaphoreSlim questionRoom = new(QuestionsAtOnce);
    private readonly Lock arpGate = new();
    private Dictionary<string, string>? arp;
    private long arpRead;

    public async Task Run()
    {
        foreach (var range in progress.Ranges)
        {
            await PingRange(range);
        }
        AskLateOnes();

        progress.Identifying = true;
        await Task.WhenAll(asking);
    }

    private async Task PingRange(NetRange range)
    {
        progress.Done[range.Cidr] = 0;
        progress.At[range.Cidr] = 0;
        var room = new SemaphoreSlim(PingsAtOnce);
        var pings = new List<Task>();
        var began = Stopwatch.GetTimestamp();
        var turn = 0;

        foreach (var ip in Cidr.Addresses(range.Cidr))
        {
            await room.WaitAsync();
            var wait = (probe.Pace * turn) - Stopwatch.GetElapsedTime(began);
            if (wait > Soon)
            {
                await Task.Delay(wait);
            }
            turn++;
            progress.At[range.Cidr] = turn;
            pings.Add(PingAddress(range, ip, room));
        }
        await Task.WhenAll(pings);
    }

    private async Task PingAddress(NetRange range, IPAddress ip, SemaphoreSlim room)
    {
        var address = ip.ToString();
        progress.Busy[address] = 0;
        bool isUp;
        int? ms;
        int? ttl;
        try
        {
            (isUp, ms, ttl) = await Ping(ip);
            isUp = isUp || await probe.AnswersPort(ip, CancellationToken.None);
        }
        finally
        {
            progress.Busy.TryRemove(address, out _);
            progress.Done.AddOrUpdate(range.Cidr, 1, (_, done) => done + 1);
            room.Release();
        }

        // some block ping and every port, and still answer ARP
        if (isUp || Arp().ContainsKey(address))
        {
            StartAsking(range, ip, ms, ttl);
        }
    }

    private async Task<(bool Alive, int? Ms, int? Ttl)> Ping(IPAddress ip)
    {
        var wait = TimeSpan.FromMilliseconds(options.Timeout);
        var reply = await probe.Ping(ip, wait, CancellationToken.None);
        for (var sent = 1; sent < options.Pings && !reply.Alive; sent++)
        {
            await Task.Delay(options.Gap);
            reply = await probe.Ping(ip, wait, CancellationToken.None);
        }
        return reply;
    }

    // in ARP now, but not yet when it was their turn
    private void AskLateOnes()
    {
        var late = probe.Arp().Keys;
        foreach (var range in progress.Ranges)
        {
            foreach (var address in late.Where(ip => Cidr.Contains(range.Cidr, ip)))
            {
                StartAsking(range, IPAddress.Parse(address), null, null);
            }
        }
    }

    // while the pings go on, so it's on the page right away
    private void StartAsking(NetRange range, IPAddress ip, int? ms, int? ttl)
    {
        if (progress.Up.TryAdd(ip.ToString(), 0))
        {
            asking.Add(Ask(range, ip, ms, ttl));
        }
    }

    private async Task Ask(NetRange range, IPAddress ip, int? ms, int? ttl)
    {
        await questionRoom.WaitAsync();
        var address = ip.ToString();
        progress.Busy[address] = 0;
        var facts = questions.Start(ip, ms, ttl, Arp().GetValueOrDefault(address));
        using var limit = new CancellationTokenSource(questionTime);
        try
        {
            keep(range, await questions.Ask(facts, options.Deep, limit.Token).WaitAsync(questionTime));
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            keep(range, facts with { Mac = facts.Mac ?? Arp().GetValueOrDefault(address), RanOutOfTime = true });
        }
        catch (Exception e)
        {
            logger.LogDebug(e, "Could not identify {Ip}", address);
        }
        finally
        {
            progress.Busy.TryRemove(address, out _);
            Interlocked.Increment(ref progress.Asked);
            questionRoom.Release();
        }
    }

    // read again once a second at most
    private Dictionary<string, string> Arp()
    {
        lock (arpGate)
        {
            if (arp is null || Environment.TickCount64 - arpRead > 1000)
            {
                arp = probe.Arp();
                arpRead = Environment.TickCount64;
            }
            return arp;
        }
    }
}
