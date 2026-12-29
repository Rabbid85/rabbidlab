namespace RabbidLab.Server;

/// <summary>What the bot posts when members come and go, and where.</summary>
public sealed class BotWelcome
{
    /// <summary>Null until it is chosen, or taken over from the server when Welcome is turned on.</summary>
    public string? Channel { get; set; }

    /// <summary>Who can type in the channel.</summary>
    public string Typers { get; set; } = Everyone;

    public Dictionary<string, BotGreeting> Messages { get; set; } = [];

    public const string Admins = "admins";
    public const string Staff = "staff";
    public const string Everyone = "all";

    public const string Join = "join";
    public const string Agree = "agree";
    public const string Leave = "leave";
    public const string Kick = "kick";
    public const string Boost = "boost";

    /// <summary>In the order the page lists them.</summary>
    public static readonly string[] Kinds = [Join, Agree, Leave, Kick, Boost];

    /// <summary>What Discord can post by itself.</summary>
    public static readonly string[] Native = [Join, Boost];

    public BotGreeting Of(string kind) => Messages.GetValueOrDefault(kind)
        ?? new BotGreeting { By = Native.Contains(kind) ? BotGreeting.Discord : BotGreeting.Bot };

    /// <summary>Whether the bot posts this itself.</summary>
    public bool Writes(string kind) => Of(kind) is { On: true, By: not BotGreeting.Discord };

    /// <summary>Whether Discord should post this itself. With Welcome off, Discord has back what the bot wrote.</summary>
    public bool LeftToDiscord(string kind, bool welcomeOn) => Of(kind) is { On: true } message && (!welcomeOn || message.By == BotGreeting.Discord);
}

/// <summary>One message: whether it is posted, who writes it, and where when that is not the channel of them all.</summary>
public sealed class BotGreeting
{
    public bool On { get; set; }
    public string By { get; set; } = Bot;
    public string Text { get; set; } = "";
    public string? Channel { get; set; }

    public const string Discord = "discord";
    public const string Bot = "bot";
    public const string You = "you";
}

/// <summary>How a server greets people by itself.</summary>
public sealed record BotNative(string? Channel, bool Joins, bool Boosts);

/// <summary>What the bot says when members come and go.</summary>
public static class WelcomeWords
{
    public const string Member = "{member}";
    public const string Server = "{server}";
    public const string Number = "{number}";

    // Discord's limit for one post.
    private const int Most = 2000;

    private static readonly Dictionary<string, string[]> Words = new()
    {
        [BotWelcome.Join] =
        [
            "{member} joined the party.", "Welcome, {member}. You are member {number} of {server}.", "{member} just arrived.", "Good to have you here, {member}.",
            "{member} is here.", "Everyone, this is {member}.", "{member} found the way in. Welcome.", "Make some room for {member}.",
        ],
        [BotWelcome.Agree] =
        [
            "{member} agreed to the rules and can see every channel now.", "{member} read the rules. Come on in.", "{member} is in.", "The channels are open for {member}.",
        ],
        [BotWelcome.Leave] = ["{member} left the server.", "{member} left the party.", "Goodbye, {member}.", "{member} is gone."],
        [BotWelcome.Kick] = ["{member} was removed from the server.", "{member} is no longer in {server}.", "{member} had to go."],
        [BotWelcome.Boost] = ["{member} boosted the server. Thank you.", "Thank you for the boost, {member}.", "{server} got a boost from {member}."],
    };

    /// <summary>The message the page shows and starts yours from.</summary>
    public static string First(string kind) => Words[kind][0];

    /// <summary>One that is not the last one.</summary>
    public static string Pick(string kind, string? last)
    {
        var others = Words[kind].Where(w => w != last).ToArray();
        return others[Random.Shared.Next(others.Length)];
    }

    public static string Fill(string text, string member, string server, int number)
    {
        var full = text.Replace(Server, server).Replace(Number, $"{number}").Replace(Member, member);
        return full.Length > Most ? full[..Most] : full;
    }
}
