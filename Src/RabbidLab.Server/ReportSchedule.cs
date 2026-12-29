using System.Globalization;

namespace RabbidLab.Server;

/// <summary>when a report goes out and which days are in it. Everything here is on this server's clock</summary>
public static class ReportSchedule
{
    public static readonly string[] Everys = ["daily", "weekly", "monthly"];
    public static readonly int[] Spans = [1, 7, 30];

    /// <summary>the latest run up to now</summary>
    public static DateTime Last(ReportSettings settings, DateTime now)
    {
        var run = ThisPeriod(settings, now);
        return run <= now ? run : Move(settings.Every, run, -1);
    }

    public static DateTime Next(ReportSettings settings, DateTime now) => Move(settings.Every, Last(settings, now), 1);

    /// <summary>only the latest one, however many were missed while the server was off</summary>
    public static DateTime? Due(ReportSettings settings, DateTime now, DateTime? ran)
    {
        if (!settings.On || settings.To.Count == 0)
        {
            return null;
        }

        var last = Last(settings, now);
        return ran is null || last > ran ? last : null;
    }

    /// <summary>up to midnight before it goes out</summary>
    public static (DateTime From, DateTime Until) Period(ReportSettings settings, DateTime run) =>
        (run.Date.AddDays(-settings.Covers), run.Date);

    private static DateTime ThisPeriod(ReportSettings settings, DateTime now)
    {
        var day = settings.Every switch
        {
            "daily" => now.Date,
            "monthly" => new DateTime(now.Year, now.Month, settings.Day),
            _ => now.Date.AddDays(-((WeekDay(now) - settings.Day + 7) % 7)),
        };
        return day.AddHours(settings.Hour);
    }

    private static DateTime Move(string every, DateTime run, int count) => every switch
    {
        "daily" => run.AddDays(count),
        "monthly" => run.AddMonths(count),
        _ => run.AddDays(7 * count),
    };

    // .NET starts the week on Sunday with a 0
    private static int WeekDay(DateTime date) => date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int) date.DayOfWeek;

    /// <summary>Weekly on Monday at 8:00 AM</summary>
    public static string Words(ReportSettings settings) => settings.Every switch
    {
        "daily" => $"Daily at {Hour(settings.Hour)}",
        "monthly" => $"Monthly on the {Ordinal(settings.Day)} at {Hour(settings.Hour)}",
        _ => $"Weekly on {(DayOfWeek) (settings.Day % 7)} at {Hour(settings.Hour)}",
    };

    public static string Covers(int days) => days == 1 ? "the previous day" : $"the previous {days} days";

    public static string Hour(int hour) => DateTime.MinValue.AddHours(hour).ToString("h:mm tt", CultureInfo.InvariantCulture);

    private static string Ordinal(int day)
    {
        var ending = day is >= 11 and <= 13 ? 0 : day % 10;
        return day + ending switch
        {
            1 => "st",
            2 => "nd",
            3 => "rd",
            _ => "th",
        };
    }

    /// <summary>Nov 15 to Nov 21, 2026</summary>
    public static string PeriodWords(DateTime from, DateTime until)
    {
        var last = until > from ? until.AddTicks(-1) : from;
        var end = last.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
        if (from.Date == last.Date)
        {
            return end;
        }

        var start = from.ToString(from.Year == last.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.InvariantCulture);
        return $"{start} to {end}";
    }
}
