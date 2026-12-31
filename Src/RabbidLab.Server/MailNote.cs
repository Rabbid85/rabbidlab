using System.Globalization;

namespace RabbidLab.Server;

/// <summary>an alert or an email. Tone is down, up, warn, note or test. Card is the same thing laid out for the chat apps</summary>
public sealed record MailNote(
    string Subject,
    string Tone,
    IReadOnlyList<(string Label, string Value)> Facts,
    AlertCard? Card = null,
    string? Html = null,
    IReadOnlyList<MailFile>? Files = null,
    string? Sighting = null);

public sealed record MailFile(string Name, string Type, byte[] Bytes);

/// <summary>Banner is down, up, warn, note, test or many. Picture replaces it on top of an alert that is not about a sensor</summary>
public sealed record AlertCard(
    string Banner,
    string Title,
    string Line,
    IReadOnlyList<AlertSection> Sections,
    string Footer,
    DateTime? When = null,
    string? Picture = null)
{
    public string PictureName => Picture ?? Banner;

    /// <summary>with the time on this server's clock</summary>
    public string LineWithTime() =>
        LineWithTime(when => TimeZoneInfo.Local.ToLocal(when).ToString("h:mm tt", CultureInfo.InvariantCulture));

    public string LineWithTime(Func<DateTime, string> timeOf) => When is { } when
        ? Line.Replace("{when}", timeOf(when))
        : Line.Replace(" {when}", "").Replace("{when}", "");
}

public sealed record AlertSection(string Heading, IReadOnlyList<string> Items);
