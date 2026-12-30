namespace RabbidLab.Server;

/// <summary>one check, -1 ms when nothing answered</summary>
public sealed record Sample(DateTime At, int Ms);

/// <summary>a number from one of its parts, such as 41 for the temperature</summary>
public sealed record Reading(DateTime At, double Value);

public sealed class HourCount
{
    public DateTime At { get; set; }
    public int Ok { get; set; }
    public int Failed { get; set; }
}

/// <summary>down, up, warn, pause, resume, email or problem (an alert that didn't go)</summary>
public sealed record SensorEvent(DateTime At, string What, string Text);

/// <summary>how a sensor is doing, saved so a restart doesn't alert twice</summary>
public sealed class SensorState
{
    private const int MostSamples = 120;
    private const int MostEvents = 100;
    private const int WeekHours = 168;

    /// <summary>new, up, down or warn</summary>
    public string Status { get; set; } = "new";
    public DateTime? Since { get; set; }
    public int Fails { get; set; }

    /// <summary>first miss in a row, so down counts from there</summary>
    public DateTime? FailedAt { get; set; }
    public DateTime? Checked { get; set; }
    public int? Ms { get; set; }
    public string? Note { get; set; }
    public List<ProbePart>? Parts { get; set; }

    /// <summary>everything the last answer said, also while it is down</summary>
    public DeviceReading? Reading { get; set; }
    public DateTime? ReadAt { get; set; }

    /// <summary>last down alert</summary>
    public DateTime? Alerted { get; set; }

    /// <summary>last alert about a warning</summary>
    public DateTime? Warned { get; set; }

    /// <summary>when it last came back, what depends on it gets one more check first</summary>
    public DateTime? Back { get; set; }
    public List<Sample> Recent { get; set; } = [];
    public Dictionary<string, List<Reading>> Series { get; set; } = [];
    public List<HourCount> Hours { get; set; } = [];
    public List<SensorEvent> Events { get; set; } = [];

    public void Log(DateTime at, string what, string text)
    {
        Events.Add(new SensorEvent(at, what, text));
        KeepLast(Events, MostEvents);
    }

    /// <summary>percent of checks that got an answer, null when there were none</summary>
    public double? Uptime(int hours)
    {
        if (Hours.Count == 0)
        {
            return null;
        }

        var from = Hours[^1].At.AddHours(1 - hours);
        var counted = Hours.Where(hour => hour.At >= from).ToList();
        var ok = counted.Sum(hour => hour.Ok);
        var total = ok + counted.Sum(hour => hour.Failed);
        return total == 0 ? null : Math.Round(100.0 * ok / total, 2);
    }

    public void AddSample(DateTime now, Probe result)
    {
        Recent.Add(new Sample(now, result.Ok ? result.Ms ?? 0 : -1));
        Recent.RemoveAll(sample => IsOverAnHour(sample.At, now));
        KeepLast(Recent, MostSamples);

        var hour = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
        if (Hours.Count == 0 || Hours[^1].At != hour)
        {
            Hours.Add(new HourCount { At = hour });
            Hours.RemoveAll(count => (hour - count.At).TotalHours >= WeekHours);
        }

        if (result.Ok)
        {
            Hours[^1].Ok++;
        }
        else
        {
            Hours[^1].Failed++;
        }
    }

    public void AddReading(DateTime now, string part, double value)
    {
        if (!Series.TryGetValue(part, out var readings))
        {
            Series[part] = readings = [];
        }
        readings.Add(new Reading(now, value));
    }

    public void DropOldReadings(DateTime now)
    {
        foreach (var (part, readings) in Series.ToList())
        {
            readings.RemoveAll(reading => IsOverAnHour(reading.At, now));
            KeepLast(readings, MostSamples);
            if (readings.Count == 0)
            {
                Series.Remove(part);
            }
        }
    }

    private static bool IsOverAnHour(DateTime at, DateTime now) => (now - at).TotalMinutes > 60;

    private static void KeepLast<T>(List<T> items, int most)
    {
        if (items.Count > most)
        {
            items.RemoveRange(0, items.Count - most);
        }
    }
}

public sealed class SensorStatesFile
{
    public Dictionary<string, SensorState> States { get; set; } = [];
}
