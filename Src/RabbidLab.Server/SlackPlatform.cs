using System.Text.Json;

namespace RabbidLab.Server;

public sealed class SlackPlatform(BotHttp http, TimeProvider clock, ILogger<SlackPlatform> log) : IBotPlatform
{
    public string Id => Bots.Slack;
    public string Name => "Slack";
    public IReadOnlyList<string> Can { get; } = [Bots.Notify, Bots.PostsFeature];

    public Task<BotFound> Check(string token, CancellationToken stop)
    {
        if (!token.StartsWith("xoxb-", StringComparison.Ordinal))
        {
            throw new BotProblem("This is not a Slack bot token. It starts with xoxb-.");
        }

        return Try(async () =>
        {
            var api = new SlackApi(http, token);
            var me = await api.Read("auth.test", stop);
            var channels = await api.Channels(stop);
            var places = channels.Select(channel => new BotPlace(channel.Id, channel.Name, channel.Why));
            var server = new BotServer(SlackApi.Text(me, "team_id"), SlackApi.Text(me, "team"), [.. places]);
            return new BotFound(SlackApi.Text(me, "user"), [server], Invite: "");
        });
    }

    public IBotLine Open(string bot, string token, Bots bots) => new SlackLine(new SlackApi(http, token), clock, log);

    /// <summary>run it, and say what went wrong at Slack in words for the page</summary>
    public static async Task<T> Try<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (SlackRefused e)
        {
            throw new BotProblem(e.Explain());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new BotProblem("Slack could not be reached. Try again.");
        }
    }
}
