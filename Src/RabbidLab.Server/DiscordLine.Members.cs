using Discord;
using Discord.WebSocket;

namespace RabbidLab.Server;

// the members of the server, and kicking, banning and timing them out
public sealed partial class DiscordLine
{
    // Discord's limits: 7 days of messages, and 28 days of timeout
    private const int MostHours = 168;
    private const int MostMinutes = 40320;

    public Task<IReadOnlyList<BotMember>> Members() => Try<IReadOnlyList<BotMember>>(async () =>
    {
        var server = There;
        await server.DownloadUsersAsync();
        return [.. server.Users.Select(ViewOf)];
    });

    private BotMember ViewOf(SocketGuildUser member)
    {
        var roles = member.Roles
            .Where(role => !role.IsEveryone)
            .OrderByDescending(role => role.Position)
            .Select(role => role.Name);
        var isTimedOut = member.TimedOutUntil > clock.GetUtcNow();
        return new BotMember(
            TextOf(member.Id),
            member.DisplayName,
            member.Username,
            [.. roles],
            member.JoinedAt?.UtcDateTime,
            member.IsBot,
            isTimedOut ? member.TimedOutUntil?.UtcDateTime : null,
            WhyUntouchable(member));
    }

    public IReadOnlyList<BotRole> Roles()
    {
        var roles = There.Roles
            .Where(role => !role.IsEveryone)
            .OrderByDescending(role => role.Position);
        return [.. roles.Select(role => new BotRole(TextOf(role.Id), role.Name))];
    }

    public Task<string> Act(string member, BotAct act, string by) => Try(() =>
    {
        var found = ulong.TryParse(member, out var number) ? There.GetUser(number) : null;
        return found is null ? throw new BotProblem("That member is no longer in the server.") : Act(found, act, by);
    });

    private async Task<string> Act(SocketGuildUser member, BotAct act, string by)
    {
        if (WhyUntouchable(member) is { } why)
        {
            throw new BotProblem(why);
        }

        await Apply(member, act, Reason(by, act.Reason));
        var (did, ended, tone) = Describe(act);
        var reason = PlainText.Trimmed(act.Reason) is { } given ? $": {given}" : "";
        var text = $"{did} {member.DisplayName}{reason}";
        bots.Wrote(id, by, text, OfModeration(member.DisplayName, ended, by, act.Reason, tone));
        return text;
    }

    private static Task Apply(SocketGuildUser member, BotAct act, RequestOptions reason) => act.What switch
    {
        "ban" => Ban(member.Guild, member, act.Hours, reason),
        "kick" => member.KickAsync(options: reason),
        "timeout" when act.Minutes > 0 => member.SetTimeOutAsync(TimeSpan.FromMinutes(Math.Min(act.Minutes, MostMinutes)), reason),
        "timeout" => member.RemoveTimeOutAsync(reason),
        _ => throw new BotProblem("Select what to do."),
    };

    private static Task Ban(SocketGuild server, IUser user, int hours, RequestOptions reason)
    {
        var messages = TimeSpan.FromHours(Math.Clamp(hours, 0, MostHours));
        return server.BanUserAsync(user, (uint) messages.TotalSeconds, reason);
    }

    // for the log, for its channel, and the tone there
    private static (string Did, string Ended, string Tone) Describe(BotAct act) => act switch
    {
        { What: "ban" } => ("Banned", "was banned", "bad"),
        { What: "kick" } => ("Kicked", "was kicked", "bad"),
        { Minutes: > 0 } => ("Timed out", "was timed out", "warn"),
        _ => ("Lifted the timeout of", "is no longer timed out", "ok"),
    };

    // why Discord would refuse to remove this member, or null
    private static string? WhyUntouchable(SocketGuildUser member)
    {
        var bot = member.Guild.CurrentUser;
        if (member.Id == bot.Id)
        {
            return "This is the bot itself.";
        }
        if (member.Id == member.Guild.OwnerId)
        {
            return "This is the owner of the server. Discord does not allow it.";
        }
        return member.Hierarchy < bot.Hierarchy
            ? null
            : $"{member.DisplayName} has a role that is not below the bot's. Move the bot's role up in Server Settings, Roles.";
    }

    /// <summary>staff can already ban or delete messages, so the honeypot leaves them alone</summary>
    public static bool IsStaff(GuildPermissions can) => can.Administrator || can.BanMembers || can.ManageMessages || can.ManageGuild;

    /// <summary>roles that count as admins: they can manage the server or ban members</summary>
    public static bool IsAdmin(GuildPermissions can) => can.Administrator || can.ManageGuild || can.BanMembers;

    private static bool IsModerator(GuildPermissions can) => IsStaff(can) || can.KickMembers || can.ModerateMembers;
}
