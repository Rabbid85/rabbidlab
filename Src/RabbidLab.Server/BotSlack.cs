using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>The web requests bots make to Slack and Teams.</summary>
public sealed class BotHttp(HttpMessageHandler? handler = null)
{
    public HttpClient Client { get; } = new(handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) }) { Timeout = TimeSpan.FromSeconds(20) };
}

/// <summary>Slack said no. Code is its own word for why.</summary>
public sealed class SlackRefused(string code) : Exception(code)
{
    public string Code => code;

    /// <summary>The token itself no longer works, so nothing will until it is replaced.</summary>
    public bool Token => code is "invalid_auth" or "not_authed" or "token_revoked" or "token_expired" or "account_inactive";

    public string Say() => code switch
    {
        _ when Token => "Slack does not accept this token. Copy the bot token again from the Slack app, under OAuth & Permissions.",
        "missing_scope" => "The Slack app needs more permissions. Under OAuth & Permissions, add the bot scopes chat:write, channels:read and groups:read, then install the app again.",
        "not_in_channel" => "The bot is not in that channel. Invite it there in Slack first.",
        "channel_not_found" or "is_archived" => "That channel no longer exists.",
        "message_not_found" => "That post no longer exists.",
        "ratelimited" or "rate_limited" => "Slack is getting too many posts. Try again in a minute.",
        _ => $"Slack refused it: {code}.",
    };
}

