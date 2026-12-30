using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>asks for the newest version at start and every 12 hours. The page and the engine ask too, the next one counts from the last</summary>
public sealed class GitHubChecks(IUpdateSource source, GitHubOptions options, ILogger<GitHubChecks> log) : BackgroundService
{
    private static readonly TimeSpan ShortestWait = TimeSpan.FromMinutes(1);

    /// <summary>when to ask next</summary>
    public static DateTime Due(IUpdateSource source, GitHubOptions options)
    {
        if (source.CheckedAt is not { } checkedAt)
        {
            return DateTime.MinValue;
        }

        return checkedAt + (source.Problem is null ? options.CheckEvery : options.RetryEvery);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        // GitHub can be slow, the server shouldn't wait for it to start
        await Task.Yield();
        while (!stop.IsCancellationRequested)
        {
            if (DateTime.UtcNow >= Due(source, options))
            {
                await Check(stop);
            }

            // somebody else can have asked meanwhile, then it's due later
            var wait = Due(source, options) - DateTime.UtcNow;
            try
            {
                await Task.Delay(wait < ShortestWait ? ShortestWait : wait, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task Check(CancellationToken stop)
    {
        try
        {
            await source.Check(stop);
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            log.LogError(e, "Asking GitHub for the newest version failed");
        }
    }
}

public static class UpdatesSetup
{
    public static void AddUpdates(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddSingleton<GitHubOptions>();
        services.AddHttpClient("updates", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbidLab/{Product.Version}");
        });
        services.AddSingleton<IUpdateSource, GitHubUpdateSource>();
        services.AddHostedService<GitHubChecks>();
    }
}
