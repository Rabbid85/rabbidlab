using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

public sealed record RiskNoticeSection(string Heading, string Text);

/// <summary>the Use at your own risk notice. No account gets a session before it's accepted, and a new text asks everybody again</summary>
public sealed partial class RiskNotice(DataFolder folder, TimeProvider clock)
{
    private const double WordsPerMinute = 200;

    private readonly JsonFile<RiskNoticeFile> file = folder.Json<RiskNoticeFile>("risk-notice.json", JsonStyle.Indented);

    static RiskNotice()
    {
        using var stream = typeof(RiskNotice).Assembly.GetManifestResourceStream("notice.txt")
            ?? throw new InvalidOperationException("notice.txt is missing from the build.");
        using var reader = new StreamReader(stream);
        (Title, Version, Sections) = Parse(reader.ReadToEnd());
        Wording = PrintOf(string.Join('\n', [Title, Version, .. Sections.Select(WordsOf)]), 16);
        Prints = Sections.Select(section => PrintOf(WordsOf(section), 12)).ToList();
    }

    public static string Title { get; }

    public static string Version { get; }

    public static IReadOnlyList<RiskNoticeSection> Sections { get; }

    /// <summary>a fingerprint of the whole text</summary>
    public static string Wording { get; }

    /// <summary>one fingerprint per section, in the same order</summary>
    public static IReadOnlyList<string> Prints { get; }

    /// <summary>title, version, then a paragraph per section with its heading on the first line</summary>
    public static (string Title, string Version, IReadOnlyList<RiskNoticeSection> Sections) Parse(string text)
    {
        var paragraphs = BlankLine().Split(text.Replace("\r\n", "\n").Trim());
        var blocks = paragraphs.Select(paragraph => paragraph.Split('\n', StringSplitOptions.TrimEntries)).ToList();
        var sections = blocks.Skip(1)
            .Where(lines => lines.Length > 1)
            .Select(lines => new RiskNoticeSection(lines[0], string.Join(' ', lines.Skip(1))))
            .ToList();
        return (blocks[0][0], blocks[0].ElementAtOrDefault(1) ?? "", sections);
    }

    /// <summary>as the page shows it. before: they accepted an older text, changed: the sections that are new to them</summary>
    public static object Shape(bool before = false, IReadOnlyList<int>? changed = null)
    {
        var words = Sections.Sum(section => section.Text.Split(' ').Length);
        return new
        {
            title = Title,
            version = Version,
            wording = Wording,
            minutes = Math.Max(1, (int) Math.Round(words / WordsPerMinute)),
            sections = Sections.Select((section, i) => new
            {
                heading = section.Heading,
                text = section.Text,
                print = Prints[i],
            }),
            before,
            changed = changed ?? [],
        };
    }

    /// <summary>the same with what's different from the text they accepted before</summary>
    public object ShapeFor(Who who)
    {
        lock (file.Gate)
        {
            var before = file.Read().People.FirstOrDefault(entry => entry.Is(who));
            return Shape(before is not null, before is null ? [] : ChangedSince(before));
        }
    }

    public bool HasAccepted(Who who)
    {
        lock (file.Gate)
        {
            return file.Read().People.Any(entry => entry.Is(who) && entry.Wording == Wording);
        }
    }

    public void Accept(Who who)
    {
        lock (file.Gate)
        {
            var all = file.Read();
            all.People.RemoveAll(entry => entry.Is(who));
            all.People.Add(new RiskNoticeEntry
            {
                Source = who.Source,
                Username = who.Username,
                Wording = Wording,
                Version = Version,
                At = clock.GetUtcNow().UtcDateTime,
                Sections = [.. Prints],
            });
            file.Save(all);
        }
    }

    // nothing to compare with in an old file
    private static List<int> ChangedSince(RiskNoticeEntry before) =>
        before.Sections.Count == 0
            ? []
            : Enumerable.Range(0, Prints.Count).Where(i => !before.Sections.Contains(Prints[i])).ToList();

    private static string WordsOf(RiskNoticeSection section) => $"{section.Heading}\n{section.Text}";

    private static string PrintOf(string words, int length) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(words)))[..length];

    [GeneratedRegex(@"\n[ \t]*\n")]
    private static partial Regex BlankLine();
}
