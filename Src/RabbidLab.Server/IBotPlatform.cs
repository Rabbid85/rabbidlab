namespace RabbidLab.Server;

/// <summary>a chat platform: checks a token, and opens a connection for a bot</summary>
public interface IBotPlatform
{
    string Id { get; }

    string Name { get; }

    /// <summary>the features a bot has there (Bots.Features)</summary>
    IReadOnlyList<string> Can { get; }

    Task<BotFound> Check(string token, CancellationToken stop);

    IBotLine Open(string bot, string token, Bots bots);
}
