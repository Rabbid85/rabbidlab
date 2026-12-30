using System.Collections.Concurrent;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>a pretend Discord with two servers, and what the bots were asked to do in them</summary>
public sealed class FakeBotPlatform : IBotPlatform
{
    public const string Good = "good-token";

    public const string Homeless = "new-bot-token-as-long-as-a-real-one-from-discord";

    /// <summary>whether the new bot was added to Contoso in Discord</summary>
    public bool Joined { get; set; }

    public string Id => Bots.Discord;

    public string Name => "Discord";

    public IReadOnlyList<string> Can => Bots.Features;

    public List<FakeBotLine> Opened { get; } = [];

    /// <summary>why the token is refused when the bot signs in, null when it works</summary>
    public string? Refuses { get; set; }

    public FakeBotLine Line => Opened[^1];

    public Task<BotFound> Check(string token, CancellationToken stop)
    {
        var general = new BotPlace("10", "general");
        var contoso = new BotServer("1", "Contoso", [general, new BotPlace("11", "alerts")]);
        var test = new BotServer("2", "Contoso Test", [new BotPlace("20", "general")]);
        return token switch
        {
            Good => Found("LabBot", contoso, test),
            Homeless when Joined => Found("NewBot", contoso with { Channels = [general] }),
            Homeless => Found("NewBot"),
            _ => throw new BotProblem("Discord did not accept this token."),
        };
    }

    public IBotLine Open(string bot, string token, Bots bots)
    {
        var line = new FakeBotLine(token, Refuses);
        Opened.Add(line);
        return line;
    }

    private static Task<BotFound> Found(string name, params BotServer[] servers) =>
        Task.FromResult(new BotFound(name, servers, "https://example.com/add"));
}

/// <summary>one bot's connection to the pretend Discord</summary>
public sealed class FakeBotLine(string token, string? refuses) : IBotLine
{
    private const string NewChannelId = "13";

    private int lastPost = 100;

    public string Token => token;

    public bool Online { get; set; }

    public string? Problem { get; private set; }

    public bool Closed { get; private set; }

    /// <summary>everything it was asked to do, in order</summary>
    public List<string> Did { get; } = [];

    public ConcurrentQueue<(string Channel, BotMessage Message)> Posts { get; } = new();

    /// <summary>why nothing can be posted, null when it can</summary>
    public string? CannotPost { get; set; }

    /// <summary>the names its new channels and the honeypot were given</summary>
    public List<string?> Names { get; } = [];

    /// <summary>how the server greets people by itself</summary>
    public BotNative Greeting { get; set; } = new("10", true, true);

    /// <summary>why it can't read the audit log, null when it can</summary>
    public string? NoAuditLog { get; set; }

    public Task Start(CancellationToken stop)
    {
        Problem = refuses;
        Online = refuses is null;
        return refuses is null ? Task.CompletedTask : throw new BotProblem(refuses);
    }

    public IReadOnlyList<BotChannel> Channels()
    {
        List<BotChannel> channels =
        [
            new("10", "general", "", "everyone", null),
            new("11", "alerts", "", "everyone", null),
            new("12", "staff", "", "some", "The bot cannot post there."),
        ];
        if (Names.LastOrDefault(name => name is not null) is { } made)
        {
            channels.Add(new(NewChannelId, made, "", "everyone", null));
        }

        return channels;
    }

    public Task<IReadOnlyList<BotMember>> Members() =>
        Task.FromResult<IReadOnlyList<BotMember>>([new("5", "Alex", "alex", ["Member"], null, false, null, null)]);

    public IReadOnlyList<BotRole> Roles() => [new("70", "Officers"), new("71", "Member")];

    public Task<string> Post(string channel, BotMessage message)
    {
        if (CannotPost is not null)
        {
            throw new BotProblem(CannotPost);
        }

        Posts.Enqueue((channel, message));
        return Task.FromResult($"{++lastPost}");
    }

    public Task Edit(string channel, string post, BotMessage message) => Do($"edit {channel}/{post}: {message.Text}");

    public Task Delete(string channel, string post) => Do($"delete {channel}/{post}");

    public Task<string> NewChannel(string name, string by)
    {
        Did.Add($"channel {name}");
        return Task.FromResult(NewChannelId);
    }

    public Task SaveRules(string channel, string text, bool agree, string by) => Do($"rules {channel} {agree}: {text}");

    public Task StopAgreeing(string by) => Do("stop agreeing");

    public Task<(string Channel, string Post)> ShowTrap(BotTrap trap, string? name, string by)
    {
        var named = name is null ? "" : " named";
        Did.Add($"trap {trap.Channel ?? "new"} {trap.Act}{named}");
        Names.Add(name);
        return Task.FromResult((trap.Channel ?? NewChannelId, trap.Post ?? $"{++lastPost}"));
    }

    public Task SetCommands() => Do("commands");

    public BotNative Native() => Greeting;

    public Task SetNative(BotNative wanted, string by)
    {
        Greeting = wanted;
        return Task.CompletedTask;
    }

    public int MemberCount() => 4;

    public string? CannotTellKicks() => NoAuditLog;

    public string Typers(string channel) => channel == "10" ? BotWelcome.Everyone : BotWelcome.Admins;

    public Task SetTypers(string channel, string typers, string by) => Do($"typers {channel} {typers}");

    public Task<string> NewWelcomeChannel(string by)
    {
        Names.Add("new-members");
        return Task.FromResult(NewChannelId);
    }

    public Task<string> NewLogChannel(string by)
    {
        Names.Add("bot-logs");
        return Task.FromResult(NewChannelId);
    }

    public Task<string> Act(string member, BotAct act, string by)
    {
        Did.Add($"{act.What} {member}");
        return Task.FromResult($"{act.What} {member}");
    }

    public ValueTask DisposeAsync()
    {
        Online = false;
        Closed = true;
        return ValueTask.CompletedTask;
    }

    private Task Do(string what)
    {
        Did.Add(what);
        return Task.CompletedTask;
    }
}
