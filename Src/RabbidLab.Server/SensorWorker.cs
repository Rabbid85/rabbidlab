namespace RabbidLab.Server;

public sealed class SensorWorker(Sensors sensors, ILogger<SensorWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                await Round(stop);
                await Task.Delay(TimeSpan.FromSeconds(5), stop);
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
        finally
        {
            sensors.Flush();
        }
    }

    private async Task Round(CancellationToken stop)
    {
        try
        {
            await sensors.Tick(stop);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "A round of sensor checks failed");
        }
    }
}
