using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>A rule, or a closing line without a name or number.</summary>
public sealed record BotRule(string Name, string Text);

/// <summary>A server's rules: typed as plain text with an empty line between them, posted as one numbered list.</summary>
public static partial class BotRules
{
    // Discord's limit for the text of one post.
    private const int Most = 4096;

    /// <summary>The first line of each rule is its name. A number typed in front of it is left out, as the post has its own. A part between stars is a closing line, not a rule.</summary>
    public static List<BotRule> Read(string text) => [.. EmptyLines().Split(text.ReplaceLineEndings("\n").Trim()).Where(r => r.Length > 0).Select(ReadOne)];

    private static BotRule ReadOne(string part)
    {
        if (part.Length > 2 && part[0] == '*' && part[1] != '*' && !char.IsWhiteSpace(part[1]) && part[^1] == '*')
        {
            return new BotRule("", part);
        }
        var lines = part.Split('\n', 2);
        return new BotRule(Bare(lines[0].Trim()), lines.Length > 1 ? lines[1].Trim() : "");
    }

    // The post makes a name bold and numbers it, so what was typed for either is left out, and so is the mark of a heading or a list.
    private static string Bare(string name) => TypedNumber().Replace(LineMark().Replace(Marked().Replace(name, "$2"), ""), "");

    /// <summary>The post turned back into the text it was typed as.</summary>
    public static string Write(IEnumerable<BotRule> rules) =>
        string.Join("\n\n", rules.Select(r => r.Name.Length == 0 ? r.Text : r.Text.Length == 0 ? Bare(r.Name) : $"{Bare(r.Name)}\n{r.Text}"));

    /// <summary>The name with its number, as the post shows it.</summary>
    public static IEnumerable<BotRule> Numbered(IEnumerable<BotRule> rules)
    {
        var number = 0;
        foreach (var r in rules)
        {
            yield return r.Name.Length > 0 ? r with { Name = $"{++number}. {r.Name}" } : r;
        }
    }

    /// <summary>The rules as the text of the post: each name bold with its number, and its text on the line below. Read takes it back.</summary>
    public static string Post(IEnumerable<BotRule> rules) =>
        string.Join("\n\n", Numbered(rules).Select(r => r.Name.Length == 0 ? r.Text : r.Text.Length == 0 ? $"**{r.Name}**" : $"**{r.Name}**\n{r.Text}"));

    /// <summary>What Discord would refuse in these rules, or null.</summary>
    public static string? Problem(IReadOnlyList<BotRule> rules)
    {
        if (rules.Count == 0)
        {
            return "Write the rules first.";
        }
        var length = Post(rules).Length;
        return length > Most ? $"The rules are too long for one post. Discord allows {Most:N0} characters, and these have {length:N0}." : null;
    }

    /// <summary>Turns #name into a link to that channel. A name the server doesn't have stays as it was typed.</summary>
    public static string LinkChannels(string text, IReadOnlyDictionary<string, string> channels) =>
        ChannelName().Replace(text, m => channels.TryGetValue(m.Groups[1].Value, out var id) ? $"<#{id}>" : m.Value);

    /// <summary>The other way: a link to a channel as #name.</summary>
    public static string NameChannels(string text, Func<string, string?> name) => ChannelLink().Replace(text, m => name(m.Groups[1].Value) is { } n ? $"#{n}" : m.Value);

    [GeneratedRegex(@"\n[ \t]*\n\s*")]
    private static partial Regex EmptyLines();

    [GeneratedRegex(@"(\*\*|__|~~)(.+?)\1")]
    private static partial Regex Marked();

    [GeneratedRegex(@"^(?:#{1,3}|-#|>|[-*])\s+")]
    private static partial Regex LineMark();

    [GeneratedRegex(@"^\d{1,2}[.)]\s+")]
    private static partial Regex TypedNumber();

    [GeneratedRegex(@"(?<![\w<])#([\p{L}\p{N}_-]+)")]
    private static partial Regex ChannelName();

    [GeneratedRegex(@"<#(\d+)>")]
    private static partial Regex ChannelLink();
}
