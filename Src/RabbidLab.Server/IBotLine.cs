namespace RabbidLab.Server;

/// <summary>one bot's connection to its platform. The others refuse what only Discord has</summary>
public interface IBotLine : IAsyncDisposable
{
    bool Online { get; }

    /// <summary>why it can't work until somebody fixes it, null when it only has to try again</summary>
    string? Problem { get; }

    Task Start(CancellationToken stop);

    IReadOnlyList<BotChannel> Channels();

    Task<string> Post(string channel, BotMessage message);

    Task Edit(string channel, string post, BotMessage message);

    Task Delete(string channel, string post);

    /// <summary>0 where that is not known</summary>
    int MemberCount() => 0;

    Task<IReadOnlyList<BotMember>> Members() => throw OnlyDiscord();

    /// <summary>highest first, without @everyone</summary>
    IReadOnlyList<BotRole> Roles() => throw OnlyDiscord();

    /// <summary>kick, ban or time out a member, and say what was done for the activity log</summary>
    Task<string> Act(string member, BotAct act, string by) => throw OnlyDiscord();

    Task<string> NewChannel(string name, string by) => throw OnlyDiscord();

    /// <summary>a private channel for what the bot does</summary>
    Task<string> NewLogChannel(string by) => throw OnlyDiscord();

    /// <summary>a channel under the rules where only admins can type</summary>
    Task<string> NewWelcomeChannel(string by) => throw OnlyDiscord();

    Task SaveRules(string channel, string text, bool agree, string by) => throw OnlyDiscord();

    /// <summary>open the server again and take the button off, the post stays</summary>
    Task StopAgreeing(string by) => throw OnlyDiscord();

    BotNative Native() => throw OnlyDiscord();

    Task SetNative(BotNative wanted, string by) => throw OnlyDiscord();

    /// <summary>who can type in a channel (BotWelcome.Typers)</summary>
    string Typers(string channel) => throw OnlyDiscord();

    Task SetTypers(string channel, string typers, string by) => throw OnlyDiscord();

    /// <summary>why the bot can't tell a kick from a leave, null when it can</summary>
    string? CannotTellKicks() => throw OnlyDiscord();

    /// <summary>post or change the honeypot's warning. Name renames its channel, or names the new one when it has none</summary>
    Task<(string Channel, string Post)> ShowTrap(BotTrap trap, string? name, string by) => throw OnlyDiscord();

    /// <summary>give the platform the commands that are on</summary>
    Task SetCommands() => throw OnlyDiscord();

    private static BotProblem OnlyDiscord() => new("Only a Discord bot can do this.");
}
