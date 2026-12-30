using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>the rules of a server: where they can go, and how they are read and written</summary>
public sealed class BotRulesTests : BotsTestBase
{
    [Fact]
    public async Task Turning_rules_off_opens_the_server_again()
    {
        var id = await AddBot();
        PutRulesIn(id, "10");
        await TurnOff(id, Bots.RulesFeature);
        Assert.Equal(["stop agreeing"], Line.Did);
        Assert.DoesNotContain(Bots.RulesFeature, Store.Get(id).Features);
    }

    [Fact]
    public async Task The_rules_and_the_honeypot_are_never_in_the_same_channel()
    {
        var id = await AddBot();
        PutRulesIn(id, "10");
        await Refused("The rules are in that channel", $"/{id}/trap", new { channel = "10", act = "ban", hours = 24 });

        await TurnOn(id, Bots.TrapFeature);
        await Done($"/{id}/trap", new { channel = "11", act = "ban", hours = 24 });
        await Refused("The honeypot is in that channel", $"/{id}/rules", new { channel = "11", text = "Be kind", agree = false });
        Assert.Equal("10", Store.Get(id).Rules.Channel);
        Assert.Equal(["trap 11 ban"], Line.Did);
    }

    [Fact]
    public void Rules_are_read_numbered_and_written_back()
    {
        var rules = BotRules.Read("1. Be kind\nNo insults.\n\n\nNo spam\n\n*Thanks for reading.*");
        List<BotRule> expected =
        [
            new("Be kind", "No insults."),
            new("No spam", ""),
            new("", "*Thanks for reading.*"),
        ];
        Assert.Equal(expected, rules);

        var numbered = BotRules.Numbered(rules).ToList();
        Assert.Equal(["1. Be kind", "2. No spam", ""], numbered.Select(rule => rule.Name));
        Assert.Equal("Be kind\nNo insults.\n\nNo spam\n\n*Thanks for reading.*", BotRules.Write(numbered));

        var post = BotRules.Post(rules);
        Assert.Equal("**1. Be kind**\nNo insults.\n\n**2. No spam**\n\n*Thanks for reading.*", post);
        Assert.Equal(rules, BotRules.Read(post));
    }

    [Fact]
    public void A_rule_keeps_its_formatting_and_its_name_is_plain()
    {
        var rules = BotRules.Read(
            "## **Give us details**\nAdd these:\n- a picture\n- *the error*\n\n- first\n- *second*\n\n~~Old~~ name");
        List<BotRule> expected =
        [
            new("Give us details", "Add these:\n- a picture\n- *the error*"),
            new("first", "- *second*"),
            new("Old name", ""),
        ];
        Assert.Equal(expected, rules);
        Assert.Equal(rules, BotRules.Read(BotRules.Post(rules)));
    }

    [Fact]
    public void Rules_that_are_empty_or_too_long_for_one_post_are_refused()
    {
        Assert.Null(BotRules.Problem([new BotRule("Be kind", "No insults.")]));
        Assert.NotNull(BotRules.Problem([]));
        Assert.Contains("too long for one post", BotRules.Problem([new BotRule("Long", new string('x', 4096))]));
    }

    [Fact]
    public void Channel_names_in_the_rules_become_links_and_back()
    {
        var channels = new Dictionary<string, string> { ["help"] = "10" };
        Assert.Equal("Ask in <#10>, not #nowhere", BotRules.LinkChannels("Ask in #help, not #nowhere", channels));
        Assert.Equal("Ask in #help", BotRules.NameChannels("Ask in <#10>", id => id == "10" ? "help" : null));
    }

    private void PutRulesIn(string id, string channel) => Store.Change(id, bot =>
    {
        bot.Rules.Agree = true;
        bot.Rules.Channel = channel;
        bot.Features.Add(Bots.RulesFeature);
    });
}
