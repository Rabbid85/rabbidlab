using System.Globalization;

namespace RabbidLab.Server;

/// <summary>when a job runs, all in this server's local time</summary>
public static class JobSchedule
{
    public const string Now = "now";
    public const string Manual = "hand"; // only by hand
    public const string Once = "once";
    public const string Every5 = "m5";
    public const string Every15 = "m15";
    public const string Hourly = "hour";
    public const string Daily = "day";
    public const string Weekdays = "weekdays";
    public const string Weekly = "week";
    public const string Monthly = "month";
    public static readonly IReadOnlyList<string> Whens = [Manual, Now, Once, Every5, Every15, Hourly, Daily, Weekdays, Weekly, Monthly];

    // when it stops repeating
    public const string Never = "never";
    public const string OnDate = "date";
    public const string AfterRuns = "count";

    // day of the month, or 1 to 28
    public const string LastDay = "last";
    public const string SecondTuesday = "2tue";

    /// <summary>if the server was off for longer than this, that run is gone</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(5);

    public static bool Repeats(string when) => when is not (Manual or Now or Once);

    /// <summary>true when it runs at a time of day somebody picked</summary>
    public static bool HasTime(string when) => when is Once or Daily or Weekdays or Weekly or Monthly;

    /// <summary>yyyy-MM-dd</summary>
    public static DateTime? Day(string? text)
    {
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return day;
        }
        return null;
    }

    /// <summary>HH:mm</summary>
    public static TimeSpan? Time(string? text)
    {
        if (TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return time.ToTimeSpan();
        }
        return null;
    }

    public static bool IsMonthDay(string text)
    {
        if (text is LastDay or SecondTuesday)
        {
            return true;
        }
        return !text.StartsWith('0')
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var day)
            && day is >= 1 and <= 28;
    }

    /// <summary>the next time it runs, null when it's done or only runs by hand</summary>
    public static DateTime? Next(Job job, DateTime after)
    {
        DateTime? next = job.When switch
        {
            Every5 => NextOnTheClock(after, 5),
            Every15 => NextOnTheClock(after, 15),
            Hourly => NextOnTheClock(after, 60),
            Once => OnceAt(job, after),
            Daily or Weekdays or Weekly or Monthly => NextDay(job, after),
            _ => null,
        };
        if (next is null || HasEnded(job, next.Value))
        {
            return null;
        }
        return next;
    }

    /// <summary>how far back Due looks. When the clocks go forward that's before the missing hour, so its jobs still run</summary>
    public static DateTime DueSince(TimeProvider clock)
    {
        var since = clock.LocalTimeZone.ToLocal((clock.GetUtcNow() - Late).UtcDateTime);
        var onTheClock = clock.GetLocalNow().DateTime - Late;
        return since < onTheClock ? since : onTheClock;
    }

    /// <summary>the time it should be starting now, null when it isn't time</summary>
    public static DateTime? Due(Job job, DateTime now, DateTime? since = null)
    {
        var next = Next(job, since ?? now - Late);
        if (next is { } at && at <= now)
        {
            return at;
        }
        return null;
    }

    /// <summary>next, minus the ones someone skipped</summary>
    public static DateTime? NextSlot(Job job, DateTime after)
    {
        var next = Next(job, after);
        while (next is { } at && job.Skips.Contains(Slot(at)))
        {
            next = Next(job, at);
        }
        return next;
    }

    /// <summary>next run in utc, null when it's off or done</summary>
    public static DateTime? NextUtc(Job job, TimeProvider clock)
    {
        if (!job.On || NextSlot(job, clock.GetLocalNow().DateTime) is not { } next)
        {
            return null;
        }

        return clock.LocalTimeZone.ToUtc(next);
    }

    /// <summary>a due time as text, that's how the job remembers it</summary>
    public static string Slot(DateTime at) => at.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    // 10:00, 10:05, 10:10, whenever it was made
    private static DateTime NextOnTheClock(DateTime after, int minutes)
    {
        var passed = Math.Floor(after.TimeOfDay.TotalMinutes / minutes) + 1;
        return after.Date.AddMinutes(passed * minutes);
    }

    private static DateTime? OnceAt(Job job, DateTime after)
    {
        if (job.Runs > 0 || Day(job.Date) is not { } day)
        {
            return null;
        }
        var at = day + (Time(job.At) ?? TimeSpan.Zero);
        return at > after ? at : null;
    }

    private static DateTime? NextDay(Job job, DateTime after)
    {
        var time = Time(job.At) ?? TimeSpan.Zero;
        for (var day = after.Date; day < after.Date.AddDays(400); day = day.AddDays(1))
        {
            if (Fits(job, day) && day + time > after)
            {
                return day + time;
            }
        }
        return null;
    }

    private static bool Fits(Job job, DateTime day)
    {
        switch (job.When)
        {
            case Weekdays:
                return day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
            case Weekly:
                return (int) day.DayOfWeek == job.Day;
            case Monthly when job.MonthDay == LastDay:
                return day.Day == DateTime.DaysInMonth(day.Year, day.Month);
            case Monthly when job.MonthDay == SecondTuesday:
                return day.DayOfWeek == DayOfWeek.Tuesday && day.Day is >= 8 and <= 14;
            case Monthly:
                return day.Day.ToString(CultureInfo.InvariantCulture) == job.MonthDay;
            default:
                return true;
        }
    }

    private static bool HasEnded(Job job, DateTime next)
    {
        if (job.Ends == AfterRuns)
        {
            return job.Runs >= job.Times;
        }
        if (job.Ends == OnDate && Day(job.Until) is { } lastDay)
        {
            return next.Date > lastDay;
        }
        return false;
    }
}
