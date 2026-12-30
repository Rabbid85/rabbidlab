namespace RabbidLab.Server;

/// <summary>the web requests bots make themselves: to Slack, to Teams, and for their picture in Discord</summary>
public sealed class BotHttp(HttpMessageHandler? handler = null)
{
    public HttpClient Client { get; } = new(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };
}
