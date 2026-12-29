namespace RabbidLab.Server;

/// <summary>AD keeps a length of time as a negative count of 100 nanoseconds</summary>
internal static class AdInterval
{
    /// <summary>null for never</summary>
    public static int? ToDays(long? interval) =>
        interval is null or long.MinValue or 0 ? null : (int) (Math.Abs(interval.Value) / TimeSpan.TicksPerDay);

    /// <summary>null for until somebody unlocks it</summary>
    public static int? ToMinutes(long? interval) =>
        interval is null or long.MinValue ? null : (int) (Math.Abs(interval.Value) / TimeSpan.TicksPerMinute);

    public static long FromDays(long days) => -days * TimeSpan.TicksPerDay;

    public static long FromMinutes(long minutes) => -minutes * TimeSpan.TicksPerMinute;
}
