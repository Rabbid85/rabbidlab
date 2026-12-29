using System.Collections.Concurrent;
using System.Globalization;
using Discord;
using Discord.Net;
using Discord.Rest;
using Discord.WebSocket;

namespace RabbidLab.Server;

// Welcome in Discord: who comes and goes, and the server's own join messages.
public sealed partial class DiscordLine
{
    // Discord writes the audit log a moment after the member is gone.
    private static readonly TimeSpan LogDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RecentRemoval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan NewBoost = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, string> lastWords = [];

    // --- When something happens ---

    private Task OnLeft(SocketGuild server, SocketUser user) => !Mine(server) || user.IsBot ? Task.CompletedTask : Apart(async () =>
    {
        if (bots.Find(id) is not { } bot || (!Greets(bot, BotWelcome.Leave) && !Greets(bot, BotWelcome.Kick)))
        {
            return;
        }
        await Task.Delay(LogDelay);
        await Greet(await WasRemoved(server, user.Id) ? BotWelcome.Kick : BotWelcome.Leave, server, user);
    });

    // Boosting again does not change since when somebody boosts, so only the first of theirs counts.
    private Task OnMemberChanged(Cacheable<SocketGuildUser, ulong> before, SocketGuildUser member)
    {
        var known = before.HasValue && before.Value.PremiumSince is not null;
        var isNew = !known && member.PremiumSince is { } since && clock.GetUtcNow() - since < NewBoost;
        return !isNew || !Mine(member.Guild) ? Task.CompletedTask : Apart(() => Greet(BotWelcome.Boost, member.Guild, member));
    }

    // Discord says a kicked member left, and only the audit log knows better.
    private async Task<bool> WasRemoved(SocketGuild server, ulong member)
    {
        try
        {
            var entries = await server.GetAuditLogsAsync(20).FlattenAsync();
            var recent = entries.Where(e => clock.GetUtcNow() - e.CreatedAt < RecentRemoval);
            return recent.Any(e => e.Data switch
            {
                KickAuditLogData kick => kick.Target?.Id == member,
                BanAuditLogData ban => ban.Target?.Id == member,
                _ => false,
            });
        }
        catch (HttpException e)
        {
            log.LogWarning(e, "The audit log could not be read, so a kick is posted as a leave");
            return false;
        }
    }

    public static bool Greets(Bot bot, string kind) => bot.Features.Contains(Bots.WelcomeFeature) && bot.Welcome.Channel is not null && bot.Welcome.Writes(kind);

    private async Task Greet(string kind, SocketGuild server, SocketUser user)
    {
        if (bots.Find(id) is not { } bot || !Greets(bot, kind))
        {
            return;
        }
        var message = bot.Welcome.Of(kind);
        var words = message.Text;
        if (message.By == BotGreeting.Bot)
        {
            words = WelcomeWords.Pick(kind, lastWords.GetValueOrDefault(kind));
            lastWords[kind] = words;
        }
        // Discord cannot show a mention of somebody who is gone.
        var gone = kind is BotWelcome.Leave or BotWelcome.Kick;
        var name = gone ? Format.Bold(Format.Sanitize(user.GlobalName ?? user.Username)) : user.Mention;
        try
        {
            var channel = Channel(message.Channel ?? bot.Welcome.Channel!);
            await channel.SendMessageAsync(WelcomeWords.Fill(words, name, server.Name, server.MemberCount), allowedMentions: AllowedMentions.None);
        }
        catch (BotProblem e)
        {
            bots.Wrote(id, Product.Title, $"A welcome message could not be posted. {e.Message}", "failed");
        }
        catch (HttpException e)
        {
            bots.Wrote(id, Product.Title, $"A welcome message could not be posted. {Explain(e)}", "failed");
        }
    }

    // --- What the server does by itself ---

    public int MemberCount() => There.MemberCount;

    public BotNative Native()
    {
        var server = There;
        var off = server.SystemChannelFlags;
        return new BotNative(
            server.SystemChannel is { } channel ? Text(channel.Id) : null,
            !off.HasFlag(SystemChannelMessageDeny.WelcomeMessage),
            !off.HasFlag(SystemChannelMessageDeny.GuildBoost));
    }

    public Task SetNative(BotNative wanted, string by) => Asked(async () =>
    {
        var server = There;
        var flags = server.SystemChannelFlags & ~(SystemChannelMessageDeny.WelcomeMessage | SystemChannelMessageDeny.GuildBoost);
        flags |= wanted.Joins ? 0 : SystemChannelMessageDeny.WelcomeMessage;
        flags |= wanted.Boosts ? 0 : SystemChannelMessageDeny.GuildBoost;
        // Discord's other notices stay where they are when it posts neither of these.
        var moves = (wanted.Joins || wanted.Boosts) && wanted.Channel != Native().Channel;
        if (flags == server.SystemChannelFlags && !moves)
        {
            return true;
        }
        if (!server.CurrentUser.GuildPermissions.ManageGuild)
        {
            throw new BotProblem("The bot needs the Manage Server permission to change Discord's own messages. Add it in Server Settings, Roles.");
        }
        await server.ModifyAsync(s =>
        {
            s.SystemChannelFlags = flags;
            if (moves)
            {
                s.SystemChannelId = ulong.Parse(wanted.Channel!, CultureInfo.InvariantCulture);
            }
        }, Reason(by, "Welcome messages"));
        // Discord tells the bot about it a moment later, and the next change starts from there.
        for (var i = 0; i < 20 && Server?.SystemChannelFlags != flags; i++)
        {
            await Task.Delay(100);
        }
        return true;
    });

