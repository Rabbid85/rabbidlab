using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>adding, starting, stopping and removing bots, their posts and their commands</summary>
public sealed class BotsTests : BotsTestBase
{
    [Fact]
    public async Task A_bot_is_added_from_its_token_and_the_token_never_comes_back()
    {
        await Refused("did not accept", "/check", new { platform = "discord", token = "wrong" });
        await Refused("not in a server yet", "", new { token = FakeBotPlatform.Homeless });
        var found = await Done("/check", new { platform = "discord", token = $" {FakeBotPlatform.Good} " });
        Assert.Equal(2, found.GetProperty("servers").GetArrayLength());

        // a channel of another server and an event that does not exist are left out
        var id = await AddBot(new Dictionary<string, string>
        {
            [Bots.JobDone] = "11",
            [Bots.Alert] = "20",
            ["nothing"] = "10",
        });
        Assert.Equal([Bots.JobDone], Store.Get(id).Tell.Keys);
        Assert.Equal(FakeBotPlatform.Good, Line.Token);

        var list = await Admin.GetStringAsync("/api/bots");
        var one = await Admin.GetStringAsync($"/api/bots/{id}");
        Assert.Contains("\"state\":\"online\"", list);
        Assert.DoesNotContain("oken", list + one);
        Assert.DoesNotContain(FakeBotPlatform.Good, await File.ReadAllTextAsync(Path.Combine(Data, "bots.json")));

        await Refused("already in the list", "", new { token = FakeBotPlatform.Good });
    }

    [Fact]
    public async Task A_new_bot_is_added_once_it_joins_and_works_next_to_another_bot_in_the_same_server()
    {
        var first = await AddBot();
        var check = new { platform = "discord", token = FakeBotPlatform.Homeless };
        var before = await Done("/check", check);
        Assert.Equal(0, before.GetProperty("servers").GetArrayLength());
        Assert.StartsWith("https://", before.GetProperty("invite").GetString());

        App.BotPlatform.Joined = true;
        var after = await Done("/check", check);
        Assert.Equal("Contoso", after.GetProperty("servers")[0].GetProperty("name").GetString());

        var second = await AddBotFrom(new { token = FakeBotPlatform.Homeless, server = "1" });
        Assert.Equal([("LabBot", "1"), ("NewBot", "1")], Store.All().Select(bot => (bot.Name, bot.Server)).Order());
        Assert.True(Store.Line(first).Online);
        Assert.True(Store.Line(second).Online);
    }

    [Fact]
    public async Task Adding_needs_confirm_and_nobody_signed_out_sees_the_bots()
    {
        var unconfirmed = await App.SignedIn(confirmed: false);
        var answer = await unconfirmed.PostAsJsonAsync("/api/bots", new { token = FakeBotPlatform.Good });
        Assert.NotEqual(HttpStatusCode.OK, answer.StatusCode);
        Assert.Empty(Store.All());

        var signedOut = await App.Page().GetAsync("/api/bots");
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
    }

    [Fact]
    public async Task Removing_a_bot_closes_its_connection()
    {
        var id = await AddBot();
        await Done($"/{id}/delete");
        Assert.Empty(Store.All());
        Assert.True(Line.Closed);
    }

    [Fact]
    public async Task A_bot_stops_starts_and_restarts()
    {
        var id = await AddBot();

        await Done($"/{id}/power", new { on = false });
        Assert.Equal("off", await StateOf(id));
        Assert.True(Line.Closed);
        await Refused("stopped", $"/{id}/channels", new { name = "news" });
        await Store.ConnectAll(default);
        Assert.Single(App.BotPlatform.Opened);

        await Done($"/{id}/power", new { on = true });
        Assert.Equal("online", await StateOf(id));
        await Done($"/{id}/restart");
        Assert.Equal(3, App.BotPlatform.Opened.Count);
        Assert.Equal("online", await StateOf(id));
    }

