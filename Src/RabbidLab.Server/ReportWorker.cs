namespace RabbidLab.Server;

public sealed class ReportWorker(Reports reports, TimeProvider clock, ILogger<ReportWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), clock, stop);
            try
            {
                await reports.Tick(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "The scheduled Activity report could not be sent");
            }
        }
    }
}
