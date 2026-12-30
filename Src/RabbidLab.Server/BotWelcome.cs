namespace RabbidLab.Server;

/// <summary>what is posted when members come and go, and where</summary>
public sealed class BotWelcome
{
    public const string Admins = "admins";
    public const string Staff = "staff";
    public const string Everyone = "all";

    public const string Join = "join";
    public const string Agree = "agree";
    public const string Leave = "leave";
    public const string Kick = "kick";
    public const string Boost = "boost";

    /// <summary>in the order the page lists them</summary>
    public static readonly string[] Kinds =
    [
        Join,
        Agree,
        Leave,
        Kick,
        Boost,
    ];

    /// <summary>what Discord can post by itself</summary>
    public static readonly string[] Native = [Join, Boost];

    /// <summary>null until it is chosen, or taken over from the server when Welcome is turned on</summary>
    public string? Channel { get; set; }

    /// <summary>who can type in the channel</summary>
    public string Typers { get; set; } = Everyone;

    public Dictionary<string, BotGreeting> Messages { get; set; } = [];

    public BotGreeting Of(string kind) => Messages.GetValueOrDefault(kind)
        ?? new BotGreeting { By = Native.Contains(kind) ? BotGreeting.Discord : BotGreeting.Bot };

    /// <summary>whether the bot posts this itself</summary>
    public bool Writes(string kind) => Of(kind) is { On: true, By: not BotGreeting.Discord };

    /// <summary>whether Discord posts this itself. With Welcome off it has back what the bot wrote</summary>
    public bool LeftToDiscord(string kind, bool welcomeOn) =>
        Of(kind) is { On: true } message && (!welcomeOn || message.By == BotGreeting.Discord);
}

/// <summary>one message: whether it is posted, who writes it, and where when that isn't the channel of them all</summary>
public sealed class BotGreeting
{
    public const string Discord = "discord";
    public const string Bot = "bot";
    public const string You = "you";

    public bool On { get; set; }
    public string By { get; set; } = Bot;
    public string Text { get; set; } = "";
    public string? Channel { get; set; }
}
