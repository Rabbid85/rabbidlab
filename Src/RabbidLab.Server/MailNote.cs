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

    /// <summary>the line with how it ended in it and ** around that part, for a card with no lists</summary>
    public string? Summary { get; init; }

    /// <summary>the section items Summary already says</summary>
    public IReadOnlyList<string> InSummary { get; init; } = [];

    /// <summary>where the console shows it, such as sensors or settings/updates</summary>
    public string? Page { get; init; }

    /// <summary>the line with ** around these words</summary>
    public static string Bold(string line, string words) => line.Replace(words, $"**{words}**");

    /// <summary>with the time on this server's clock</summary>
    public string LineWithTime() =>
        LineWithTime(when => TimeZoneInfo.Local.ToLocal(when).ToString("h:mm tt", CultureInfo.InvariantCulture));

    public string LineWithTime(Func<DateTime, string> timeOf) => WithTime(Line, timeOf);

    public string SummaryWithTime(Func<DateTime, string> timeOf) => WithTime(Summary ?? Line, timeOf);

    private string WithTime(string text, Func<DateTime, string> timeOf) => When is { } when
        ? text.Replace("{when}", timeOf(when))
        : text.Replace(" {when}", "").Replace("{when}", "");
}

/// <summary>NeedsHeading: the items say nothing without it, such as a list of names</summary>
public sealed record AlertSection(string Heading, IReadOnlyList<string> Items, bool NeedsHeading = false);
