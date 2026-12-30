using System.Globalization;
using System.Net;
using Discord;
using Discord.Net;
using Discord.Rest;

namespace RabbidLab.Server;

/// <summary>a command a bot answers in Discord. Needs is checked here as well as by Discord, Who says it in words</summary>
public sealed record BotCommand(string Name, string About, GuildPermission Needs, string Who);

public sealed class DiscordPlatform(BotHttp http, TimeProvider clock, ILogger<DiscordPlatform> log) : IBotPlatform
{
    public const string BadToken = "Discord does not accept this token. Reset it in the Developer Portal, under Bot, and paste the new one.";

    // what a bot asks for when it is added to a server, never Administrator
    private const GuildPermission Needs =
        GuildPermission.ViewChannel
        | GuildPermission.SendMessages
        | GuildPermission.ReadMessageHistory
        | GuildPermission.EmbedLinks
        | GuildPermission.ManageMessages
        | GuildPermission.ManageChannels
        | GuildPermission.ManageRoles
        | GuildPermission.KickMembers
        | GuildPermission.BanMembers
        | GuildPermission.ModerateMembers;

    public static readonly BotCommand[] Commands =
    [
        new("ban", "Bans a member and can delete their messages.", GuildPermission.BanMembers, "Members who can ban"),
        new("unban", "Lifts a ban.", GuildPermission.BanMembers, "Members who can ban"),
        new("kick", "Removes a member. They can join again.", GuildPermission.KickMembers, "Members who can kick"),
        new("timeout", "Stops a member from posting for a while.", GuildPermission.ModerateMembers, "Members who can time out"),
        new("clear", "Deletes the newest posts in a channel.", GuildPermission.ManageMessages, "Members who can manage messages"),
    ];

    public string Id => Bots.Discord;
    public string Name => "Discord";
    public IReadOnlyList<string> Can => Bots.Features;

    public async Task<BotFound> Check(string token, CancellationToken stop)
    {
        using var rest = new DiscordRestClient();
        try
        {
            await rest.LoginAsync(TokenType.Bot, token);
            var app = await rest.GetApplicationInfoAsync();
            var servers = new List<BotServer>();
            foreach (var server in await rest.GetGuildsAsync())
            {
                servers.Add(new BotServer(TextOf(server.Id), server.Name, await ReadChannels(server)));
            }
            return new BotFound(rest.CurrentUser.Username, [.. servers.OrderBy(server => server.Name)], Invite(app.Id));
        }
        catch (Exception e) when (IsBadToken(e))
        {
            throw new BotProblem(BadToken);
        }
        catch (Exception e) when (e is HttpException or HttpRequestException or TimeoutException or TaskCanceledException)
        {
            throw new BotProblem($"Discord could not be reached: {e.Message}");
        }
    }

    private static async Task<IReadOnlyList<BotPlace>> ReadChannels(RestGuild server)
    {
        var channels = await server.GetTextChannelsAsync();
        return
        [
            .. channels
                .Where(channel => channel is not RestVoiceChannel)
                .OrderBy(channel => channel.Position)
                .Select(channel => new BotPlace(TextOf(channel.Id), channel.Name)),
        ];
    }

    private static string Invite(ulong app) =>
        $"https://discord.com/oauth2/authorize?client_id={app}&scope=bot+applications.commands&permissions={(ulong) Needs}";

    public static bool IsBadToken(Exception e) => e is ArgumentException or HttpException { HttpCode: HttpStatusCode.Unauthorized };

    /// <summary>Discord's ids are numbers too big for the page, so everything here has them as text</summary>
    public static string TextOf(ulong id) => id.ToString(CultureInfo.InvariantCulture);

    public IBotLine Open(string bot, string token, Bots bots) => new DiscordLine(bot, token, bots, http, clock, log);
}
