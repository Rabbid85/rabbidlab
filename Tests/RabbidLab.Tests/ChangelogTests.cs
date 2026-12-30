using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RabbidLab.Tests;

/// <summary>the changelog and What's new say the same, newest first, starting with this version</summary>
public sealed partial class ChangelogTests
{
    private const string Quoted = "'([^']+)'";
    private const string Version = @"\d+\.\d+\.\d+";
    private const string Date = @"\d{4}-\d{2}-\d{2}";

    private static List<Notes> Changelog()
    {
        var versions = new List<Notes>();
        foreach (var line in File.ReadAllLines(Path.Combine(Repo.Root, "CHANGELOG.md")))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                versions.Add(new Notes(line[3..].Split(' ')[0], []));
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) && versions.Count > 0)
            {
                versions[^1].Lines.Add(line[2..]);
            }
        }

        return versions;
    }

    // a script writes a backslash twice
    private static List<Notes> WhatsNew() => Entry().Matches(Repo.ReadAsset("release-notes.js"))
        .Select(entry => new Notes(
            entry.Groups[1].Value,
            [.. Note().Matches(entry.Groups[2].Value).Select(note => note.Groups[1].Value.Replace(@"\\", @"\"))]))
        .ToList();

    [GeneratedRegex(@"\['(\d+\.\d+\.\d+)', \[(.*?)\]\]", RegexOptions.Singleline)]
    private static partial Regex Entry();

    [GeneratedRegex("'([^']*)'")]
    private static partial Regex Note();

    [Fact]
    public void The_changelog_says_what_whats_new_says()
    {
        var changelog = Changelog();
        var news = WhatsNew();

        Assert.NotEmpty(changelog);
        Assert.Equal(news.Select(version => version.Version), changelog.Select(version => version.Version));
        Assert.All(news.Zip(changelog), pair => Assert.Equal(pair.First.Lines, pair.Second.Lines));
    }

    [GeneratedRegex("^## (" + Version + @") \((" + Date + @")\)\s*$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(
        @"^\s*'(" + Version + @")': \['(" + Date + ")'"
            + "(?:, '(feature|fix|update)', " + Quoted + @"(?:, '([\w.-]+\.(?:jpg|png|webp))')?)?"
            + @"\],\s*$",
        RegexOptions.Multiline)]
    private static partial Regex Info();

    [Fact]
    public void Every_version_has_its_date_and_the_newest_a_kind_and_title()
    {
        var dates = Heading().Matches(Repo.Read("CHANGELOG.md"))
            .ToDictionary(heading => heading.Groups[1].Value, heading => heading.Groups[2].Value);
        var info = Info().Matches(Repo.ReadAsset("release-notes.js")).ToDictionary(line => line.Groups[1].Value);

        Assert.Equal(Changelog().Count, dates.Count);
        foreach (var (version, date) in dates)
        {
            Assert.True(info.ContainsKey(version), $"{version} has no line in RELEASE_INFO");
            Assert.Equal(date, info[version].Groups[2].Value);
        }
        var newest = info[Changelog()[0].Version];
        Assert.True(newest.Groups[3].Success && newest.Groups[4].Success, "The newest version needs a kind and a title in RELEASE_INFO");
    }

    [Fact]
    public void Setup_reads_the_notes_from_the_same_file()
    {
        var setup = Repo.Read("Installer", "Setup", "WhatsNew.cs");
        Assert.Contains("wwwroot/Assets/release-notes.js", setup);
    }

    [Fact]
    public void The_newest_notes_are_for_this_version()
    {
        var project = XDocument.Load(Path.Combine(Repo.Server, "RabbidLab.Server.csproj"));
        Assert.Equal(project.Descendants("Version").First().Value, Changelog()[0].Version);
    }

    private sealed record Notes(string Version, List<string> Lines);
}
