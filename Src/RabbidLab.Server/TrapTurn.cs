using System.Globalization;
using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>who words the honeypot's message or picks its channel name, and when the bot changes it</summary>
public sealed class TrapTurn
{
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";
    private const string TimeFormat = "HH:mm";

    /// <summary>somebody chose it, so it stays until they change it</summary>
    public bool Own { get; set; }
    public string Often { get; set; } = Day;

    /// <summary>for every week</summary>
    public DayOfWeek On { get; set; } = DayOfWeek.Monday;

    /// <summary>for every month: 1 to 28</summary>
    public int Date { get; set; } = 1;

    /// <summary>the time of day on this server</summary>
    public string At { get; set; } = "03:00";

    /// <summary>the next change is the first one after this</summary>
    public DateTime Since { get; set; }

    [JsonIgnore]
    public bool Fits =>
        Often is Day or Week or Month
        && Enum.IsDefined(On)
        && Date is >= 1 and <= 28
        && TimeOnly.TryParseExact(At, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>the first change after a time, in UTC</summary>
    public DateTime Next(DateTime after, TimeZoneInfo zone)
    {
        var local = zone.ToLocal(after);
        var next = local.Date + TimeOnly.ParseExact(At, TimeFormat, CultureInfo.InvariantCulture).ToTimeSpan();
        while (next <= local || !IsRightDay(next))
        {
            next = next.AddDays(1);
        }
        return zone.ToUtc(next);
    }

    private bool IsRightDay(DateTime day) => Often switch
    {
        Week => day.DayOfWeek == On,
        Month => day.Day == Date,
        _ => true,
    };

    public bool IsDue(DateTime now, TimeZoneInfo zone) => !Own && Next(Since, zone) <= now;
}
