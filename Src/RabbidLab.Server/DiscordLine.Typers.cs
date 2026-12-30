using Discord;
using Discord.WebSocket;

namespace RabbidLab.Server;

// who can type in the welcome channel
public sealed partial class DiscordLine
{
    private const string WelcomeName = "new-members";

    private const ulong Typing = (ulong) (
        ChannelPermission.SendMessages
        | ChannelPermission.CreatePublicThreads
        | ChannelPermission.CreatePrivateThreads
        | ChannelPermission.SendMessagesInThreads);

    private static readonly OverwritePermissions BotCanPost = new(
        viewChannel: PermValue.Allow,
        sendMessages: PermValue.Allow,
        embedLinks: PermValue.Allow);

    /// <summary>whether a role with these permissions types in a channel that is for these people</summary>
    public static bool CanType(string typers, GuildPermissions can) =>
        IsAdmin(can) || (typers == BotWelcome.Staff && IsModerator(can));

    // roles of a person, not the ones Discord makes for each bot
    private static IEnumerable<SocketRole> RolesOf(SocketGuild server) => server.Roles.Where(role => !role.IsEveryone && !role.IsManaged);

    public string Typers(string channel)
    {
        var there = Channel(channel);
        if (there.GetPermissionOverwrite(there.Guild.EveryoneRole)?.SendMessages != PermValue.Deny)
        {
            return BotWelcome.Everyone;
        }

        var moderators = RolesOf(there.Guild).Where(role => IsModerator(role.Permissions) && !IsAdmin(role.Permissions));
        var canType = moderators.Any(role => there.GetPermissionOverwrite(role)?.SendMessages == PermValue.Allow);
        return canType ? BotWelcome.Staff : BotWelcome.Admins;
    }

    public Task SetTypers(string channel, string typers, string by) => Try(async () =>
    {
        var there = Channel(channel);
        var reason = Reason(by, "Who can type in the welcome channel");
        var isLocked = typers != BotWelcome.Everyone;
        if (isLocked)
        {
            // first, so the bot never shuts itself out
            var bot = there.Guild.CurrentUser;
            await there.AddPermissionOverwriteAsync(bot, WithSend(there.GetPermissionOverwrite(bot), PermValue.Allow), reason);
            await SetTypingOfRoles(there, typers, reason);
        }
        await SetTypingForAll(there, isLocked ? PermValue.Deny : PermValue.Inherit, reason);
    });

    private static async Task SetTypingOfRoles(SocketTextChannel channel, string typers, RequestOptions reason)
    {
        foreach (var role in RolesOf(channel.Guild))
        {
            var now = channel.GetPermissionOverwrite(role);
            var canType = CanType(typers, role.Permissions);
            var isAllowed = now?.SendMessages == PermValue.Allow;
            if (canType != isAllowed)
            {
                await channel.AddPermissionOverwriteAsync(role, WithSend(now, canType ? PermValue.Allow : PermValue.Inherit), reason);
            }
        }
    }

    private static Task SetTypingForAll(SocketTextChannel channel, PermValue typing, RequestOptions reason)
    {
        var everyone = channel.Guild.EveryoneRole;
        var permissions = WithSend(channel.GetPermissionOverwrite(everyone), typing)
            .Modify(createPublicThreads: typing, createPrivateThreads: typing, sendMessagesInThreads: typing);
        return channel.AddPermissionOverwriteAsync(everyone, permissions, reason);
    }

    private static OverwritePermissions WithSend(OverwritePermissions? now, PermValue send) =>
        (now ?? OverwritePermissions.InheritAll).Modify(sendMessages: send);

    /// <summary>a channel under the rules where only admins and the bot can type</summary>
    public Task<string> NewWelcomeChannel(string by) => Try(async () =>
    {
        var server = There;
        var canType = new OverwritePermissions(sendMessages: PermValue.Allow);
        var admins = RolesOf(server).Where(role => IsAdmin(role.Permissions));
        List<Overwrite> overwrites =
        [
            new(server.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(0, Typing)),
            new(server.CurrentUser.Id, PermissionTarget.User, BotCanPost),
            .. admins.Select(role => new Overwrite(role.Id, PermissionTarget.Role, canType)),
        ];
        var made = await server.CreateTextChannelAsync(
            WelcomeName,
            channel =>
            {
                channel.Position = (server.RulesChannel?.Position ?? 0) + 1;
                channel.PermissionOverwrites = overwrites;
            },
            Reason(by, "Welcome messages"));
        await WaitForName(made.Id, WelcomeName);
        return TextOf(made.Id);
    });
}
