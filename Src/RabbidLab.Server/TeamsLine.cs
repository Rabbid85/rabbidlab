namespace RabbidLab.Server;

/// <summary>a Teams bot, which can only post</summary>
public sealed class TeamsLine(IReadOnlyList<BotHook> hooks, BotHttp http) : IBotLine
{
    public bool Online { get; private set; }

    public string? Problem => hooks.Count == 0 ? "The webhook addresses could not be read. Add the channels again." : null;

    public Task Start(CancellationToken stop)
    {
        Online = Problem is null;
        return Problem is { } why ? throw new BotProblem(why) : Task.CompletedTask;
    }

    public IReadOnlyList<BotChannel> Channels() =>
        [.. hooks.Select(hook => new BotChannel(hook.Name, hook.Name, Category: "", See: "", Why: null))];

    public async Task<string> Post(string channel, BotMessage message)
    {
        var hook = hooks.FirstOrDefault(hook => hook.Name == channel)
            ?? throw new BotProblem("That channel is no longer in the list.");
        try
        {
            using var answer = await http.Client.PostAsJsonAsync(hook.Url, Card(message));
            if (!answer.IsSuccessStatusCode)
            {
                throw new BotProblem($"Teams did not accept the post for {hook.Name} (HTTP {(int) answer.StatusCode}). Check the workflow in that channel, or give it a new webhook address.");
            }

            // a webhook doesn't say which post it made
            return "";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new BotProblem($"The webhook address of {hook.Name} could not be reached.");
        }
    }

    // the Adaptive Card a Workflows webhook expects
    private static object Card(BotMessage message)
    {
        var title = new
        {
            type = "TextBlock",
            text = message.Title,
            weight = "Bolder",
            size = "Medium",
            wrap = true,
            color = ColorOf(message.Tone),
        };
        var lines = message.Text.Split('\n').Where(line => line.Length > 0).Select(line => new
        {
            type = "TextBlock",
            text = line,
            wrap = true,
            spacing = "Small",
        });
        object[] body = [title, .. lines];
        var card = new Dictionary<string, object>
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.4",
            ["body"] = body,
        };
        var attachment = new { contentType = "application/vnd.microsoft.card.adaptive", content = card };
        return new { type = "message", attachments = new[] { attachment } };
    }

    private static string ColorOf(string tone) => tone switch
    {
        "ok" => "Good",
        "bad" => "Attention",
        "warn" => "Warning",
        _ => "Default",
    };

    public Task Edit(string channel, string post, BotMessage message) => throw new BotProblem("A Teams bot cannot change a post.");

    public Task Delete(string channel, string post) => throw new BotProblem("A Teams bot cannot delete a post.");

    public ValueTask DisposeAsync()
    {
        Online = false;
        return ValueTask.CompletedTask;
    }
}
