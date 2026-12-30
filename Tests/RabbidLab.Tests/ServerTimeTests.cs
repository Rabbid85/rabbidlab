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
}
