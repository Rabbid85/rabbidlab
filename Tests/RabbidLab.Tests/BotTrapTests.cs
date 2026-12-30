using System.Net.Http.Json;
using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>the honeypot of a bot: its channel, its message, its name and who it leaves alone</summary>
public sealed class BotTrapTests : BotsTestBase
{
    [Fact]
    public async Task The_honeypot_is_kept_and_given_to_Discord()
    {
        var id = await AddBot();
        await Refused("Select what happens", $"/{id}/trap", new { channel = "11", act = "shout", hours = 24 });
        await PutTrapIn(id, "11", "kick", 1);
        await PutTrapIn(id, "11", "kick", 168);

        var trap = Store.Get(id).Trap;
        Assert.Equal(("11", "kick", 168), (trap.Channel, trap.Act, trap.Hours));
        Assert.Equal(["trap 11 kick"], Line.Did);
    }

    [Fact]
    public async Task The_honeypot_changes_its_message_and_its_name_when_each_is_due()
    {
        var id = await AddBotWithTrap("new");
        var first = Store.Get(id).Trap;
        Assert.Equal("13", first.Channel);
        Assert.NotNull(first.Post);
        Assert.Contains(Line.Names[0], TrapWords.Names);

        // the message every day and the name every week, neither before its time
        await Store.ChangeTraps();
        Assert.Equal(["trap new ban named"], Line.Did);
        Store.Change(id, bot => bot.Trap.Words.Since = bot.Trap.Words.Since.AddDays(-1));
        await Store.ChangeTraps();
        await Store.ChangeTraps();
        Assert.Equal(["trap new ban named", "trap 13 ban"], Line.Did);
        Assert.NotEqual(first.Title, Store.Get(id).Trap.Title);

        Store.Change(id, bot => bot.Trap.Name.Since = bot.Trap.Name.Since.AddDays(-7));
        await Store.ChangeTraps();
        Assert.Equal("trap 13 ban named", Line.Did[2]);
        Assert.NotEqual(Line.Names[0], Line.Names[2]);

        var now = Store.Get(id).Trap;
        Assert.Equal((first.Channel, first.Post), (now.Channel, now.Post));
    }

    [Fact]
    public async Task A_honeypot_moved_to_another_channel_takes_its_warning_along()
    {
        var id = await AddBotWithTrap("new");
        var first = Store.Get(id).Trap;

        // a channel that was there already keeps its name
        await PutTrapIn(id, "11", "ban", 24);
        Assert.Equal(["trap 11 ban", $"delete 13/{first.Post}"], Line.Did[1..]);

        // how far back messages are deleted shows nowhere in Discord
        await PutTrapIn(id, "", "ban", 168);
        var trap = Store.Get(id).Trap;
        Assert.Equal(("11", 168), (trap.Channel, trap.Hours));
        Assert.Equal(3, Line.Did.Count);
    }

    [Fact]
    public async Task Changing_the_honeypot_now_needs_a_channel_and_what_to_change()
    {
        var id = await AddBot();
        await Refused("Select a channel for the honeypot first", $"/{id}/trap/change", new { what = "name" });
        await TurnOn(id, Bots.TrapFeature);
        await PutTrapIn(id, "new", "ban", 24);
        await Refused("Select what to change", $"/{id}/trap/change", new { what = "color" });
        Assert.Equal(["trap new ban named"], Line.Did);
        await Done($"/{id}/trap/change", new { what = "name" });
        Assert.Equal("trap 13 ban named", Line.Did[1]);
    }

    [Fact]
    public async Task Your_own_message_and_name_are_checked_and_start_as_what_Discord_shows()
    {
        var id = await AddBotWithTrap("new");
        var shown = Store.Get(id).Trap;
        await Done($"/{id}/trap/words", Words(null, null));
        await Done($"/{id}/trap/name", Name(null));
        var trap = Store.Get(id).Trap;
        Assert.True(trap.Words.Own);
        Assert.True(trap.Name.Own);
        Assert.Equal(shown.Title, trap.Title);
        Assert.Single(Line.Did);

        await Refused("Write a title and a text", $"/{id}/trap/words", Words(" ", "Text"));
        await Refused("200 characters", $"/{id}/trap/words", Words("Title", new string('x', 2001)));
        await Refused("Select how often", $"/{id}/trap/words", Words("Title", "Text", at: "25:00"));
        await Refused("small letters", $"/{id}/trap/name", Name("Two words"));
        Assert.Single(Line.Did);
    }

