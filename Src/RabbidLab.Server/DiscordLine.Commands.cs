using Discord;
using Discord.WebSocket;

namespace RabbidLab.Server;

// the slash commands
public sealed partial class DiscordLine
{
    private const string TurnedOff = "This command is turned off.";

    // Discord deletes in bulk only what is less than two weeks old
    private static readonly TimeSpan OldestToClear = TimeSpan.FromDays(13.9);

    public Task SetCommands() => Try(async () =>
    {
        var bot = bots.Get(id);
        var isOn = bot.Features.Contains(Bots.CommandsFeature);
        var commands = DiscordPlatform.Commands.Where(command => isOn && !bot.CommandsOff.Contains(command.Name));
        ApplicationCommandProperties[] built = [.. commands.Select(Build)];
        await There.BulkOverwriteApplicationCommandAsync(built);

        // commands this bot registered somewhere else would be listed twice, and nothing would answer them
        if (built.Length > 0)
        {
            await client.BulkOverwriteGlobalApplicationCommandsAsync([]);
        }
    });

    private static SlashCommandProperties Build(BotCommand command)
    {
        var built = new SlashCommandBuilder()
            .WithName(command.Name)
            .WithDescription(command.About)
            .WithDefaultMemberPermissions(command.Needs);
        if (command.Name == "clear")
        {
            var count = NumberOption("count", "How many, up to 100", isRequired: true).WithMinValue(1).WithMaxValue(100);
            return built.AddOption(count).Build();
        }

        var who = command.Name is "ban" or "unban" ? "The member, or the ID of any account" : "The member";
        built.AddOption("user", ApplicationCommandOptionType.User, who, isRequired: true);
        if (command.Name == "timeout")
        {
            built.AddOption(NumberOption("length", "How long", isRequired: true)
                .AddChoice("Remove the timeout", 0)
                .AddChoice("5 minutes", 5)
                .AddChoice("1 hour", 60)
                .AddChoice("1 day", 1440)
                .AddChoice("1 week", 10080)
                .AddChoice("28 days", MostMinutes));
        }

        built.AddOption(new SlashCommandOptionBuilder()
            .WithName("reason")
            .WithDescription("Goes in the server's audit log")
            .WithType(ApplicationCommandOptionType.String)
            .WithRequired(false)
            .WithMaxLength(400));
        if (command.Name == "ban")
        {
            built.AddOption(NumberOption("delete-messages", "Delete what they wrote in this time", isRequired: false)
                .AddChoice("None", 0)
                .AddChoice("Last hour", 1)
                .AddChoice("Last 24 hours", 24)
                .AddChoice("Last 7 days", MostHours));
        }
        return built.Build();
    }

    private static SlashCommandOptionBuilder NumberOption(string name, string about, bool isRequired) => new SlashCommandOptionBuilder()
        .WithName(name)
        .WithDescription(about)
        .WithType(ApplicationCommandOptionType.Integer)
        .WithRequired(isRequired);