/// <summary>Slack's Web API, with one bot token.</summary>
public sealed class SlackApi(BotHttp http, string token)
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    /// <summary>The permissions the token has, as the last answer listed them.</summary>
    public string Scopes { get; private set; } = "";

    /// <summary>A form for reads, JSON for posts, which have attachments.</summary>
    public async Task<JsonElement> Ask(string method, object? body, IReadOnlyDictionary<string, string>? form, CancellationToken stop)
    {
        for (var again = false; ; again = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://slack.com/api/" + method) { Content = body is null ? new FormUrlEncodedContent(form ?? new Dictionary<string, string>()) : JsonContent.Create(body) };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var answer = await http.Client.SendAsync(request, stop);
            if (answer.StatusCode == HttpStatusCode.TooManyRequests)
            {
                if (!again && answer.Headers.RetryAfter?.Delta is { } wait && wait <= LongestWait)
                {
                    await Task.Delay(wait, stop);
                    continue;
                }
                throw new SlackRefused("ratelimited");
            }
            answer.EnsureSuccessStatusCode();
            if (answer.Headers.TryGetValues("X-OAuth-Scopes", out var scopes))
            {
                Scopes = string.Join(',', scopes);
            }
            var said = await answer.Content.ReadFromJsonAsync<JsonElement>(stop);
            return said.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True ? said : throw new SlackRefused(Word(said, "error") is { Length: > 0 } code ? code : "no reason given");
        }
    }

    public static string Word(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    /// <summary>The channels the bot can see. Private ones only when it may read them.</summary>
    public async Task<IReadOnlyList<BotChannel>> Channels(CancellationToken stop)
    {
        try
        {
            return await Channels("public_channel,private_channel", stop);
        }
        catch (SlackRefused e) when (e.Code == "missing_scope")
        {
            return await Channels("public_channel", stop);
        }
    }

    private async Task<IReadOnlyList<BotChannel>> Channels(string types, CancellationToken stop)
    {
        var all = new List<BotChannel>();
        var next = "";
        do
        {
            var form = new Dictionary<string, string> { ["types"] = types, ["exclude_archived"] = "true", ["limit"] = "200" };
            if (next.Length > 0)
            {
                form["cursor"] = next;
            }
            var said = await Ask("conversations.list", null, form, stop);
            foreach (var c in said.GetProperty("channels").EnumerateArray())
            {
                var (name, hidden) = (Word(c, "name"), Yes(c, "is_private"));
                var may = Yes(c, "is_member") || (!hidden && Scopes.Split(',', StringSplitOptions.TrimEntries).Contains("chat:write.public"));
                all.Add(new BotChannel(Word(c, "id"), name, "", hidden ? "Members of the channel" : "Everyone", may ? null : $"The bot is not in #{name}. Invite it there in Slack first."));
            }
            next = said.TryGetProperty("response_metadata", out var more) ? Word(more, "next_cursor") : "";
        }
        while (next.Length > 0 && all.Count < 2000);
        return [.. all.OrderBy(c => c.Name)];
    }

    private static bool Yes(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

public sealed class SlackPlatform(BotHttp http, TimeProvider clock, ILogger<SlackPlatform> log) : IBotPlatform
{
    public string Id => Bots.Slack;
    public string Name => "Slack";
    public IReadOnlyList<string> Can { get; } = [Bots.Notify, Bots.PostsFeature];

    public async Task<BotFound> Check(string token, CancellationToken stop)
    {
        if (!token.StartsWith("xoxb-", StringComparison.Ordinal))
        {
            throw new BotProblem("This is not a Slack bot token. It starts with xoxb-.");
        }
        var api = new SlackApi(http, token);
        return await Asked(async () =>
        {
            var me = await api.Ask("auth.test", null, null, stop);
            var channels = await api.Channels(stop);
            return new BotFound(SlackApi.Word(me, "user"), [new BotServer(SlackApi.Word(me, "team_id"), SlackApi.Word(me, "team"), [.. channels.Select(c => new BotPlace(c.Id, c.Name, c.Why))])], "");
        });
    }

    public IBotLine Open(string bot, string token, Bots bots) => new SlackLine(new SlackApi(http, token), clock, log);

    /// <summary>What went wrong at Slack, said for the page.</summary>
    public static async Task<T> Asked<T>(Func<Task<T>> work)
    {
        try
        {
            return await work();
        }
        catch (SlackRefused e)
        {
            throw new BotProblem(e.Say());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new BotProblem("Slack could not be reached. Try again.");
        }
    }
}

/// <summary>A Slack bot. It only posts, so it needs no connection that stays open: online means Slack accepted its token.</summary>
public sealed class SlackLine(SlackApi api, TimeProvider clock, ILogger log) : IBotLine
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);
    private readonly CancellationTokenSource closed = new();
    private IReadOnlyList<BotChannel> channels = [];
    private DateTimeOffset read;
    private int reading;

    public bool Online { get; private set; }
    public string? Problem { get; private set; }

    public Task Start(CancellationToken stop) => Do(async () =>
    {
        await api.Ask("auth.test", null, null, stop);
        channels = await api.Channels(stop);
        (read, Online) = (clock.GetUtcNow(), true);
        return true;
    });

    /// <summary>As last read. Older than a minute, they are read again for next time.</summary>
    public IReadOnlyList<BotChannel> Channels()
    {
        if (clock.GetUtcNow() - read > Fresh && Interlocked.Exchange(ref reading, 1) == 0)
        {
            read = clock.GetUtcNow();
            _ = Task.Run(async () =>
            {
                try
                {
                    channels = await Do(() => api.Channels(closed.Token));
                }
                catch (BotProblem e)
                {
                    log.LogWarning("The Slack channels could not be read: {Why}", e.Message);
                }
                finally
                {
                    reading = 0;
                }
            });
        }
        return channels;
    }

    private string Channel(string channel) => channels.FirstOrDefault(c => c.Id == channel) is not { } c ? throw new BotProblem("That channel no longer exists.") : c.Why is { } why ? throw new BotProblem(why) : c.Id;

    // Slack reads <!channel> and links from &, < and >: written as text instead.
    private static string Text(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static object[] Card(BotMessage m) =>
    [
        new { fallback = Text(m.Title.Length > 0 ? m.Title : m.Text), color = m.Tone switch { "ok" => "#3DDC97", "bad" => "#ED5565", "warn" => "#F0B455", _ => "#9B59FF" }, title = Text(m.Title), text = Text(m.Text) },
    ];

    public Task<string> Post(string channel, BotMessage message) => Do(async () => SlackApi.Word(await api.Ask("chat.postMessage", new { channel = Channel(channel), attachments = Card(message) }, null, closed.Token), "ts"));

    public Task Edit(string channel, string post, BotMessage message) => Do(() => api.Ask("chat.update", new { channel, ts = post, attachments = Card(message) }, null, closed.Token));

    public Task Delete(string channel, string post) => Do(async () =>
    {
        try
        {
            await api.Ask("chat.delete", new { channel, ts = post }, null, closed.Token);
        }
        catch (SlackRefused e) when (e.Code == "message_not_found")
        {
            // Deleted in Slack already.
        }
        return true;
    });

    private Task<T> Do<T>(Func<Task<T>> work) => SlackPlatform.Asked(async () =>
    {
        try
        {
            return await work();
        }
        catch (SlackRefused e) when (e.Token)
        {
            (Online, Problem) = (false, e.Say());
            throw;
        }
    });

    public ValueTask DisposeAsync()
    {
        Online = false;
        closed.Cancel();
        return ValueTask.CompletedTask;
    }
}
