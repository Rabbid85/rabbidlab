using System.Globalization;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the server's clock in utc on the night it changes</summary>
public sealed class ServerTimeTests
{
    [Theory]
    [InlineData("01:59", "06:59")]
    [InlineData("02:00", "07:00")]
    [InlineData("02:30", "07:30")]
    [InlineData("02:59", "07:59")]
    [InlineData("03:00", "07:00")]
    [InlineData("03:30", "07:30")]
    public void A_time_the_clocks_skip_is_an_hour_later(string local, string utc)
    {
        var newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

        // 2:00 AM becomes 3:00 AM on this day
        static DateTime At(string time) => DateTime.Parse($"2027-03-14 {time}", CultureInfo.InvariantCulture);

        Assert.Equal(At(utc), newYork.ToUtc(At(local)));
    }

    [Theory]
    [InlineData(30, "02:45")]
    [InlineData(120, "04:15")]
    public void Clocks_that_jump_by_something_else_skip_that_much(int minutes, string expected)
    {
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 14);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 11, 7);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            DateTime.MinValue.Date, DateTime.MaxValue.Date, TimeSpan.FromMinutes(minutes), start, end);
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(-5), "Test", "Test", "Test", [rule]);

        var utc = zone.ToUtc(new DateTime(2027, 3, 14, 2, 15, 0));

        Assert.Equal(expected, zone.ToLocal(utc).ToString("HH:mm", CultureInfo.InvariantCulture));
    }
}
