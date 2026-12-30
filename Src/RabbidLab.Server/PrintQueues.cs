namespace RabbidLab.Server;

/// <summary>a queue as we last read it</summary>
public sealed record QueueRead(string Share, string Printer, string Server, List<PrintJob> Jobs, string? Problem, DateTime At);

/// <summary>the queues of every printer the print servers share</summary>
public sealed class PrintQueues(
    IPrintQueueProbe probe,
    PrintServers servers,
    PrintHistory history,
    IServiceLogin service,
    TimeProvider clock)
{
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(4);

    private const int AtOnce = 6;

    private readonly Dictionary<string, QueueRead> lastReads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock gate = new();

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>only printers we already know, the page can't send us anywhere else</summary>
    public SharedPrinter? Find(string? share) =>
        servers.Known().Printers.FirstOrDefault(p => string.Equals(p.Share, share?.Trim(), StringComparison.OrdinalIgnoreCase));

    public async Task<QueueRead> Read(SharedPrinter printer)
    {
        lock (gate)
        {
            if (lastReads.TryGetValue(printer.Share, out var last) && Now - last.At < Fresh)
            {
                return last;
            }
        }

        var (jobs, problem) = await Task.Run(() => probe.Read(printer.Share));
        var read = new QueueRead(printer.Share, printer.Name, printer.Server, [.. jobs.OrderBy(j => j.Position)], problem, Now);
        lock (gate)
        {
            lastReads[printer.Share] = read;
        }

        if (problem is null)
        {
            servers.Update(printer.Share, p => p with { Jobs = jobs.Count });
        }
        return read;
    }

    public async Task<List<QueueRead>> ReadAll()
    {
        var printers = servers.Known().Printers;
        using var limit = new SemaphoreSlim(AtOnce);
        var reads = await Task.WhenAll(printers.Select(async printer =>
        {
            await limit.WaitAsync();
            try
            {
                return await Read(printer);
            }
            finally
            {
                limit.Release();
            }
        }));
        return [.. reads];
    }

    /// <summary>null for every job that worked, or why it didn't</summary>
    public async Task<Dictionary<int, string?>> ChangeJobs(SharedPrinter printer, IReadOnlyList<int> ids, string action, string by)
    {
        var login = Login();
        var before = (await Read(printer)).Jobs;
        var results = await Task.Run(() => probe.ChangeJobs(printer.Share, [.. ids.Distinct()], action, login));
        Forget(printer);

        // the server only logs what it printed, so cancelled ones are on us
        if (action == "cancel")
        {
            var cancelled = before.Where(job => results.TryGetValue(job.Id, out var problem) && problem is null);
            history.Add(cancelled.Select(job => new PrintedJob(
                Now,
                printer.Server,
                printer.Name,
                job.Document,
                job.Owner,
                job.Computer,
                job.Pages,
                $"Cancelled by {PersonName.Shown(by)}")));
        }
        return results;
    }

    /// <summary>pause, resume or purge. The answer is why not</summary>
    public async Task<string?> ChangePrinter(SharedPrinter printer, string action)
    {
        var login = Login();
        var problem = await Task.Run(() => probe.ChangePrinter(printer.Share, action, login));
        Forget(printer);
        if (problem is null && action != "purge")
        {
            servers.Update(printer.Share, p => p with { Status = action == "pause" ? "Paused" : null });
        }
        return problem;
    }

    private (string Username, string Password) Login() => service.Login() ?? throw new ToolProblem(
        "The Active Directory service account is not configured. Configure it first, then give it Manage documents on the printers.",
        StatusCodes.Status409Conflict);

    private void Forget(SharedPrinter printer)
    {
        lock (gate)
        {
            lastReads.Remove(printer.Share);
        }
    }
}
