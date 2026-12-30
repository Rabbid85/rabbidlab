using Discord;
using Discord.Net;
using Discord.WebSocket;

namespace RabbidLab.Server;

// New members must agree: the server is closed to whoever has no Member role
public sealed partial class DiscordLine
{
    private const string AgreeFailed = "That did not work. Please tell a member of staff.";
    private static readonly TimeSpan AnswerShown = TimeSpan.FromSeconds(10);

    // whoever is already in the server gets the role first, so nobody loses a channel
    private async Task StartAgreeing(SocketGuild server, SocketTextChannel rules, RequestOptions reason)
    {
        var role = await FindOrMakeRole(server, reason);
        await GiveToAll(server, role, reason);
        await OpenToAll(rules, reason);

        // a channel that names @everyone itself would stay open to new people
        var open = server.Channels.Where(channel => channel.Id != rules.Id && IsOpenByItself(channel)).ToList();
        bots.Change(id, bot => bot.Rules.Opened = [.. bot.Rules.Opened.Union(open.Select(channel => TextOf(channel.Id)))]);
        foreach (var channel in open)
        {
            await SetView(channel, PermValue.Inherit, reason);
        }
        await SetView(server.EveryoneRole, false, reason);
        bots.Change(id, bot => bot.Rules.Agree = true);
    }

    private static bool IsOpenByItself(SocketGuildChannel channel) =>
        channel is not SocketThreadChannel
        && channel.GetPermissionOverwrite(channel.Guild.EveryoneRole)?.ViewChannel == PermValue.Allow;

    private static async Task GiveToAll(SocketGuild server, ulong role, RequestOptions reason)
    {
        foreach (var member in await server.GetUsersAsync().FlattenAsync())
        {
            if (member.RoleIds.Contains(role))
            {
                continue;
            }

            try
            {
                await member.AddRoleAsync(role, reason);
            }
            catch (HttpException e) when (e.DiscordCode == DiscordErrorCode.UnknownMember)
            {
                // left since the list was read
            }
        }
    }

    public Task StopAgreeing(string by) => Try(async () =>
    {
        var server = There;
        var rules = bots.Get(id).Rules;
        await OpenAgain(server, Reason(by, "Members no longer have to agree"));
        if (rules is not { Channel: { } channel, Post: { } post } || server.GetTextChannel(NumberOf(channel)) is not { } there)
        {
            return;
        }

        try
        {
            await there.ModifyMessageAsync(NumberOf(post), change => change.Components = NoButton);
        }
        catch (HttpException e) when (e.DiscordCode == DiscordErrorCode.UnknownMessage)
        {
            // somebody deleted the post
        }
    });

    private async Task OpenAgain(SocketGuild server, RequestOptions reason)
    {
        await SetView(server.EveryoneRole, true, reason);
        foreach (var opened in bots.Get(id).Rules.Opened)
        {
            if (server.GetChannel(NumberOf(opened)) is { } channel)
            {
                await SetView(channel, PermValue.Allow, reason);
            }
        }
        bots.Change(id, bot =>
        {
            bot.Rules.Agree = false;
            bot.Rules.Opened = [];
        });
    }

    // everyone can read this channel, only the bot and staff can post in it
    private static async Task OpenToAll(SocketTextChannel channel, RequestOptions reason)
    {
        var bot = channel.Guild.CurrentUser;
        var forBot = channel.GetPermissionOverwrite(bot) ?? OverwritePermissions.InheritAll;
        await channel.AddPermissionOverwriteAsync(
            bot,
            forBot.Modify(viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, embedLinks: PermValue.Allow),
            reason);

        var everyone = channel.Guild.EveryoneRole;
        var forAll = channel.GetPermissionOverwrite(everyone) ?? OverwritePermissions.InheritAll;
        await channel.AddPermissionOverwriteAsync(
            everyone,
            forAll.Modify(viewChannel: PermValue.Allow, readMessageHistory: PermValue.Allow, sendMessages: PermValue.Deny),
            reason);
    }

