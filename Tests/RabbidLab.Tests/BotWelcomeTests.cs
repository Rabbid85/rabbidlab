using Discord;
using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>greeting people, and who can type in the welcome channel</summary>
public sealed class BotWelcomeTests : BotsTestBase
{
    [Fact]
    public async Task Welcome_starts_as_the_server_greets_people_now()
    {
        var id = await AddBot();
        var greeting = new BotNative("11", true, false);
        Line.Greeting = greeting;
        await Refused("Select a channel", $"/{id}/welcome/leave", new { on = true, by = "bot" });
        await TurnOn(id, Bots.WelcomeFeature);

        Assert.Equal(greeting, Line.Greeting);
        var welcome = Store.Get(id).Welcome;
        Assert.Equal("11", welcome.Channel);
        Assert.Equal(BotWelcome.Admins, welcome.Typers);
        Assert.True(welcome.Of(BotWelcome.Join) is { On: true, By: BotGreeting.Discord });
        Assert.All(BotWelcome.Kinds.Skip(1), kind => Assert.False(welcome.Of(kind).On));
        Assert.DoesNotContain(BotWelcome.Kinds, kind => DiscordLine.Greets(Store.Get(id), kind));

        var seen = await Read($"/{id}");
        Assert.Equal(4, seen.GetProperty("welcome").GetProperty("members").GetInt32());
    }

    [Fact]
    public async Task Nobody_is_announced_twice()
    {
        var id = await AddBot();
        var join = $"/{id}/welcome/join";
        await TurnOn(id, Bots.WelcomeFeature);

        await Done(join, new { on = true, by = "bot", channel = "11" });
        Assert.Equal(new BotNative("10", false, true), Line.Greeting);
        Assert.True(DiscordLine.Greets(Store.Get(id), BotWelcome.Join));
        Assert.Equal("11", Store.Get(id).Welcome.Of(BotWelcome.Join).Channel);

        // Discord greets people again while Welcome is off
        await TurnOff(id, Bots.WelcomeFeature);
        Assert.True(Line.Greeting.Joins);
        Assert.False(DiscordLine.Greets(Store.Get(id), BotWelcome.Join));
        await TurnOn(id, Bots.WelcomeFeature);
        Assert.False(Line.Greeting.Joins);

        // Discord has one channel for everything it posts
        await Done(join, new { on = true, by = "discord", channel = "11" });
        Assert.Equal(new BotNative("10", true, true), Line.Greeting);
        Assert.Null(Store.Get(id).Welcome.Of(BotWelcome.Join).Channel);
        await Done($"/{id}/welcome", new { channel = "11" });
        Assert.Equal(new BotNative("11", true, true), Line.Greeting);
        await Done(join, new { on = false, by = "discord" });
        Assert.Equal(new BotNative("11", false, true), Line.Greeting);
    }

    [Fact]
    public async Task Welcome_messages_are_checked_before_they_are_saved()
    {
        var id = await AddBot();
        var leave = $"/{id}/welcome/leave";
        await TurnOn(id, Bots.WelcomeFeature);

        await Refused("who writes it", leave, new { on = true, by = "discord" });
        await Refused("which message", $"/{id}/welcome/dance", new { on = true, by = "bot" });
        await Refused("Write the message", leave, new { on = true, by = "you", text = " " });
        await Refused("1,500", leave, new { on = true, by = "you", text = new string('a', 1501) });
        await Refused("cannot post there", leave, new { on = true, by = "bot", channel = "12" });
        Line.NoAuditLog = "The bot needs the View Audit Log permission.";
        await Refused("View Audit Log", leave, new { on = true, by = "bot" });
        Assert.False(Store.Get(id).Welcome.Of(BotWelcome.Leave).On);

        Line.NoAuditLog = null;
        await Done(leave, new { on = true, by = "you", text = " Bye, {member}. " });
        Assert.Equal("Bye, {member}.", Store.Get(id).Welcome.Of(BotWelcome.Leave).Text);
    }

    [Fact]
    public async Task Who_can_type_goes_with_the_welcome_channel()
    {
        var id = await AddBot();
        var welcome = $"/{id}/welcome";
        await TurnOn(id, Bots.WelcomeFeature);

        await Refused("who can type", welcome, new { typers = "nobody" });
        await Done(welcome, new { typers = "admins" });
        Assert.Contains("typers 10 admins", Line.Did);
        await Done(welcome, new { channel = "new" });
        Assert.Equal("13", Store.Get(id).Welcome.Channel);
        Assert.Equal(BotWelcome.Admins, Store.Get(id).Welcome.Typers);
    }

    [Fact]
    public void A_welcome_message_has_the_name_the_server_and_the_number()
    {
        var filled = WelcomeWords.Fill("Hi {member}, you are {number} in {server}.", "Riley", "Contoso", 6);
        Assert.Equal("Hi Riley, you are 6 in Contoso.", filled);
        Assert.Equal("Hi {server}", WelcomeWords.Fill("Hi {member}", "{server}", "Contoso", 6));
        Assert.All(BotWelcome.Kinds, kind =>
        {
            var first = WelcomeWords.First(kind);
            Assert.NotEqual(first, WelcomeWords.Pick(kind, first));
        });
    }

    [Theory]
    [InlineData(BotWelcome.Admins, true, false)]
    [InlineData(BotWelcome.Staff, true, true)]
    public void Only_the_right_roles_type_in_the_welcome_channel(string typers, bool admin, bool moderator)
    {
        // a role that can ban counts as admin, even without Administrator in Discord
        Assert.Equal(admin, DiscordLine.CanType(typers, new GuildPermissions(banMembers: true)));
        Assert.Equal(moderator, DiscordLine.CanType(typers, new GuildPermissions(kickMembers: true)));
        Assert.False(DiscordLine.CanType(typers, new GuildPermissions(sendMessages: true)));
    }
}
