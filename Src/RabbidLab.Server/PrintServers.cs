namespace RabbidLab.Server;

/// <summary>a server that shares printers, or couldn't be asked</summary>
public sealed record PrintServerSeen(
    string Server,
    string Host,
    int Printers,
    string? Problem,
    DateTime At);

/// <summary>what's known right now. Answered has every server that said something, also the ones without printers</summary>
public sealed record PrintScan(
    List<SharedPrinter> Printers,
    List<PrintServerSeen> Servers,
    DateTime? At,
    bool Scanning,
    HashSet<string> Answered);

/// <summary>asks the servers in AD which printers they share. Always as the computer account, never the service account</summary>
public sealed partial class PrintServers(IPrintServerProbe probe, TimeProvider? clock = null)
{
    private const int AtOnce = 6;
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(6);
    private static readonly TimeSpan RefreshGap = TimeSpan.FromMinutes(1);

    // an answer after that still counts, nobody waits for it
    private static readonly TimeSpan LongestScan = TimeSpan.FromSeconds(90);

    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Lock gate = new();
    private readonly Dictionary<string, (PrintServerSeen Seen, List<SharedPrinter> Printers)> answers = new(StringComparer.OrdinalIgnoreCase);
    private DateTime? finished;
    private Task? running;

    /// <summary>how long a read waits for a running scan</summary>
    public TimeSpan Wait { get; init; } = TimeSpan.FromSeconds(8);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>what the last scan found, nothing is asked</summary>
    public (List<SharedPrinter> Printers, List<PrintServerSeen> Servers) Known()
    {
        lock (gate)
        {
            var servers = answers.Values.Select(answer => answer.Seen).Where(server => server.Printers > 0);
            return ([.. AllPrinters()], [.. servers]);
        }
    }

    /// <summary>the printers' own addresses in the last scan, nothing is asked</summary>
    public List<string> Addresses()
    {
        lock (gate)
        {
            return [.. AllPrinters().Select(printer => printer.Ip).OfType<string>().Distinct()];
        }
    }

    /// <summary>a queue was read or paused just now, the answers here can be hours old</summary>
    public void Update(string share, Func<SharedPrinter, SharedPrinter> change)
    {
        lock (gate)
        {
            foreach (var (_, printers) in answers.Values)
            {
                var index = printers.FindIndex(printer => string.Equals(printer.Share, share, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    printers[index] = change(printers[index]);
                }
            }
        }
    }

    /// <summary>starts a scan when the last one is too old, then gives what there is</summary>
    public async Task<PrintScan> Read(Func<Task<List<AdServer>>> candidates, bool again, CancellationToken stop)
    {
        if (StartScan(again) is { } scan)
        {
            await Run(scan, candidates);
        }

        Task? scanning;
        lock (gate)
        {
            scanning = running;
        }

        if (scanning is not null)
        {
            await Task.WhenAny(scanning, Task.Delay(Wait, stop));
        }

        lock (gate)
        {
            return Current();
        }
    }

    // null when one is running or the last one is still good
    private TaskCompletionSource? StartScan(bool again)
    {
        lock (gate)
        {
            var isDue = finished is not { } last || Now - last > (again ? RefreshGap : KeepFor);
            if (running is not null || !isDue)
            {
                return null;
            }

            var scan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            running = scan.Task;
            return scan;
        }
    }

    private async Task Run(TaskCompletionSource scan, Func<Task<List<AdServer>>> candidates)
    {
        List<AdServer> servers;
        try
        {
            // not in the background, it's read as the person asking
            servers = await candidates();
        }
        catch
        {
            lock (gate)
            {
                running = null;
            }

            scan.TrySetResult();
            throw;
        }

        _ = Task.Run(() => Scan(scan, servers), CancellationToken.None);
    }

    private async Task Scan(TaskCompletionSource scan, List<AdServer> servers)
    {
        try
        {
            ForgetOthers(servers);
            await AskAll(servers);
        }
        finally
        {
            lock (gate)
            {
                finished = Now;
                running = null;
            }

            scan.TrySetResult();
        }
    }

    // the ones still in AD keep their last answer until the new one is in
    private void ForgetOthers(List<AdServer> servers)
    {
        var names = servers.Select(server => server.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (gate)
        {
            foreach (var gone in answers.Keys.Where(name => !names.Contains(name)).ToList())
            {
                answers.Remove(gone);
            }
        }
    }

    private async Task AskAll(List<AdServer> servers)
    {
        // not disposed, a server that answers too late still gives its slot back
        var slots = new SemaphoreSlim(AtOnce);
        var asked = servers.Select(async server =>
        {
            await slots.WaitAsync();
            try
            {
                await Ask(server);
            }
            finally
            {
                slots.Release();
            }
        });
        await Task.WhenAny(Task.WhenAll(asked), Task.Delay(LongestScan));
    }

    private async Task Ask(AdServer server)
    {
        PrintServerAnswer answer;
        try
        {
            answer = await Task.Run(() => probe.Ask(server));
        }
        catch (Exception e)
        {
            answer = new([], e.Message);
        }

        lock (gate)
        {
            var seen = new PrintServerSeen(server.Name, server.Host, answer.Printers.Count, answer.Problem, Now);
            answers[server.Name] = (seen, answer.Printers);
        }
    }

    private PrintScan Current()
    {
        var seen = answers.Values.Select(answer => answer.Seen).ToList();
        var worthShowing = seen
            .Where(server => server.Printers > 0 || server.Problem is not null)
            .OrderByDescending(server => server.Printers)
            .ThenBy(server => server.Server, StringComparer.OrdinalIgnoreCase);
        var answered = seen.Where(server => server.Problem is null).Select(server => server.Server);
        return new PrintScan(
            [.. AllPrinters().OrderBy(printer => printer.Name, StringComparer.OrdinalIgnoreCase)],
            [.. worthShowing],
            finished,
            running is not null,
            answered.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    private IEnumerable<SharedPrinter> AllPrinters() => answers.Values.SelectMany(answer => answer.Printers);
}