    private async Task<ulong> FindOrMakeRole(SocketGuild server, RequestOptions reason)
    {
        if (ulong.TryParse(bots.Get(id).Rules.Role, out var known) && server.GetRole(known) is { } role)
        {
            await SetView(role, true, reason);
            return known;
        }

        var made = await server.CreateRoleAsync(
            MemberRole,
            new GuildPermissions(viewChannel: true),
            isHoisted: false,
            isMentionable: false,
            options: reason);
        bots.Change(id, bot => bot.Rules.Role = TextOf(made.Id));
        return made.Id;
    }

    private static async Task SetView(SocketRole role, bool view, RequestOptions reason)
    {
        if (role.Permissions.ViewChannel != view)
        {
            await role.ModifyAsync(change => change.Permissions = role.Permissions.Modify(viewChannel: view), reason);
        }
    }

    private static Task SetView(SocketGuildChannel channel, PermValue view, RequestOptions reason)
    {
        var everyone = channel.Guild.EveryoneRole;
        var now = channel.GetPermissionOverwrite(everyone) ?? OverwritePermissions.InheritAll;
        return channel.AddPermissionOverwriteAsync(everyone, now.Modify(viewChannel: view), reason);
    }

    private async Task OnButton(SocketMessageComponent button)
    {
        if (button.Data.CustomId == TrapCount)
        {
            await button.DeferAsync(ephemeral: true);
            var caught = bots.Read(id, bot => bot.Trap.Caught);
            await Answer(button, $"Spam bots caught by this channel: {caught}. Do not send a message here.");
            return;
        }
        if (button.Data.CustomId != AgreeButton || button.User is not SocketGuildUser member || !IsMine(member.Guild))
        {
            return;
        }

        await button.DeferAsync(ephemeral: true);
        var text = await Agree(member, button.Message.Id);
        if (text == AgreeFailed)
        {
            await button.FollowupAsync(text, ephemeral: true);
            return;
        }
        await Answer(button, text);
    }

    // only whoever selected the button sees it, and it deletes itself while Discord counts down
    private async Task Answer(SocketMessageComponent button, string text)
    {
        var gone = TimestampTag.FormatFromDateTimeOffset(clock.GetUtcNow() + AnswerShown, TimestampTagStyles.Relative);
        var answer = await button.FollowupAsync($"{text}\n-# Deletes {gone}", ephemeral: true, allowedMentions: AllowedMentions.None);
        await Task.Delay(AnswerShown);
        try
        {
            await answer.DeleteAsync();
        }
        catch (HttpException e) when (e.DiscordCode == DiscordErrorCode.UnknownMessage)
        {
            // dismissed already
        }
    }

    private async Task<string> Agree(SocketGuildUser member, ulong post)
    {
        var rules = bots.Get(id).Rules;
        if (!rules.Agree || rules.Post != TextOf(post) || !ulong.TryParse(rules.Role, out var role))
        {
            return "This button is no longer used.";
        }
        if (member.Roles.Any(has => has.Id == role))
        {
            return "You have already agreed.";
        }
        if (!await GiveRole(member, role, "Agreed to the rules"))
        {
            return AgreeFailed;
        }

        bots.Wrote(id, member.DisplayName, "Agreed to the rules", OfAgree(member));
        _ = RunInBackground(() => Greet(BotWelcome.Agree, member.Guild, member));

        var general = member.Guild.TextChannels.FirstOrDefault(channel => channel.Name == "general");
        var start = general is null ? "" : $" Start in {general.Mention}.";
        return $"Thanks. You have the {MentionUtils.MentionRole(role)} role now, and the other channels are open.{start}";
    }

    private async Task<bool> GiveRole(SocketGuildUser member, ulong role, string why)
    {
        try
        {
            await Try(() => member.AddRoleAsync(role, new RequestOptions { AuditLogReason = why }));
            return true;
        }
        catch (BotProblem e)
        {
            const string what = $"The {MemberRole} role could not be given to ";
            bots.Failed(id, what + member.DisplayName, e.Message, what + Format.Sanitize(member.DisplayName));
            return false;
        }
    }

    // other bots can't select the button, and only staff can add one
    private async Task LetBotIn(SocketGuildUser member)
    {
        var rules = bots.Get(id).Rules;
        if (rules.Agree && ulong.TryParse(rules.Role, out var role))
        {
            await GiveRole(member, role, "A bot, so it cannot agree to the rules itself");
        }
    }
}
