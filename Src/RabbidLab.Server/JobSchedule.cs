using System.Globalization;

namespace RabbidLab.Server;

/// <summary>When a job runs, worked out from its schedule. Every time here is this server's local time.</summary>
public static class JobSchedule
{
    public const string Now = "now";
    public const string Manual = "hand"; // only when someone selects Run now
    public const string Once = "once";
    public const string Every5 = "m5";
    public const string Every15 = "m15";
    public const string Hourly = "hour";
    public const string Daily = "day";
    public const string Weekdays = "weekdays";
    public const string Weekly = "week";
    public const string Monthly = "month";
    public static readonly IReadOnlyList<string> Whens = [Manual, Now, Once, Every5, Every15, Hourly, Daily, Weekdays, Weekly, Monthly];

    // How a repeating job ends.
    public const string Never = "never";
    public const string OnDate = "date";
    public const string AfterRuns = "count";

    // A monthly job's day: 1 to 28, or one of these.
    public const string LastDay = "last";
    public const string SecondTuesday = "2tue";

    /// <summary>A time the server slept through by more than this isn't made up for later.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(5);

    /// <summary>Whether a job runs over and over by itself, rather than once or only by hand.</summary>
    public static bool Repeats(string when) => when is not (Manual or Now or Once);

    /// <summary>Whether a job runs at a time of day it was given.</summary>
    public static bool HasTime(string when) => when is Once or Daily or Weekdays or Weekly or Monthly;

    /// <summary>A day written yyyy-MM-dd, or null.</summary>
    public static DateTime? Day(string? text)
    {
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return day;
        }
        return null;
    }

    /// <summary>A time of day written HH:mm, or null.</summary>
    public static TimeSpan? Time(string? text)
    {
        if (TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return time.ToTimeSpan();
        }
        return null;
    }

    /// <summary>Whether this is a day a monthly job can run on.</summary>
    public static bool IsMonthDay(string text)
    {
        if (text is LastDay or SecondTuesday)
        {
            return true;
        }
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day is >= 1 and <= 28;
    }

    /// <summary>The first time after this one that the job runs, or null when it runs no more. A job that runs now or only by hand has no time of its own.</summary>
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

    /// <summary>The time a job is due now: the last of its times to have come, as long as that was within the last few minutes.</summary>
    public static DateTime? Due(Job job, DateTime now)
    {
        var next = Next(job, now - Late);
        if (next is { } at && at <= now)
        {
            return at;
        }
        return null;
    }

    /// <summary>Like Next, past the due times someone chose to skip.</summary>
    public static DateTime? NextSlot(Job job, DateTime after)
    {
        var next = Next(job, after);
        while (next is { } at && job.Skips.Contains(Slot(at)))
        {
            next = Next(job, at);
        }
        return next;
    }

    /// <summary>When a turned-on job runs next, in UTC; null when it doesn't.</summary>
    public static DateTime? NextUtc(Job job, TimeProvider clock)
    {
        if (!job.On || NextSlot(job, clock.GetLocalNow().DateTime) is not { } next)
        {
            return null;
        }
        // A time the clocks skip when summer time starts happens an hour later.
        if (clock.LocalTimeZone.IsInvalidTime(next))
        {
            next = next.AddHours(1);
        }
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(next, DateTimeKind.Unspecified), clock.LocalTimeZone);
    }

    /// <summary>A due time as the job keeps it, so the same time never runs twice.</summary>
    public static string Slot(DateTime at) => at.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    // Every 5, 15 or 60 minutes, on the clock: 10:00, 10:05, 10:10 and so on.
    private static DateTime NextOnTheClock(DateTime after, int minutes)
    {
        var passed = Math.Floor(after.TimeOfDay.TotalMinutes / minutes) + 1;
        return after.Date.AddMinutes(passed * minutes);
    }

    // A job that runs once: its day and time, until it has run.
    private static DateTime? OnceAt(Job job, DateTime after)
    {
        if (job.Runs > 0 || Day(job.Date) is not { } day)
        {
            return null;
        }
        var at = day + (Time(job.At) ?? TimeSpan.Zero);
        return at > after ? at : null;
    }

    // A daily, weekday, weekly or monthly job: the first day from today that fits, at its time.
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

    // A repeating job stops after its last day, or once it has run as many times as it was told.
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
