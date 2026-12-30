using System.Globalization;
using Discord;
using Discord.Net;
using Discord.WebSocket;

namespace RabbidLab.Server;

// the rules post
public sealed partial class DiscordLine
{
    public const string AgreeButton = "rules-agree";
    private const string RulesTitle = "Server rules";
    private const string MemberRole = "Member";

    private static readonly MessageComponent NoButton = new ComponentBuilder().Build();

    // rules this bot posted before it was added here are kept, not posted twice
    private async Task FindRules(SocketGuild server)
    {
        var channels = server.TextChannels.Where(channel =>
            channel.Id == server.RulesChannel?.Id || channel.Name.Contains("rules", StringComparison.OrdinalIgnoreCase));
        foreach (var channel in channels)
        {
            if (await FindRulesPost(channel) is { } post)
            {
                KeepRules(channel, post);
                return;
            }
        }
    }

    private async Task<IMessage?> FindRulesPost(SocketTextChannel channel)
    {
        try
        {
            var posts = await channel.GetMessagesAsync(50).FlattenAsync();
            return posts.FirstOrDefault(post => post.Author.Id == client.CurrentUser.Id && post.Embeds.Any(IsRules));
        }
        catch (HttpException)
        {
            // not a channel it can read
            return null;
        }
    }

    private static bool IsRules(IEmbed card) => card.Title == RulesTitle;

    private void KeepRules(SocketTextChannel channel, IMessage post)
    {
        var text = BotRules.Write(ReadCard(channel.Guild, post.Embeds.First(IsRules)));
        var role = post.Components.Count > 0 ? channel.Guild.Roles.FirstOrDefault(role => role.Name == MemberRole) : null;
        bots.Change(id, bot =>
        {
            bot.Rules.Channel = TextOf(channel.Id);
            bot.Rules.Post = TextOf(post.Id);
            bot.Rules.Text = text;
            bot.Rules.Agree = role is not null;
            bot.Rules.Role = role is null ? null : TextOf(role.Id);
            if (!bot.Features.Contains(Bots.RulesFeature))
            {
                bot.Features.Add(Bots.RulesFeature);
            }
        });
        bots.Wrote(id, Product.Title, $"Found the rules it already posted in #{channel.Name}");
    }

    private static IEnumerable<BotRule> ReadCard(SocketGuild server, IEmbed card)
    {
        // before 1.1.599 every rule was a field of its own
        if (card.Fields.Length > 0)
        {
            return card.Fields.Select(field => new BotRule(WithoutBlank(field.Name), NameChannels(server, WithoutBlank(field.Value))));
        }
        return BotRules.Read(NameChannels(server, card.Description ?? ""));
    }

    private static string WithoutBlank(string text) => text == Blank ? "" : text;

    private static string NameChannels(SocketGuild server, string text) =>
        BotRules.NameChannels(text, channel => server.GetChannel(NumberOf(channel))?.Name);

    public Task SaveRules(string channel, string text, bool agree, string by) => Try(async () =>
    {
        var server = There;
        var rules = ReadRules(server, text);
        var to = Channel(channel);
        var saved = bots.Get(id).Rules;
        if (agree != saved.Agree)
        {
            CheckCanAgree(server, agree);
        }

        var old = await RulesPost(server, saved);
        var post = await PostRules(to, rules, agree, old);
        bots.Change(id, bot =>
        {
            bot.Rules.Channel = channel;
            bot.Rules.Post = post;
            bot.Rules.Text = text;
        });

        if (agree && !saved.Agree)
        {
            await StartAgreeing(server, to, Reason(by, "Members must agree to the rules"));
        }
        else if (agree)
        {
            await OpenToAll(to, Reason(by, "Rules"));
        }
        else if (saved.Agree)
        {
            await OpenAgain(server, Reason(by, "Members no longer have to agree"));
        }
        bots.Wrote(id, by, old is null ? $"Rules posted in #{to.Name}" : "Rules changed");
    });

    private static List<BotRule> ReadRules(SocketGuild server, string text)
    {
        var channels = server.TextChannels
            .GroupBy(channel => channel.Name)
            .ToDictionary(same => same.Key, same => TextOf(same.First().Id));
        var rules = BotRules.Read(text)
            .Select(rule => rule with { Text = BotRules.LinkChannels(rule.Text, channels) })
            .ToList();
        return BotRules.Problem(rules) is { } problem ? throw new BotProblem(problem) : rules;
    }

    private static void CheckCanAgree(SocketGuild server, bool agree)
    {
        if (!server.CurrentUser.GuildPermissions.ManageRoles)
        {
            throw new BotProblem("The bot needs the Manage Roles permission for New members must agree. Add it in Server Settings, Roles.");
        }

        // something else already decides who gets in, and giving everybody the role would let them all through
        if (agree && !server.EveryoneRole.Permissions.ViewChannel)
        {
            throw new BotProblem("This server already hides its channels from @everyone. Turn View Channels on for @everyone in Server Settings, Roles, then save again.");
        }
    }

    private static async Task<IMessage?> RulesPost(SocketGuild server, BotRulesPost saved)
    {
        if (saved is not { Channel: { } channel, Post: { } post } || server.GetTextChannel(NumberOf(channel)) is not { } there)
        {
            return null;
        }
        return await there.GetMessageAsync(NumberOf(post));
    }

    // changes the old post, or moves it when it is in another channel
    private async Task<string> PostRules(SocketTextChannel to, List<BotRule> rules, bool agree, IMessage? old)
    {
        var card = RulesCard(rules);
        var button = agree ? new ComponentBuilder().WithButton("I agree", AgreeButton, ButtonStyle.Success).Build() : NoButton;
        if (old is not null && old.Channel.Id == to.Id)
        {
            await to.ModifyMessageAsync(old.Id, change =>
            {
                change.Embed = card;
                change.Components = button;
            });
            return TextOf(old.Id);
        }

        var post = await to.SendMessageAsync(embed: card, components: agree ? button : null);
        if (old is not null)
        {
            await old.DeleteAsync();
        }
        return TextOf(post.Id);
    }

    // not as fields, only the text of an embed is sure to show headings and lists
    private Embed RulesCard(List<BotRule> rules)
    {
        var today = clock.GetLocalNow().ToString("MMMM d, yyyy", CultureInfo.GetCultureInfo("en-US"));
        return new EmbedBuilder()
            .WithTitle(RulesTitle)
            .WithColor(Purple)
            .WithDescription(BotRules.Post(rules))
            .WithFooter($"Last changed {today}")
            .Build();
    }
}
