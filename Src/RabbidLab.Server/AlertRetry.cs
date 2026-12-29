namespace RabbidLab.Server;

/// <summary>its own loop, a dead mail server takes 30 seconds to say so</summary>
public sealed class AlertRetry(Alerts alerts, TimeProvider clock, ILogger<AlertRetry> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), clock, stop);
            try
            {
                await alerts.Retry(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Alerts that did not get through could not be sent again");
            }
        }
    }
}
