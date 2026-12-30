namespace RabbidLab.Server;

/// <summary>checks the devices of watched scan jobs every 15 minutes, and reads the toner of the printers</summary>
public sealed class NetworkWatch(Jobs jobs, NetworkScan scan, PrinterDevices printers, ILogger<NetworkWatch> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Every, stop);
                await CheckAll(stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Could not check the watched network devices");
            }
        }
    }

    public async Task CheckAll(CancellationToken stop)
    {
        var watched = ScanSteps.Of(jobs.Scanning().Where(job => job.On))
            .Where(step => step.Watch)
            .SelectMany(step => step.Targets)
            .Select(target => target.Cidr)
            .ToHashSet();
        var online = await scan.Check(watched, stop);
        if (online.Count == 0)
        {
            return;
        }

        var (answers, _) = await printers.Read(online.Select(printer => printer.Ip), again: false, stop);
        foreach (var printer in online)
        {
            if (answers.FirstOrDefault(a => a.Ip == printer.Ip) is { Answered: true } answer)
            {
                scan.Supplies(printer.Id, answer.Supplies);
            }
        }
    }
}