    public string? CannotTellKicks() => There.CurrentUser.GuildPermissions.ViewAuditLog ? null
        : "The bot needs the View Audit Log permission to tell a kick from someone who left. Add it in Server Settings, Roles.";

    // --- Who can type in the channel ---

    private const ulong Typing = (ulong) (ChannelPermission.SendMessages | ChannelPermission.CreatePublicThreads | ChannelPermission.CreatePrivateThreads | ChannelPermission.SendMessagesInThreads);

    /// <summary>Roles that count as admins: they can manage the server or ban members.</summary>
    public static bool IsAdmin(GuildPermissions p) => p.Administrator || p.ManageGuild || p.BanMembers;

    private static bool IsModerator(GuildPermissions p) => IsStaff(p) || p.KickMembers || p.ModerateMembers;

    /// <summary>Whether a role with these permissions types in a channel that is for these people.</summary>
    public static bool CanType(string typers, GuildPermissions p) => IsAdmin(p) || (typers == BotWelcome.Staff && IsModerator(p));

    public string Typers(string channel)
    {
        var there = Channel(channel);
        if (there.GetPermissionOverwrite(There.EveryoneRole)?.SendMessages != PermValue.Deny)
        {
            return BotWelcome.Everyone;
        }
        var moderators = There.Roles.Where(r => !r.IsEveryone && !r.IsManaged && CanType(BotWelcome.Staff, r.Permissions) && !IsAdmin(r.Permissions));
        return moderators.Any(r => there.GetPermissionOverwrite(r)?.SendMessages == PermValue.Allow) ? BotWelcome.Staff : BotWelcome.Admins;
    }

    public Task SetTypers(string channel, string typers, string by) => Asked(async () =>
    {
        var to = Channel(channel);
        var server = There;
        var reason = Reason(by, "Who can type in the welcome channel");
        var locked = typers != BotWelcome.Everyone;
        if (locked)
        {
            // First, so the bot never shuts itself out.
            await to.AddPermissionOverwriteAsync(server.CurrentUser, Write(to.GetPermissionOverwrite(server.CurrentUser), PermValue.Allow), reason);
        }
        foreach (var role in server.Roles.Where(r => !r.IsEveryone && !r.IsManaged))
        {
            var now = to.GetPermissionOverwrite(role);
            var wanted = locked && CanType(typers, role.Permissions) ? PermValue.Allow : PermValue.Inherit;
            var changes = wanted == PermValue.Allow ? now?.SendMessages != PermValue.Allow : locked && now?.SendMessages == PermValue.Allow;
            if (changes)
            {
                await to.AddPermissionOverwriteAsync(role, Write(now, wanted), reason);
            }
        }
        var everyone = server.EveryoneRole;
        var threads = locked ? PermValue.Deny : PermValue.Inherit;
        var open = Write(to.GetPermissionOverwrite(everyone), threads).Modify(createPublicThreads: threads, createPrivateThreads: threads, sendMessagesInThreads: threads);
        await to.AddPermissionOverwriteAsync(everyone, open, reason);
        return true;
    });

    private static OverwritePermissions Write(OverwritePermissions? now, PermValue send) => (now ?? OverwritePermissions.InheritAll).Modify(sendMessages: send);

    public Task<string> NewWelcomeChannel(string by) => Asked(async () =>
    {
        var server = There;
        var allow = new OverwritePermissions(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, embedLinks: PermValue.Allow);
        var overwrites = new List<Overwrite>
        {
            new(server.EveryoneRole.Id, PermissionTarget.Role, new OverwritePermissions(0, Typing)),
            new(server.CurrentUser.Id, PermissionTarget.User, allow),
        };
        var admins = server.Roles.Where(r => !r.IsEveryone && !r.IsManaged && IsAdmin(r.Permissions));
        overwrites.AddRange(admins.Select(r => new Overwrite(r.Id, PermissionTarget.Role, new OverwritePermissions(sendMessages: PermValue.Allow))));
        var made = await server.CreateTextChannelAsync("new-members", c =>
        {
            c.Position = (server.RulesChannel?.Position ?? 0) + 1;
            c.PermissionOverwrites = overwrites;
        }, Reason(by, "Welcome messages"));
        await Named(made.Id, "new-members");
        return Text(made.Id);
    });
}
