namespace RabbidLab.Server;

/// <summary>tests the service account every 15 minutes, and changes its password when that's ours to do</summary>
public sealed class ServiceAccountWatch(IServiceAccount account, ActivityLog log, TimeProvider clock, ILogger<ServiceAccountWatch> logger)
    : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    /// <summary>one round, the alert for a failing account goes by these log lines</summary>
    public async Task Look(CancellationToken stop)
    {
        try
        {
            var before = account.Health?.State;
            if (await account.Check(stop) is not { } now)
            {
                return;
            }

            if (now.State != "ok")
            {
                if (before != now.State)
                {
                    var detail = $"{now.Text} Active Directory pages are read-only until it is fixed in Settings, Active Directory.";
                    Record("ad.service.failed", "The Active Directory service account sign-in failed", "failed", detail);
                }

                return;
            }

            if (before is not null and not "ok")
            {
                Record("ad.service.ok", "The Active Directory service account signs in again", "ok");
            }

            if (account.PasswordDue(clock.GetUtcNow().UtcDateTime))
            {
                var next = await account.ChangePassword(stop);
                var detail = $"Changed every 30 days. Next change {next:yyyy-MM-dd}.";
                Record("ad.service.password", "Changed the Active Directory service account password", "ok", detail);
            }
        }
        catch (Exception e) when (e is ToolProblem or DirectoryProblem or LdapRefused)
        {
            logger.LogWarning("The service account check failed: {Message}", e.Message);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            // let the server start first
            await Task.Delay(TimeSpan.FromSeconds(20), clock, stop);
            using var timer = new PeriodicTimer(Every, clock);
            do
            {
                await Look(stop);
            }
            while (await timer.WaitForNextTickAsync(stop));
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    private void Record(string action, string title, string state, string? detail = null) =>
        log.Record(Product.Title, null, "users", action, title, state, detail);
}
