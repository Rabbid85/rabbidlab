using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>a Teams channel and its webhook address. Anybody with the address can post, so it is kept like a token</summary>
public sealed record BotHook(string Name, string Url);

/// <summary>Teams has a Workflows webhook for each channel, so nothing has to reach this server. A webhook can only post</summary>
public sealed class TeamsPlatform(BotHttp http) : IBotPlatform
{
    private const int MostChannels = 25;
    private const int LongestName = 80;

    public string Id => Bots.Teams;
    public string Name => "Teams";
    public IReadOnlyList<string> Can { get; } = [Bots.Notify];

    /// <summary>the channels as the one secret a bot has, without empty rows</summary>
    public static string Write(IEnumerable<BotHook> hooks)
    {
        var filled = hooks
            .Select(hook => new BotHook((hook.Name ?? "").Trim(), (hook.Url ?? "").Trim()))
            .Where(hook => hook.Name.Length + hook.Url.Length > 0);
        return JsonSerializer.Serialize(filled, JsonStyle.Compact);
    }

    public static IReadOnlyList<BotHook> Read(string secret)
    {
        try
        {
            return JsonSerializer.Deserialize<List<BotHook>>(secret, JsonStyle.Compact) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public Task<BotFound> Check(string token, CancellationToken stop)
    {
        var hooks = Read(token);
        if (ProblemOf(hooks) is { } problem)
        {
            throw new BotProblem(problem);
        }

        var names = string.Join(", ", hooks.Select(hook => hook.Name));
        var server = new BotServer(Bots.Teams, names, [.. hooks.Select(hook => new BotPlace(hook.Name, hook.Name))]);
        return Task.FromResult(new BotFound("Teams", [server], Invite: ""));
    }

    private static string? ProblemOf(IReadOnlyList<BotHook> hooks)
    {
        if (hooks.Count == 0)
        {
            return "Add a channel and its webhook address.";
        }
        if (hooks.Count > MostChannels)
        {
            return $"There can be up to {MostChannels} channels.";
        }
        if (hooks.Select(ProblemOf).FirstOrDefault(why => why is not null) is { } problem)
        {
            return problem;
        }

        var twice = hooks.GroupBy(hook => hook.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(same => same.Count() > 1);
        return twice is null ? null : $"{twice.Key} is there twice.";
    }

    private static string? ProblemOf(BotHook hook)
    {
        if (hook.Name.Length == 0)
        {
            return "Type the name of each channel.";
        }
        if (hook.Name.Length > LongestName)
        {
            return $"A channel name can be up to {LongestName} characters.";
        }
        return Channels.Check(Bots.Teams, hook.Url) is { } why ? $"{hook.Name}: {why}" : null;
    }

    public IBotLine Open(string bot, string token, Bots bots) => new TeamsLine(Read(token), http);
}