    [Fact]
    public async Task A_refused_sign_in_says_why_until_a_new_token_is_given()
    {
        const string refused = "Discord did not accept this token.";
        App.BotPlatform.Refuses = refused;
        var id = await AddBot();
        var seen = await Read($"/{id}");
        Assert.Equal("failed", seen.GetProperty("state").GetString());
        Assert.Equal(refused, seen.GetProperty("problem").GetString());
        await Store.ConnectAll(default);
        Assert.Single(App.BotPlatform.Opened);

        App.BotPlatform.Refuses = null;
        await Refused("not in Contoso", $"/{id}/token", new { token = FakeBotPlatform.Homeless });
        await Done($"/{id}/token", new { token = FakeBotPlatform.Good });
        Assert.True(Line.Online);
    }

    [Fact]
    public async Task A_new_token_cannot_be_one_that_another_bot_already_uses()
    {
        App.BotPlatform.Joined = true;
        await AddBot();
        var second = await AddBotFrom(new { token = FakeBotPlatform.Homeless, server = "1" });
        await Refused("already in the list", $"/{second}/token", new { token = FakeBotPlatform.Good });
        Assert.Equal("NewBot", Store.Get(second).Name);
        await Done($"/{second}/token", new { token = FakeBotPlatform.Homeless });
    }

    [Fact]
    public async Task Posts_are_written_changed_and_deleted()
    {
        var id = await AddBot();
        var posts = $"/{id}/posts";
        await Refused("Write the text", posts, new { channel = "10", title = "Hi", text = " " });

        var written = await Done(posts, new { channel = "10", title = "Hi", text = "Hello" });
        var post = written.GetProperty("id").GetString()!;
        await Done(posts, new { post, channel = "11", title = "Hi", text = "Hello again" });
        Assert.Equal("Hello again", Assert.Single(Store.Get(id).Posts).Text);

        await Done($"{posts}/{post}/delete");
        Assert.Empty(Store.Get(id).Posts);

        // it changes where it was posted, whatever channel the form says
        Assert.Equal([$"edit 10/{post}: Hello again", $"delete 10/{post}"], Line.Did);
    }

    [Fact]
    public async Task Commands_are_turned_off_and_a_stopped_bot_keeps_them_as_they_were()
    {
        var id = await AddBot();
        var commands = $"/{id}/commands";
        await Done(commands, new { command = "ban", on = false });
        await Refused("Select a command", commands, new { command = "nuke", on = false });
        Assert.Equal(["ban"], Store.Get(id).CommandsOff);
        Assert.Equal(["commands"], Line.Did);

        await Done($"/{id}/power", new { on = false });
        await Refused("stopped", commands, new { command = "kick", on = false });
        Assert.Equal(["ban"], Store.Get(id).CommandsOff);
    }

    [Fact]
    public void A_command_needs_a_role_above_the_member()
    {
        Assert.Null(DiscordLine.Outranked(caller: 1, callerRank: 5, owner: 9, targetRank: 4));
        Assert.NotNull(DiscordLine.Outranked(caller: 1, callerRank: 5, owner: 9, targetRank: 5));
        Assert.Null(DiscordLine.Outranked(caller: 9, callerRank: 0, owner: 9, targetRank: 5));
    }

    [Fact]
    public async Task A_bot_handed_over_on_the_server_is_added_and_its_token_is_taken_away()
    {
        var folder = App.Services.GetRequiredService<DataFolder>();
        var activity = App.Services.GetRequiredService<ActivityLog>();
        var file = Path.Combine(Data, "bot-add.json");
        foreach (var token in new[] { "wrong", FakeBotPlatform.Good })
        {
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { Platform = "discord", Token = token }));
            await BotCommandLine.Take(folder, Store, activity, default);
            Assert.False(File.Exists(file));
        }

        Assert.Equal("LabBot", Assert.Single(Store.All()).Name);
        Assert.True(Line.Online);
        await BotCommandLine.Take(folder, Store, activity, default);
        Assert.Single(Store.All());
    }

    private async Task<string> StateOf(string id)
    {
        var bot = await Read($"/{id}");
        return bot.GetProperty("state").GetString()!;
    }
}
