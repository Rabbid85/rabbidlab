using System.Globalization;
using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>Who words the honeypot's message or picks its channel name, and when the bot changes it.</summary>
public sealed class TrapTurn
{
    public const string Day = "day";
    public const string Week = "week";
    public const string Month = "month";

    /// <summary>Someone chose it, so it stays until they change it.</summary>
    public bool Own { get; set; }
    public string Often { get; set; } = Day;

    /// <summary>For every week: 0 is Sunday.</summary>
    public DayOfWeek On { get; set; } = DayOfWeek.Monday;

    /// <summary>For every month: 1 to 28.</summary>
    public int Date { get; set; } = 1;

    /// <summary>The time of day on this server.</summary>
    public string At { get; set; } = "03:00";

    /// <summary>The next change is the first one after this.</summary>
    public DateTime Since { get; set; }

    [JsonIgnore]
    public bool Fits => Often is Day or Week or Month && Enum.IsDefined(On) && Date is >= 1 and <= 28 && TimeOnly.TryParseExact(At, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>The first change after a time, in UTC.</summary>
    public DateTime Next(DateTime after, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(after, DateTimeKind.Utc), zone);
        var at = local.Date + TimeOnly.ParseExact(At, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan();
        while (at <= local || (Often == Week && at.DayOfWeek != On) || (Often == Month && at.Day != Date))
        {
            at = at.AddDays(1);
        }
        // A time the clocks skip when summer time starts happens an hour later.
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(zone.IsInvalidTime(at) ? at.AddHours(1) : at, DateTimeKind.Unspecified), zone);
    }

    public bool IsDue(DateTime now, TimeZoneInfo zone) => !Own && Next(Since, zone) <= now;
}
