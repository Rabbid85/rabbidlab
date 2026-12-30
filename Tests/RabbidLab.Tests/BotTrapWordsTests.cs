using System.Globalization;
using System.Text.Json;
using Discord;
using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>the honeypot on its own: when it changes, what it says and who it catches</summary>
public sealed class BotTrapWordsTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(1, false, "day", false, false)]
    [InlineData(7, true, "week", true, false)]
    [InlineData(0, false, "day", true, true)]
    public void A_honeypot_from_before_two_schedules_keeps_its_days_and_its_own_message(
        int days, bool own, string often, bool isOwnMessage, bool isOwnName)
    {
        var since = new DateTime(2026, 12, 23, 14, 47, 0, DateTimeKind.Utc);
        var saved = JsonSerializer.Serialize(new
        {
            channel = "13",
            act = "kick",
            title = "Mine",
            text = "Words",
            own,
            days,
            changed = since,
        });
        var trap = JsonSerializer.Deserialize<BotTrap>(saved, Web)!;
        Assert.Equal(("Mine", "kick"), (trap.Title, trap.Act));
        Assert.Equal((isOwnMessage, isOwnName), (trap.Words.Own, trap.Name.Own));
        Assert.Equal((often, often), (trap.Words.Often, trap.Name.Often));

        // due when it would have been, to the half hour
        var wait = trap.Name.Next(since, TimeZoneInfo.Local) - since;
        Assert.Equal(Math.Max(days, 1), (int) Math.Round(wait.TotalDays));

        var kept = JsonSerializer.Serialize(trap, Web);
        Assert.DoesNotContain("\"days\"", kept);
        Assert.Equal(kept, JsonSerializer.Serialize(JsonSerializer.Deserialize<BotTrap>(kept, Web), Web));
    }

    [Theory]
    [InlineData("day", "2026-12-27T02:59", "2026-12-27T03:00")]
    [InlineData("day", "2026-12-27T03:00", "2026-12-28T03:00")]
    [InlineData("week", "2026-12-27T12:00", "2026-12-30T03:00")]
    [InlineData("month", "2026-12-27T12:00", "2027-01-15T03:00")]
    public void The_honeypots_next_change_is_the_first_after_now(string often, string after, string next)
    {
        var turn = new TrapTurn { Often = often, On = DayOfWeek.Wednesday, Date = 15 };
        var zone = TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(-5), "east", "east");
        Assert.Equal(UtcOf(next, zone), turn.Next(UtcOf(after, zone), zone));
    }

    [Theory]
    [InlineData(BotTrap.Ban, "ban", "kick")]
    [InlineData(BotTrap.Kick, "kick", "banned")]
    public void A_honeypot_warning_says_what_happens_and_never_repeats(string act, string says, string neverSays)
    {
        var last = "";
        for (var i = 0; i < 150; i++)
        {
            var (title, text) = TrapWords.Warning(act, last);
            Assert.NotEqual(last, title);
            Assert.Contains(says, text);
            Assert.DoesNotContain(neverSays, text);
            Assert.DoesNotContain("{", title + text);
            last = title;
        }
    }

    [Fact]
    public void The_names_of_a_honeypot_fit_Discord_and_are_not_taken()
    {
        var taken = TrapWords.Names[1..];
        Assert.All(TrapWords.Names, name => Assert.Matches("^[a-z-]{1,100}$", name));
        Assert.DoesNotContain(TrapWords.Name(taken), taken);
    }

    [Fact]
    public void The_honeypot_shows_the_bots_own_picture()
    {
        const string picture = "https://cdn.discordapp.com/avatars/1/a.png";
        var warning = DiscordLine.Warning(new BotTrap { Title = "Do not post", Text = "Banned" }, picture);
        var card = warning.Components.OfType<ContainerComponent>().Single();
        var section = card.Components.OfType<SectionComponent>().Single();
        var shown = Assert.IsType<ThumbnailComponent>(section.Accessory);
        Assert.Equal(picture, shown.Media.Url);
    }

    [Fact]
    public void The_trap_catches_only_its_own_channel_while_it_is_on()
    {
        var bot = new Bot { Trap = new BotTrap { Channel = "7" } };
        Assert.False(DiscordLine.IsTrapped(bot, 7, null));
        bot.Features.Add(Bots.TrapFeature);
        Assert.True(DiscordLine.IsTrapped(bot, 7, null));
        Assert.True(DiscordLine.IsTrapped(bot, 8, 7));
        Assert.False(DiscordLine.IsTrapped(bot, 8, null));
        bot.Trap.Channel = null;
        Assert.False(DiscordLine.IsTrapped(bot, 0, null));
    }

    private static DateTime UtcOf(string local, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.Parse(local, CultureInfo.InvariantCulture), zone);
}