    private async Task OnCommand(SocketSlashCommand command)
    {
        await command.DeferAsync(ephemeral: true);
        string answer;
        try
        {
            answer = await Try(() => Run(command));
        }
        catch (BotProblem e)
        {
            answer = e.Message;
        }
        await command.FollowupAsync(answer, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    private async Task<string> Run(SocketSlashCommand command)
    {
        if (command.User is not SocketGuildUser caller || !IsMine(caller.Guild) || FindCommand(command.CommandName) is not { } known)
        {
            return TurnedOff;
        }
        if (!caller.GuildPermissions.Has(known.Needs))
        {
            return "You do not have the permission for this in the server.";
        }
        if (known.Name == "clear")
        {
            return await Clear(command, caller);
        }

        var user = (IUser) OptionOf(command, "user")!;
        var act = new BotAct(
            known.Name,
            OptionOf(command, "reason") as string,
            NumberIn(command, "length"),
            NumberIn(command, "delete-messages"));
        if (known.Name == "unban")
        {
            return await Unban(caller, user, act.Reason);
        }
        if (caller.Guild.GetUser(user.Id) is { } member)
        {
            return await ActOnMember(caller, member, act);
        }
        return known.Name == "ban" ? await BanStranger(caller, user, act) : "That account is not in this server.";
    }

    // null when it is turned off
    private BotCommand? FindCommand(string name)
    {
        var isOn = bots.Read(id, bot => bot.Features.Contains(Bots.CommandsFeature) && !bot.CommandsOff.Contains(name));
        return isOn ? DiscordPlatform.Commands.FirstOrDefault(command => command.Name == name) : null;
    }

    private static object? OptionOf(SocketSlashCommand command, string name) =>
        command.Data.Options.FirstOrDefault(option => option.Name == name)?.Value;

    // 0 when it was left out
    private static int NumberIn(SocketSlashCommand command, string name) => OptionOf(command, name) is long number ? (int) number : 0;

    private async Task<string> Unban(SocketGuildUser caller, IUser user, string? reason)
    {
        await caller.Guild.RemoveBanAsync(user, Reason(caller.DisplayName, reason));
        var news = OfModeration(user.Username, "is no longer banned", caller.DisplayName, reason, "ok");
        bots.Wrote(id, caller.DisplayName, $"Lifted the ban of {user.Username}", news);
        return $"The ban of {Format.Sanitize(user.Username)} was lifted.";
    }

    // an account can be banned before it ever joins
    private async Task<string> BanStranger(SocketGuildUser caller, IUser user, BotAct act)
    {
        await Ban(caller.Guild, user, act.Hours, Reason(caller.DisplayName, act.Reason));
        var news = OfModeration(user.Username, "was banned", caller.DisplayName, act.Reason, "bad");
        bots.Wrote(id, caller.DisplayName, $"Banned {user.Username}, who was not in the server", news);
        return $"{Format.Sanitize(user.Username)} was banned.";
    }

    private async Task<string> ActOnMember(SocketGuildUser caller, SocketGuildUser member, BotAct act)
    {
        if (Outranked(caller.Id, caller.Hierarchy, caller.Guild.OwnerId, member.Hierarchy) is { } no)
        {
            return no;
        }

        await Act(member, act, caller.DisplayName);
        var ended = act switch
        {
            { What: "ban" } => "was banned",
            { What: "kick" } => "was kicked",
            { Minutes: > 0 } => "is timed out",
            _ => "is no longer timed out",
        };
        return $"{Format.Sanitize(member.DisplayName)} {ended}.";
    }

    /// <summary>Discord's own rule, that nobody acts on a role at or above theirs. Null when it is fine</summary>
    public static string? Outranked(ulong caller, int callerRank, ulong owner, int targetRank) =>
        caller == owner || callerRank > targetRank ? null : "Their role is not below yours.";

    private async Task<string> Clear(SocketSlashCommand command, SocketGuildUser caller)
    {
        if (command.Channel is not SocketTextChannel channel)
        {
            return "This works in a text channel.";
        }
        if (!caller.GetPermissions(channel).ManageMessages)
        {
            return "You do not have the permission for this in this channel.";
        }

        var newest = await channel.GetMessagesAsync(NumberIn(command, "count")).FlattenAsync();
        var posts = newest.Where(post => clock.GetUtcNow() - post.Timestamp < OldestToClear).ToList();
        if (posts.Count == 0)
        {
            return "Nothing to delete. Posts older than two weeks have to be deleted one at a time.";
        }

        await channel.DeleteMessagesAsync(posts, Reason(caller.DisplayName, "Clear posts"));
        bots.Wrote(
            id,
            caller.DisplayName,
            $"Deleted {PlainText.Count(posts.Count, "post", "posts")} in #{channel.Name}",
            OfClear(posts.Count, caller.DisplayName, channel.Name));
        return $"Posts deleted: {posts.Count}.";
    }
}
