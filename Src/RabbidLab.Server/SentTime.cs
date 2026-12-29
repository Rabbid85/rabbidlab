using System.Globalization;

namespace RabbidLab.Server;

/// <summary>times that clients and pages send as text</summary>
public static class SentTime
{
    private static readonly TimeSpan Oldest = TimeSpan.FromDays(7);

    /// <summary>null when it isn't one</summary>
    public static DateTime? Read(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time) ? time.ToUniversalTime() : null;

    /// <summary>when a client saw something. Now if its clock is ahead or it's telling us way too late</summary>
    public static DateTime Recent(string? text, DateTime now) =>
        Read(text) is { } time && time <= now && now - time < Oldest ? time : now;
}
