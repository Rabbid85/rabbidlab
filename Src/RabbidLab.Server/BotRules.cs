using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>a rule, or a closing line, which has no name and no number</summary>
public sealed record BotRule(string Name, string Text);

/// <summary>a server's rules: typed as plain text with an empty line between them, posted as one numbered list</summary>
public static partial class BotRules
{
    // Discord's limit for the text of one post
    private const int Longest = 4096;

    /// <summary>typed text to rules, the first line of each is its name</summary>
    public static List<BotRule> Read(string text)
    {
        var parts = EmptyLines().Split(text.ReplaceLineEndings("\n").Trim());
        return [.. parts.Where(part => part.Length > 0).Select(ReadOne)];
    }

    private static BotRule ReadOne(string part)
    {
        if (IsClosingLine(part))
        {
            return new BotRule("", part);
        }

        var lines = part.Split('\n', 2);
        return new BotRule(BareName(lines[0].Trim()), lines.Length > 1 ? lines[1].Trim() : "");
    }

    // *a part between stars*, but not **bold** and not a list
    private static bool IsClosingLine(string part) =>
        part.Length > 2 && part[0] == '*' && part[^1] == '*' && part[1] != '*' && !char.IsWhiteSpace(part[1]);

    // the post adds its own number and bold, so what was typed for them goes
    private static string BareName(string name)
    {
        var unmarked = Marked().Replace(name, "$2");
        return TypedNumber().Replace(LineMark().Replace(unmarked, ""), "");
    }

    /// <summary>rules back to the text they were typed as</summary>
    public static string Write(IEnumerable<BotRule> rules) => Join(rules, BareName);

    /// <summary>each name with its number in front, as the post shows it</summary>
    public static IEnumerable<BotRule> Numbered(IEnumerable<BotRule> rules)
    {
        var number = 0;
        foreach (var rule in rules)
        {
            yield return rule.Name.Length > 0 ? rule with { Name = $"{++number}. {rule.Name}" } : rule;
        }
    }

    /// <summary>the text of the post, which Read takes back</summary>
    public static string Post(IEnumerable<BotRule> rules) => Join(Numbered(rules), name => $"**{name}**");

    private static string Join(IEnumerable<BotRule> rules, Func<string, string> showName) => string.Join("\n\n", rules.Select(rule =>
    {
        if (rule.Name.Length == 0)
        {
            return rule.Text;
        }
        return rule.Text.Length == 0 ? showName(rule.Name) : $"{showName(rule.Name)}\n{rule.Text}";
    }));

    /// <summary>what Discord would refuse in these rules, or null</summary>
    public static string? Problem(IReadOnlyList<BotRule> rules)
    {
        if (rules.Count == 0)
        {
            return "Write the rules first.";
        }

        var length = Post(rules).Length;
        return length <= Longest
            ? null
            : $"The rules are too long for one post. Discord allows {Longest:N0} characters, and these have {length:N0}.";
    }

    /// <summary>#name to a link to that channel, a name the server doesn't have stays as typed</summary>
    public static string LinkChannels(string text, IReadOnlyDictionary<string, string> channels) => ChannelName().Replace(
        text,
        found => channels.TryGetValue(found.Groups[1].Value, out var id) ? $"<#{id}>" : found.Value);

    /// <summary>the other way, a link to a channel as #name</summary>
    public static string NameChannels(string text, Func<string, string?> nameOf) => ChannelLink().Replace(
        text,
        found => nameOf(found.Groups[1].Value) is { } name ? $"#{name}" : found.Value);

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
