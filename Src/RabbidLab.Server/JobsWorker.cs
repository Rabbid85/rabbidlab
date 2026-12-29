namespace RabbidLab.Server;

/// <summary>moves the jobs along every half minute, or sooner when a computer reports back</summary>
public sealed class JobsWorker(JobRunner runner, DeviceJobs devices, NetworkScan network, ILogger<JobsWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        devices.Ended += (_, _) => runner.Poke();
        network.Ended += runner.Poke;

        while (!stop.IsCancellationRequested)
        {
            try
            {
                devices.Sweep();
                runner.Tick();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Running jobs failed");
            }

            try
            {
                await runner.Rest(TimeSpan.FromSeconds(30), stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
