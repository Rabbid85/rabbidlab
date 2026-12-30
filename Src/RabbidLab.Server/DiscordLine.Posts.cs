using Discord;
using Discord.Net;
using Discord.WebSocket;

namespace RabbidLab.Server;

// channels, and the posts in them
public sealed partial class DiscordLine
{
    private const int LongestCardTitle = 256;
    private const int LongestCardText = 4000;

    // Discord refuses an empty name or text, and this one doesn't show
    private const string Blank = "\u200b";
    private static readonly Color Purple = new(BotMessage.Purple);

    public IReadOnlyList<BotChannel> Channels()
    {
        var channels = There.TextChannels
            .Where(channel => channel is not SocketThreadChannel and not SocketVoiceChannel)
            .OrderBy(channel => channel.Category?.Position ?? -1)
            .ThenBy(channel => channel.Position);
        return [.. channels.Select(ViewOf)];
    }

    private static BotChannel ViewOf(SocketTextChannel channel) => new(
        TextOf(channel.Id),
        channel.Name,
        channel.Category?.Name ?? "",
        CanEveryoneSee(channel) ? "Everyone" : "Some roles",
        WhyNoPosts(channel));

    private static bool CanEveryoneSee(SocketTextChannel channel)
    {
        var everyone = channel.Guild.EveryoneRole;
        return channel.GetPermissionOverwrite(everyone)?.ViewChannel switch
        {
            PermValue.Allow => true,
            PermValue.Deny => false,
            _ => everyone.Permissions.ViewChannel,
        };
    }

    // null when the bot can post there
    private static string? WhyNoPosts(SocketTextChannel channel)
    {
        var allowed = channel.Guild.CurrentUser.GetPermissions(channel);
        return allowed is { ViewChannel: true, SendMessages: true, EmbedLinks: true }
            ? null
            : $"The bot cannot post in #{channel.Name}. In that channel's settings, under Permissions, add the bot and allow View Channel, Send Messages and Embed Links.";
    }

    // a channel the bot can post in
    private SocketTextChannel Channel(string channel)
    {
        var found = ulong.TryParse(channel, out var number) ? There.GetTextChannel(number) : null;
        if (found is null)
        {
            throw new BotProblem("That channel no longer exists.");
        }
        return WhyNoPosts(found) is { } why ? throw new BotProblem(why) : found;
    }

    private static Embed Card(BotMessage message)
    {
        var card = new EmbedBuilder()
            .WithDescription(Cut(message.Text, LongestCardText))
            .WithColor(new Color(message.Color));
        if (message.Title.Length > 0)
        {
            card.WithTitle(Cut(message.Title, LongestCardTitle));
        }
        return card.Build();
    }

    private static string Cut(string text, int longest) => text.Length > longest ? text[..(longest - 1)] + "…" : text;

    public Task<string> Post(string channel, BotMessage message) => Try(async () =>
    {
        var post = await Channel(channel).SendMessageAsync(embed: Card(message), allowedMentions: AllowedMentions.None);
        return TextOf(post.Id);
    });

    public Task Edit(string channel, string post, BotMessage message) => Try(async () =>
    {
        await Channel(channel).ModifyMessageAsync(NumberOf(post), change => change.Embed = Card(message));
    });

    public Task Delete(string channel, string post) => Try(async () =>
    {
        try
        {
            await Channel(channel).DeleteMessageAsync(NumberOf(post));
        }
        catch (HttpException e) when (e.DiscordCode == DiscordErrorCode.UnknownMessage)
        {
            // deleted in Discord already
        }
    });

    public Task<string> NewChannel(string name, string by) => Try(async () =>
    {
        var made = await There.CreateTextChannelAsync(name, options: Reason(by, "New channel"));
        return TextOf(made.Id);
    });
}
