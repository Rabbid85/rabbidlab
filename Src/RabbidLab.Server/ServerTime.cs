using System.Globalization;

namespace RabbidLab.Server;

/// <summary>utc to this server's clock and back</summary>
public static class ServerTime
{
    public static DateTime ToLocal(this TimeZoneInfo zone, DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);

    public static DateTime ToUtc(this TimeZoneInfo zone, DateTime local)
    {
        var time = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

        // 2:30 doesn't exist the night the clocks go forward, it is counted on from the last time that does
        var real = time;
        while (zone.IsInvalidTime(real))
        {
            real = real.AddMinutes(-15);
        }

        return TimeZoneInfo.ConvertTimeToUtc(real, zone) + (time - real);
    }

    /// <summary>a time another program wrote down, utc unless it says something else</summary>
    public static DateTime? ReadUtc(string? text)
    {
        const DateTimeStyles Utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, Utc, out var time) ? time : null;
    }
}
