using System.Collections.Concurrent;
using Discord;
using Discord.Net;
using Discord.Rest;
using Discord.WebSocket;

namespace RabbidLab.Server;

// who comes and goes, and the server's own join messages
public sealed partial class DiscordLine
{
    // Discord writes the audit log a moment after the member is gone
    private static readonly TimeSpan LogDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RecentRemoval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan NewBoost = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, string> lastWords = [];

    private Task OnJoined(SocketGuildUser member)
    {
        if (!IsMine(member.Guild))
        {
            return Task.CompletedTask;
        }
        return RunInBackground(() => member.IsBot ? LetBotIn(member) : Greet(BotWelcome.Join, member.Guild, member));
    }

    private Task OnLeft(SocketGuild server, SocketUser user)
    {
        if (user.IsBot || !IsMine(server))
        {
            return Task.CompletedTask;
        }
        return RunInBackground(() => SayGoodbye(server, user));
    }

    private async Task SayGoodbye(SocketGuild server, SocketUser user)
    {
        if (!bots.Read(id, bot => Greets(bot, BotWelcome.Leave) || Greets(bot, BotWelcome.Kick)))
        {
            return;
        }

        await Task.Delay(LogDelay);
        await Greet(await WasRemoved(server, user.Id) ? BotWelcome.Kick : BotWelcome.Leave, server, user);
    }

    // boosting again doesn't change since when somebody boosts, so only their first one counts
    private Task OnMemberChanged(Cacheable<SocketGuildUser, ulong> before, SocketGuildUser member)
    {
        var wasBoosting = before.HasValue && before.Value.PremiumSince is not null;
        var isNew = !wasBoosting && member.PremiumSince is { } since && clock.GetUtcNow() - since < NewBoost;
        if (!isNew || !IsMine(member.Guild))
        {
            return Task.CompletedTask;
        }
        return RunInBackground(() => Greet(BotWelcome.Boost, member.Guild, member));
    }

    // Discord says a kicked member left, only the audit log knows better
    private async Task<bool> WasRemoved(SocketGuild server, ulong member)
    {
        try
        {
            var entries = await server.GetAuditLogsAsync(20).FlattenAsync();
            return entries.Any(entry => clock.GetUtcNow() - entry.CreatedAt < RecentRemoval && IsRemovalOf(entry, member));
        }
        catch (HttpException e)
        {
            log.LogWarning(e, "The audit log could not be read, so a kick is posted as a leave");
            return false;
        }
    }

    private static bool IsRemovalOf(RestAuditLogEntry entry, ulong member) => entry.Data switch
    {
        KickAuditLogData kick => kick.Target?.Id == member,
        BanAuditLogData ban => ban.Target?.Id == member,
        _ => false,
    };

    /// <summary>whether the bot posts something itself when this happens</summary>
    public static bool Greets(Bot bot, string kind) =>
        bot.Features.Contains(Bots.WelcomeFeature) && bot.Welcome.Channel is not null && bot.Welcome.Writes(kind);

    private async Task Greet(string kind, SocketGuild server, SocketUser user)
    {
        if (bots.Find(id) is not { } bot || !Greets(bot, kind))
        {
            return;
        }

        var message = bot.Welcome.Of(kind);
        var words = message.By == BotGreeting.Bot ? NextWords(kind) : message.Text;
        var text = WelcomeWords.Fill(words, NameIn(kind, user), server.Name, server.MemberCount);
        try
        {
            await Try(() => Channel(message.Channel ?? bot.Welcome.Channel!).SendMessageAsync(text, allowedMentions: AllowedMentions.None));
        }
        catch (BotProblem e)
        {
            bots.Failed(id, "A welcome message could not be posted", e.Message);
        }
    }

    private string NextWords(string kind)
    {
        var words = WelcomeWords.Pick(kind, lastWords.GetValueOrDefault(kind));
        lastWords[kind] = words;
        return words;
    }

    // Discord can't show a mention of somebody who is gone
    private static string NameIn(string kind, SocketUser user)
    {
        var isGone = kind is BotWelcome.Leave or BotWelcome.Kick;
        return isGone ? Format.Bold(Format.Sanitize(user.GlobalName ?? user.Username)) : user.Mention;
    }

    public int MemberCount() => There.MemberCount;

    public string? CannotTellKicks() => There.CurrentUser.GuildPermissions.ViewAuditLog
        ? null
        : "The bot needs the View Audit Log permission to tell a kick from someone who left. Add it in Server Settings, Roles.";

    /// <summary>how the server greets people by itself now</summary>
    public BotNative Native()
    {
        var server = There;
        var off = server.SystemChannelFlags;
        return new BotNative(
            server.SystemChannel is { } channel ? TextOf(channel.Id) : null,
            Joins: !off.HasFlag(SystemChannelMessageDeny.WelcomeMessage),
            Boosts: !off.HasFlag(SystemChannelMessageDeny.GuildBoost));
    }

    public Task SetNative(BotNative wanted, string by) => Try(async () =>
    {
        var server = There;
        var flags = FlagsFor(server, wanted);

        // Discord's other notices stay where they are when it posts neither of these
        var moves = (wanted.Joins || wanted.Boosts) && wanted.Channel != Native().Channel;
        if (flags == server.SystemChannelFlags && !moves)
        {
            return;
        }
        if (!server.CurrentUser.GuildPermissions.ManageGuild)
        {
            throw new BotProblem("The bot needs the Manage Server permission to change Discord's own messages. Add it in Server Settings, Roles.");
        }

        await server.ModifyAsync(
            change =>
            {
                change.SystemChannelFlags = flags;
                if (moves)
                {
                    change.SystemChannelId = NumberOf(wanted.Channel!);
                }
            },
            Reason(by, "Welcome messages"));

        // the next change starts from these
        await WaitUntil(() => Server?.SystemChannelFlags == flags);
    });

    // only the two flags for joins and boosts change
    private static SystemChannelMessageDeny FlagsFor(SocketGuild server, BotNative wanted)
    {
        const SystemChannelMessageDeny ours = SystemChannelMessageDeny.WelcomeMessage | SystemChannelMessageDeny.GuildBoost;
        var flags = server.SystemChannelFlags & ~ours;
        if (!wanted.Joins)
        {
            flags |= SystemChannelMessageDeny.WelcomeMessage;
        }
        if (!wanted.Boosts)
        {
            flags |= SystemChannelMessageDeny.GuildBoost;
        }
        return flags;
    }
}
