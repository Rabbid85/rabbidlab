using Discord;
using Discord.WebSocket;

namespace RabbidLab.Server;

// what the bot does, as its channel reads it. A name somebody chose never becomes a link
public sealed partial class DiscordLine
{
    private static readonly string[] LogNames = ["bot-logs", "bot-activity"];

    private static BotNews OfCatch(SocketGuildUser member, string ended, string and, string tone) => new(
        Bots.Trapped,
        new BotMessage($"{Format.Sanitize(member.DisplayName)} {ended}", $"Posted in the honeypot channel{and}.", tone));

    /// <summary>somebody was kicked, banned or timed out</summary>
    public static BotNews OfModeration(string name, string ended, string by, string? reason, string tone)
    {
        var why = PlainText.Trimmed(reason) is { } given ? $" Reason: {Format.Sanitize(given)}" : "";
        var message = new BotMessage($"{Format.Sanitize(name)} {ended}", $"By {Format.Sanitize(by)}.{why}", tone);
        return new BotNews(Bots.Moderated, message);
    }

    private static BotNews OfClear(int posts, string by, string channel)
    {
        var deleted = posts == 1 ? "1 post was deleted" : $"{posts} posts were deleted";
        return new BotNews(Bots.Cleared, new BotMessage(deleted, $"By {Format.Sanitize(by)}, in #{channel}.", "warn"));
    }

    private static BotNews OfAgree(SocketGuildUser member) => new(
        Bots.Agreed,
        new BotMessage($"{Format.Sanitize(member.DisplayName)} agreed to the rules", $"The {MemberRole} role was given.", "ok"));

    /// <summary>a channel only administrators and the bot can see</summary>
    public Task<string> NewLogChannel(string by) => Try(async () =>
    {
        var server = There;
        var name = LogNames.FirstOrDefault(name => server.TextChannels.All(channel => channel.Name != name)) ?? LogNames[0];
        List<Overwrite> overwrites =
        [
            new(server.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(viewChannel: PermValue.Deny)),
            new(server.CurrentUser.Id, PermissionTarget.User, BotCanPost),
        ];
        var made = await server.CreateTextChannelAsync(
            name,
            channel => channel.PermissionOverwrites = overwrites,
            Reason(by, "What the bot does"));
        await WaitForName(made.Id, name);
        return TextOf(made.Id);
    });
}
