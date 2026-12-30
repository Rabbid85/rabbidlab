using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>Slack said no. Code is its own word for why</summary>
public sealed class SlackRefused(string code) : Exception(code)
{
    public string Code => Message;

    /// <summary>the token itself is dead, so nothing works until it is replaced</summary>
    public bool IsToken => Code is "invalid_auth" or "not_authed" or "token_revoked" or "token_expired" or "account_inactive";

    /// <summary>the same in words for the page</summary>
    public string Explain() => Code switch
    {
        _ when IsToken => "Slack does not accept this token. Copy the bot token again from the Slack app, under OAuth & Permissions.",
        "missing_scope" => "The Slack app needs more permissions. Under OAuth & Permissions, add the bot scopes chat:write, channels:read and groups:read, then install the app again.",
        "not_in_channel" => "The bot is not in that channel. Invite it there in Slack first.",
        "channel_not_found" or "is_archived" => "That channel no longer exists.",
        "message_not_found" => "That post no longer exists.",
        "ratelimited" or "rate_limited" => "Slack is getting too many posts. Try again in a minute.",
        _ => $"Slack refused it: {Code}.",
    };
}

/// <summary>Slack's Web API with one bot token</summary>
public sealed class SlackApi(BotHttp http, string token)
{
    private const int MostChannels = 2000;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    // what the token may do, from the last answer
    private string[] scopes = [];

    /// <summary>reads take a form, not JSON</summary>
    public Task<JsonElement> Read(string method, CancellationToken stop, Dictionary<string, string>? form = null) =>
        Ask(method, () => new FormUrlEncodedContent(form ?? []), stop);

    /// <summary>JSON, because posts have attachments</summary>
    public Task<JsonElement> Send(string method, object body, CancellationToken stop) =>
        Ask(method, () => JsonContent.Create(body), stop);

    private async Task<JsonElement> Ask(string method, Func<HttpContent> content, CancellationToken stop)
    {
        for (var isRetry = false; ; isRetry = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://slack.com/api/" + method);
            request.Content = content();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var answer = await http.Client.SendAsync(request, stop);

            if (answer.StatusCode != HttpStatusCode.TooManyRequests)
            {
                return await ReadAnswer(answer, stop);
            }
            if (isRetry || answer.Headers.RetryAfter?.Delta is not { } wait || wait > LongestWait)
            {
                throw new SlackRefused("ratelimited");
            }
            await Task.Delay(wait, stop);
        }
    }

    private async Task<JsonElement> ReadAnswer(HttpResponseMessage answer, CancellationToken stop)
    {
        answer.EnsureSuccessStatusCode();
        if (answer.Headers.TryGetValues("X-OAuth-Scopes", out var given))
        {
            scopes = string.Join(',', given).Split(',', StringSplitOptions.TrimEntries);
        }

        var said = await answer.Content.ReadFromJsonAsync<JsonElement>(stop);
        if (IsTrue(said, "ok"))
        {
            return said;
        }

        var code = Text(said, "error");
        throw new SlackRefused(code.Length > 0 ? code : "no reason given");
    }

    /// <summary>the channels the bot can see, private ones only when it may read them</summary>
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
        var channels = new List<BotChannel>();
        var next = "";
        do
        {
            var form = new Dictionary<string, string>
            {
                ["types"] = types,
                ["exclude_archived"] = "true",
                ["limit"] = "200",
            };
            if (next.Length > 0)
            {
                form["cursor"] = next;
            }

            var page = await Read("conversations.list", stop, form);
            channels.AddRange(page.GetProperty("channels").EnumerateArray().Select(ReadChannel));
            next = page.TryGetProperty("response_metadata", out var more) ? Text(more, "next_cursor") : "";
        }
        while (next.Length > 0 && channels.Count < MostChannels);
        return [.. channels.OrderBy(channel => channel.Name)];
    }

    private BotChannel ReadChannel(JsonElement channel)
    {
        var name = Text(channel, "name");
        var isPrivate = IsTrue(channel, "is_private");
        var canPost = IsTrue(channel, "is_member") || (!isPrivate && scopes.Contains("chat:write.public"));
        return new BotChannel(
            Text(channel, "id"),
            name,
            Category: "",
            isPrivate ? "Members of the channel" : "Everyone",
            canPost ? null : $"The bot is not in #{name}. Invite it there in Slack first.");
    }

    /// <summary>empty when it isn't there</summary>
    public static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
