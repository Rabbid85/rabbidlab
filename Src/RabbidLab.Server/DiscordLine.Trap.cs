using System.Collections.Concurrent;
using Discord;
using Discord.Net;
using Discord.WebSocket;

namespace RabbidLab.Server;

// the honeypot: its warning, and catching whoever posts there
public sealed partial class DiscordLine
{
    private const string TrapCount = "honeypot-count";
    private const string TrapReason = "Posted in the honeypot channel";

    // a spam bot posts several times before the ban lands, and one ban covers them all
    private static readonly TimeSpan SameCatch = TimeSpan.FromSeconds(10);
    private readonly ConcurrentDictionary<ulong, DateTimeOffset> caught = [];

    public Task<(string Channel, string Post)> ShowTrap(BotTrap trap, string? name, string by) => Try(async () =>
    {
        var warning = Warning(trap, PictureAddress(256));
        if (trap.Channel is null)
        {
            return await NewTrapChannel(name!, warning, by);
        }

        var channel = Channel(trap.Channel);
        if (name is not null)
        {
            await Rename(channel, name, by);
        }
        return (trap.Channel, await PostWarning(channel, trap.Post, warning));
    });

    private async Task<(string Channel, string Post)> NewTrapChannel(string name, MessageComponent warning, string by)
    {
        var server = There;
        var reason = Reason(by, "Honeypot");

        // hidden until people agree to the rules, like every other channel
        var mustAgree = bots.Read(id, bot => bot.Rules.Agree);
        var forAll = new OverwritePermissions(
            viewChannel: mustAgree ? PermValue.Inherit : PermValue.Allow,
            sendMessages: PermValue.Allow);
        var made = await server.CreateTextChannelAsync(
            name,
            channel =>
            {
                channel.Position = 0; // at the top, where spam bots start
                channel.PermissionOverwrites = new List<Overwrite> { new(server.EveryoneRole.Id, PermissionTarget.Role, forAll) };
            },
            reason);
        try
        {
            var post = await made.SendMessageAsync(components: warning, allowedMentions: AllowedMentions.None);
            await WaitForName(made.Id, name);
            return (TextOf(made.Id), TextOf(post.Id));
        }
        catch (HttpException)
        {
            await made.DeleteAsync(reason);
            throw;
        }
    }

    private async Task Rename(SocketTextChannel channel, string name, string by)
    {
        var options = Reason(by, "Honeypot");
        options.RetryMode = RetryMode.AlwaysFail;
        try
        {
            await channel.ModifyAsync(change => change.Name = name, options);
        }
        catch (RateLimitedException)
        {
            throw new BotProblem("Discord only lets a channel be renamed twice in 10 minutes. Try again in a few minutes.");
        }
        await WaitForName(channel.Id, name);
    }

    // changes the warning that is there, or posts one
    private static async Task<string> PostWarning(SocketTextChannel channel, string? post, MessageComponent warning)
    {
        var old = post is null ? null : await channel.GetMessageAsync(NumberOf(post));
        if (old?.Flags?.HasFlag(MessageFlags.ComponentsV2) == true)
        {
            await channel.ModifyMessageAsync(old.Id, change =>
            {
                change.Components = warning;
                change.AllowedMentions = AllowedMentions.None;
            });
            return TextOf(old.Id);
        }

        // a warning from before 1.1.591 can't become one of these
        if (old is not null)
        {
            await old.DeleteAsync();
        }
        var made = await channel.SendMessageAsync(components: warning, allowedMentions: AllowedMentions.None);
        return TextOf(made.Id);
    }

    /// <summary>a title, what happens and how many it caught, with the bot's own picture at the right</summary>
    public static MessageComponent Warning(BotTrap trap, string picture)
    {
        var words = new SectionBuilder()
            .WithAccessory(new ThumbnailBuilder(new UnfurledMediaItemProperties(picture)))
            .AddComponent(new TextDisplayBuilder($"## {trap.Title}\n{trap.Text}"));
        var count = $"{(trap.Act == BotTrap.Kick ? "Kicks" : "Bans")}: {trap.Caught}";
        var button = new ActionRowBuilder().WithButton(count, TrapCount, ButtonStyle.Secondary);
        return new ComponentBuilderV2(new ContainerBuilder().AddComponent(words).AddComponent(button)).Build();
    }

