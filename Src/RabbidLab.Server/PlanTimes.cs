using System.Globalization;

namespace RabbidLab.Server;

/// <summary>times of the jobs for people, on this server's clock</summary>
public sealed class PlanTimes(TimeProvider clock)
{
    // what the date and time box on the page wants
    private const string Box = "yyyy-MM-dd'T'HH:mm";

    private TimeZoneInfo Zone => clock.LocalTimeZone;

    public DateTime Now => clock.GetUtcNow().UtcDateTime;

    public string ZoneName => Zone.IsDaylightSavingTime(Now) ? Zone.DaylightName : Zone.StandardName;

    public string ForBox(DateTime utc) => Text(utc, Box);

    /// <summary>Friday, November 27 at 5:00 PM</summary>
    public string Long(DateTime utc) => Text(utc, "dddd, MMMM d 'at' h:mm tt");

    /// <summary>Nov 27</summary>
    public string Day(DateTime utc) => Text(utc, "MMM d");

    /// <summary>November 27, 2026</summary>
    public string DayAndYear(DateTime utc) => Text(utc, "MMMM d, yyyy");

    public static bool IsNow(string? typed) => string.IsNullOrWhiteSpace(typed) || typed.Trim() == "now";

    /// <summary>null when it's not a time, or already over</summary>
    public DateTime? Read(string? typed)
    {
        if (IsNow(typed))
        {
            return Now;
        }

        if (!DateTime.TryParseExact(typed!.Trim(), Box, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return null;
        }

        var utc = Zone.ToUtc(local);
        return utc > Now.AddMinutes(-1) ? utc : null;
    }

    /// <summary>same time of day, 5 PM stays 5 PM when the clocks change in between</summary>
    public DateTime DaysAfter(DateTime utc, int days) => days == 0 ? utc : Zone.ToUtc(Zone.ToLocal(utc).AddDays(days));

    private string Text(DateTime utc, string format) => Zone.ToLocal(utc).ToString(format, CultureInfo.InvariantCulture);
}