    [Fact]
    public async Task Your_own_message_and_name_stay_until_the_bot_has_them_again()
    {
        var id = await AddBotWithTrap("new");
        await Done($"/{id}/trap/words", Words("Not here", "You get **banned**.\r\n*Really.*"));
        await Done($"/{id}/trap/name", Name("nope"));
        var mine = Store.Get(id).Trap;
        Assert.Equal(("Not here", "You get **banned**.\n*Really.*"), (mine.Title, mine.Text));
        Assert.Equal(["trap new ban named", "trap 13 ban", "trap 13 ban named"], Line.Did);
        Assert.Equal("nope", Line.Names[^1]);

        // neither time nor a kick changes a word of it, and a new channel gets the same name
        Store.Change(id, bot =>
        {
            var longAgo = bot.Trap.Name.Since.AddDays(-40);
            bot.Trap.Name.Since = longAgo;
            bot.Trap.Words.Since = longAgo;
        });
        await Store.ChangeTraps();
        await PutTrapIn(id, "", "kick", 24);
        await PutTrapIn(id, "new", "kick", 24);
        var kept = Store.Get(id).Trap;
        Assert.Equal((mine.Title, mine.Text), (kept.Title, kept.Text));
        Assert.Equal(["trap 13 kick", "trap new kick named"], Line.Did[3..5]);
        Assert.Equal("nope", Line.Names[^1]);

        await Done($"/{id}/trap/words", Words(null, null, isOwn: false));
        Assert.Equal(mine.Title, Store.Get(id).Trap.Title);
        await Done($"/{id}/trap/change", new { what = "words" });
        Assert.NotEqual(mine.Text, Store.Get(id).Trap.Text);
        Assert.DoesNotContain("banned", Store.Get(id).Trap.Text);
    }

    [Fact]
    public async Task A_honeypot_warning_from_an_older_version_is_posted_again_once()
    {
        var id = await AddBotWithTrap("11");
        Store.Change(id, bot => bot.Trap.Look = 0);
        await Store.ChangeTraps();
        await Store.ChangeTraps();
        Assert.Equal(["trap 11 ban", "trap 11 ban"], Line.Did);
    }

    [Fact]
    public async Task Members_and_roles_on_the_list_are_left_alone()
    {
        var id = await AddBot();
        var members = await Read($"/{id}/members");
        Assert.Equal("Officers", members.GetProperty("roles")[0].GetProperty("name").GetString());

        var everyone = new { id = "everyone", name = "Everyone", role = true };
        var officers = new { id = "70", name = "Officers", role = true };
        var alex = new { id = "5", name = "Alex", role = false };
        await Refused("Select a member or a role", $"/{id}/trap/spared", new { spared = new[] { everyone } });
        await Refused("Select a member or a role", $"/{id}/trap/spared", new { spared = new object?[] { null } });
        await Done($"/{id}/trap/spared", new { spared = new[] { officers, alex } });

        var trap = Store.Get(id).Trap;
        Assert.True(DiscordLine.IsSpared(trap, 5, []));
        Assert.True(DiscordLine.IsSpared(trap, 6, [71, 70]));
        Assert.False(DiscordLine.IsSpared(trap, 6, [71]));

        // the number of a role is not the number of a member
        Assert.False(DiscordLine.IsSpared(trap, 70, [5]));
    }

    private async Task<string> AddBotWithTrap(string channel)
    {
        var id = await AddBot();
        await TurnOn(id, Bots.TrapFeature);
        await PutTrapIn(id, channel, "ban", 24);
        return id;
    }

    private Task PutTrapIn(string id, string channel, string act, int hours) =>
        Done($"/{id}/trap", new { channel, act, hours });

    private static object Words(string? title, string? text, bool isOwn = true, string at = "03:00") =>
        new { own = isOwn, often = "day", at, title, text };

    private static object Name(string? name) => new { own = true, often = "month", date = 15, at = "18:30", name };
}