    public static bool IsTrapped(Bot bot, ulong channel, ulong? parent) =>
        bot.Features.Contains(Bots.TrapFeature)
        && ulong.TryParse(bot.Trap.Channel, out var trap)
        && (channel == trap || parent == trap);

    /// <summary>whether the Never banned list has this member, or a role they have</summary>
    public static bool IsSpared(BotTrap trap, ulong member, IEnumerable<ulong> roles) => trap.Spared.Any(spared =>
        ulong.TryParse(spared.Id, out var number) && (spared.Role ? roles.Contains(number) : number == member));

    // every message in every channel comes by here, so nothing gets copied
    private Task OnMessage(SocketMessage message)
    {
        if (message is not SocketUserMessage { Source: MessageSource.User, Author: SocketGuildUser member } post || !IsMine(member.Guild))
        {
            return Task.CompletedTask;
        }

        var parent = (post.Channel as SocketThreadChannel)?.ParentChannel?.Id;
        var isTrapped = bots.Read(id, bot => IsTrapped(bot, post.Channel.Id, parent));
        return isTrapped ? RunInBackground(() => Catch(member, post)) : Task.CompletedTask;
    }

    private async Task Catch(SocketGuildUser member, SocketUserMessage post)
    {
        if (!IsFirstPost(member))
        {
            return;
        }

        var trap = bots.Get(id).Trap;
        if (member.Id == member.Guild.OwnerId || IsStaff(member.GuildPermissions))
        {
            LeaveAlone(member, "as staff", ", and is staff");
            return;
        }
        if (IsSpared(trap, member.Id, member.Roles.Select(role => role.Id)))
        {
            LeaveAlone(member, "because of the Never banned list", ", and is on the Never banned list");
            return;
        }

        try
        {
            await Try(() => BanOrKick(member, trap));
        }
        catch (BotProblem e)
        {
            const string stays = " posted in the honeypot and could not be removed";
            bots.Failed(id, member.DisplayName + stays, e.Message, Format.Sanitize(member.DisplayName) + stays);
            await post.DeleteAsync();
            return;
        }

        bots.Change(id, bot => bot.Trap.Caught++);
        var ended = trap.Act == BotTrap.Kick ? "was kicked" : "was banned";
        bots.Wrote(id, member.DisplayName, $"Posted in the honeypot and {ended}", OfCatch(member, ended, "", "bad"));
        await ShowCount();
    }

    private bool IsFirstPost(SocketGuildUser member)
    {
        var now = clock.GetUtcNow();
        foreach (var old in caught.Where(one => now - one.Value > SameCatch))
        {
            caught.TryRemove(old);
        }
        return caught.TryAdd(member.Id, now);
    }

    private void LeaveAlone(SocketGuildUser member, string why, string and) => bots.Wrote(
        id,
        member.DisplayName,
        $"Posted in the honeypot, and was left alone {why}",
        OfCatch(member, "was left alone", and, "warn"));

    private static async Task BanOrKick(SocketGuildUser member, BotTrap trap)
    {
        var reason = new RequestOptions { AuditLogReason = TrapReason };
        await Ban(member.Guild, member, trap.Hours, reason);

        // Discord only deletes messages with a ban, so a kick here is a ban that is lifted at once
        if (trap.Act == BotTrap.Kick)
        {
            await member.Guild.RemoveBanAsync(member.Id, reason);
        }
    }

    // the button on the warning has the new number
    private async Task ShowCount()
    {
        var trap = bots.Get(id).Trap;
        if (trap.Post is null)
        {
            return;
        }

        var (_, post) = await ShowTrap(trap, null, Product.Title);
        bots.Change(id, bot => bot.Trap.Post = post);
    }
}
