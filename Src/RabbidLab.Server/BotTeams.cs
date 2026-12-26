using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>A Teams channel, and the address its Workflows webhook gave. The address lets anybody post there, so it is kept like a token.</summary>
public sealed record BotHook(string Name, string Url);

/// <summary>Teams: posts through a Workflows webhook for each channel, so nothing has to reach this server from the internet. A webhook can only post, so there is nothing to edit or answer.</summary>
public sealed class TeamsPlatform(BotHttp http) : IBotPlatform
{
    private const int Most = 25;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Id => Bots.Teams;
    public string Name => "Teams";
    public IReadOnlyList<string> Can { get; } = [Bots.Notify];

    /// <summary>The channels as the one secret a bot has.</summary>
    public static string Write(IEnumerable<BotHook> hooks) => JsonSerializer.Serialize(hooks.Select(h => new BotHook((h.Name ?? "").Trim(), (h.Url ?? "").Trim())).Where(h => h.Name.Length + h.Url.Length > 0), Json);

    public static IReadOnlyList<BotHook> Read(string secret)
    {
        try
        {
            return JsonSerializer.Deserialize<List<BotHook>>(secret, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public Task<BotFound> Check(string token, CancellationToken stop)
    {
        var hooks = Read(token);
        if (hooks.Count is 0 or > Most)
        {
            throw new BotProblem(hooks.Count == 0 ? "Add a channel and its webhook address." : $"There can be up to {Most} channels.");
        }
        foreach (var h in hooks)
        {
            if (h.Name.Length is 0 or > 80)
            {
                throw new BotProblem(h.Name.Length == 0 ? "Type the name of each channel." : "A channel name can be up to 80 characters.");
            }
            if (Channels.Check(Bots.Teams, h.Url) is { } why)
            {
                throw new BotProblem($"{h.Name}: {why}");
            }
        }
        if (hooks.GroupBy(h => h.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
        {
            throw new BotProblem($"{twice.Key} is there twice.");
        }
        return Task.FromResult(new BotFound("Teams", [new BotServer(Bots.Teams, string.Join(", ", hooks.Select(h => h.Name)), [.. hooks.Select(h => new BotPlace(h.Name, h.Name))])], ""));
    }

    public IBotLine Open(string bot, string token, Bots bots) => new TeamsLine(Read(token), http);
}

public sealed class TeamsLine(IReadOnlyList<BotHook> hooks, BotHttp http) : IBotLine
{
    public bool Online { get; private set; }
    public string? Problem => hooks.Count == 0 ? "The webhook addresses could not be read. Add the channels again." : null;

    public Task Start(CancellationToken stop)
    {
        Online = Problem is null;
        return Problem is { } why ? throw new BotProblem(why) : Task.CompletedTask;
    }

    public IReadOnlyList<BotChannel> Channels() => [.. hooks.Select(h => new BotChannel(h.Name, h.Name, "", "", null))];

    public async Task<string> Post(string channel, BotMessage message)
    {
        var to = hooks.FirstOrDefault(h => h.Name == channel) ?? throw new BotProblem("That channel is no longer in the list.");
        try
        {
            using var answer = await http.Client.PostAsJsonAsync(to.Url, Card(message));
            return answer.IsSuccessStatusCode ? "" : throw new BotProblem($"Teams did not accept the post for {to.Name} (HTTP {(int) answer.StatusCode}). Check the workflow in that channel, or give it a new webhook address.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new BotProblem($"The webhook address of {to.Name} could not be reached.");
        }
    }

    // The Adaptive Card a Workflows webhook expects.
    private static object Card(BotMessage m) => new
    {
        type = "message",
        attachments = new[]
        {
            new
            {
                contentType = "application/vnd.microsoft.card.adaptive",
                content = new Dictionary<string, object>
                {
                    ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
                    ["type"] = "AdaptiveCard",
                    ["version"] = "1.4",
                    ["body"] = m.Text.Split('\n').Where(l => l.Length > 0).Select(l => (object) new { type = "TextBlock", text = l, wrap = true, spacing = "Small" })
                        .Prepend(new { type = "TextBlock", text = m.Title, weight = "Bolder", size = "Medium", wrap = true, color = m.Tone switch { "ok" => "Good", "bad" => "Attention", "warn" => "Warning", _ => "Default" } }).ToArray(),
                },
            },
        },
    };

    public Task Edit(string channel, string post, BotMessage message) => throw new BotProblem("A Teams bot cannot change a post.");

    public Task Delete(string channel, string post) => throw new BotProblem("A Teams bot cannot delete a post.");

    public ValueTask DisposeAsync()
    {
        Online = false;
        return ValueTask.CompletedTask;
    }
}
