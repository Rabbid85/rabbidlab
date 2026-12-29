using Discord;
using Discord.WebSocket;

namespace RabbidLab.Server;

// What the bot does in Discord, as its channel reads it (Bots.Tell.cs). A name someone chose never becomes a link.
public sealed partial class DiscordLine
{
    private static readonly string[] LogNames = ["bot-logs", "bot-activity"];

    private static BotNews OfCatch(SocketGuildUser member, string ended, string and, string tone) =>
        new(Bots.Trapped, new BotMessage(
            $"{Format.Sanitize(member.DisplayName)} {ended}",
            $"Posted in the honeypot channel{and}.",
            tone));

    public static BotNews OfModeration(string name, string ended, string by, string? reason, string tone)
    {
        var why = string.IsNullOrWhiteSpace(reason) ? "" : $" Reason: {Format.Sanitize(reason.Trim())}";
        return new BotNews(Bots.Moderated, new BotMessage($"{Format.Sanitize(name)} {ended}", $"By {Format.Sanitize(by)}.{why}", tone));
    }

    private static BotNews OfClear(int posts, string by, string channel) =>
        new(Bots.Cleared, new BotMessage(
            posts == 1 ? "1 post was deleted" : $"{posts} posts were deleted",
            $"By {Format.Sanitize(by)}, in #{channel}.",
            "warn"));

    private static BotNews OfAgree(SocketGuildUser member) =>
        new(Bots.Agreed, new BotMessage(
            $"{Format.Sanitize(member.DisplayName)} agreed to the rules",
            $"The {MemberRole} role was given.",
            "ok"));

    /// <summary>Makes a channel only administrators and the bot can see.</summary>
    public Task<string> NewLogChannel(string by) => Asked(async () =>
    {
        var server = There;
        var name = LogNames.FirstOrDefault(n => server.TextChannels.All(c => c.Name != n)) ?? LogNames[0];
        var allow = new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, embedLinks: PermValue.Allow);
        var made = await server.CreateTextChannelAsync(name, c => c.PermissionOverwrites = new List<Overwrite>
        {
            new(server.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(viewChannel: PermValue.Deny)),
            new(server.CurrentUser.Id, PermissionTarget.User, allow),
        }, Reason(by, "What the bot does"));
        await Named(made.Id, name);
        return Text(made.Id);
    });
}
