namespace RabbidLab.Server;

/// <summary>a new bot, or only its token. A Teams bot has channels (Hooks) in place of a token</summary>
public sealed record BotTokenForm(
    string? Token,
    string? Platform = null,
    string? Server = null,
    string? Name = null,
    List<BotHook>? Hooks = null,
    Dictionary<string, string>? Tell = null)
{
    /// <summary>what signs the bot in</summary>
    public string? Secret() => Platform == Bots.Teams ? TeamsPlatform.Write(Hooks ?? []) : Token;
}

public sealed record BotHookForm(string? Name, string? Url);

public sealed record BotFeatureForm(string? Feature, bool On);

public sealed record BotCommandForm(string? Command, bool On);

/// <summary>Event is one of Bots.Events, or Bots.Own for everything the bot does itself</summary>
public sealed record BotTellForm(string? Event, string? Channel);

public sealed record BotRulesForm(string? Channel, string? Text, bool Agree);

/// <summary>Post is the one to change, null writes a new one</summary>
public sealed record BotPostForm(string? Post, string? Channel, string? Title, string? Text);

public sealed record BotChannelForm(string? Name);

public sealed record BotActForm(string? What, string? Reason, int Minutes, int Hours);

public sealed record BotTrapForm(string? Channel, string? Act, int Hours);

/// <summary>when the bot changes the honeypot's message or name. With Own, the words or the name in place of the bot's</summary>
public sealed record BotTurnForm(
    bool Own,
    string? Often = null,
    int On = 1,
    int Date = 1,
    string? At = null,
    string? Title = null,
    string? Text = null,
    string? Name = null);

/// <summary>What is words or name</summary>
public sealed record BotChangeForm(string? What);

public sealed record BotSparedForm(IReadOnlyList<BotSpared>? Spared);

/// <summary>where the welcome messages go, or who can type there. Only one of the two is sent</summary>
public sealed record BotWelcomeForm(string? Channel = null, string? Typers = null);

public sealed record BotGreetingForm(bool On, string? By = null, string? Text = null, string? Channel = null);
