namespace RabbidLab.Server;

/// <summary>something a channel can be told about. OnlyDiscord: only a Discord bot does it</summary>
public sealed record BotEvent(string Id, string Group, string Name, bool OnlyDiscord = false);

/// <summary>what happened (Bots.Events), what to say, and which bot did it if one did</summary>
public sealed record BotNews(string Event, BotMessage Message, string? Bot = null);
