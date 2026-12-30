namespace RabbidLab.Server;

/// <summary>something a bot could not do, worded for the page</summary>
public sealed class BotProblem(string message) : Exception(message);

/// <summary>what a token turned out to be. Invite is the link that adds the bot to a server</summary>
public sealed record BotFound(string Name, IReadOnlyList<BotServer> Servers, string Invite);

/// <summary>a server a token's bot is in, with the text channels it can see</summary>
public sealed record BotServer(string Id, string Name, IReadOnlyList<BotPlace> Channels);

/// <summary>a channel before the bot is added. Why is null when it can post there</summary>
public sealed record BotPlace(string Id, string Name, string? Why = null);

/// <summary>a channel of the bot's server. Why is null when it can post there</summary>
public sealed record BotChannel(string Id, string Name, string Category, string See, string? Why);

/// <summary>Why is null when the bot can remove this member</summary>
public sealed record BotMember(
    string Id,
    string Name,
    string Username,
    IReadOnlyList<string> Roles,
    DateTime? Joined,
    bool IsBot,
    DateTime? TimedOut,
    string? Why);

public sealed record BotRole(string Id, string Name);

/// <summary>what a bot writes. Tone is ok, bad, warn, or empty for a normal post</summary>
public sealed record BotMessage(string Title, string Text, string Tone = "")
{
    public const uint Purple = 0x9B59FF;

    /// <summary>the color of its edge</summary>
    public uint Color => Tone switch
    {
        "ok" => 0x3DDC97,
        "bad" => 0xED5565,
        "warn" => 0xF0B455,
        _ => Purple,
    };
}

/// <summary>kick, ban or timeout, and how much of what they wrote goes with a ban</summary>
public sealed record BotAct(string What, string? Reason, int Minutes, int Hours);

/// <summary>how a server greets people by itself</summary>
public sealed record BotNative(string? Channel, bool Joins, bool Boosts);
