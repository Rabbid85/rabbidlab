using System.Text.RegularExpressions;
using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>a Slack bot: it posts where it was invited and does only what Slack can</summary>
public sealed class BotSlackTests : BotsTestBase
{
    [Fact]
    public async Task A_Slack_token_is_checked_before_the_bot_is_added()
    {
        await Refused("starts with xoxb-", "/check", new { platform = "slack", token = "xapp-wrong-kind" });
        await Refused("does not accept this token", "/check", new { platform = "slack", token = "xoxb-old" });

        // it is not in #sales
        var id = await AddSlackBot(new() { [Bots.JobFailed] = "C1", [Bots.JobDone] = "C2" });
        var bot = Store.Get(id);
        Assert.Equal(("labbot", "Contoso"), (bot.Name, bot.ServerName));
        Assert.Equal([Bots.JobFailed], bot.Tell.Keys);
    }

    [Fact]
    public async Task News_in_Slack_never_calls_everyone()
    {
        await AddSlackBot(new() { [Bots.JobFailed] = "C1" });
        await Store.Tell(new BotNews(Bots.JobFailed, new BotMessage("Job failed: <!channel>", "No access.", "bad")));
        var (url, body) = App.BotWeb.Asked.Last();
        Assert.Contains("chat.postMessage", url);
        Assert.Contains("C1", body);
        Assert.DoesNotContain("<!channel>", Regex.Unescape(body));
    }

    [Fact]
    public async Task A_Slack_bot_does_only_what_Slack_can()
    {
        var id = await AddSlackBot();
        await Refused("Slack bot cannot do this", $"/{id}/feature", new { feature = Bots.TrapFeature, on = true });
        await Refused("Only a Discord bot", $"/{id}/members/5", new { what = "ban" });
        await Refused("Invite it there", $"/{id}/posts", new { channel = "C2", title = "Hi", text = "Hello" });
    }

    [Fact]
    public async Task A_post_that_is_gone_from_Slack_leaves_the_list_and_a_revoked_token_is_said()
    {
        var id = await AddSlackBot();
        var hello = new { channel = "C1", title = "Hi", text = "Hello" };
        var written = await Done($"/{id}/posts", hello);
        var post = written.GetProperty("id").GetString();
        Assert.Equal("15.01", post);
        App.BotWeb.Slack["chat.delete"] = """{"ok":false,"error":"message_not_found"}""";
        await Done($"/{id}/posts/{post}/delete");
        Assert.Empty(Store.Get(id).Posts);

        App.BotWeb.Slack["chat.postMessage"] = """{"ok":false,"error":"token_revoked"}""";
        await Refused("does not accept this token", $"/{id}/posts", hello);
        Assert.Equal("failed", Store.StateOf(Store.Get(id)).State);
    }

    [Fact]
    public async Task A_Slack_bot_tells_only_what_it_does()
    {
        var id = await AddSlackBot(new() { [Bots.Trapped] = "C1", [Bots.Broken] = "C1" });
        Assert.Equal([Bots.Broken], Store.Get(id).Tell.Keys);
        await Done($"/{id}/tell", new { @event = Bots.Own, channel = "C1" });
        Assert.Equal([Bots.Edited, Bots.Broken], Store.Get(id).Tell.Keys.Order());
        await Refused("Only a Discord bot", $"/{id}/tell", new { @event = Bots.Own, channel = Bots.NewChannel });
    }

    private Task<string> AddSlackBot(Dictionary<string, string>? tell = null) =>
        AddBotFrom(new { platform = "slack", token = FakeBotWeb.Token, tell });
}
