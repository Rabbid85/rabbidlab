using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>A rule, or a closing line without a name or number.</summary>
public sealed record BotRule(string Name, string Text);

/// <summary>A server's rules: typed as plain text with an empty line between them, posted as one numbered list.</summary>
public static partial class BotRules
{
    // Discord's limits for one post.
    private const int MostRules = 25;
    private const int MostName = 256;
    private const int MostText = 1024;
    private const int MostInAll = 5500;

    /// <summary>The first line of each rule is its name. A number typed in front of it is left out, as the post has its own. A part between stars is a closing line, not a rule.</summary>
    public static List<BotRule> Read(string text) => [.. EmptyLines().Split(text.ReplaceLineEndings("\n").Trim()).Where(r => r.Length > 0).Select(ReadOne)];

    private static BotRule ReadOne(string part)
    {
        if (part.Length > 2 && part[0] == '*' && part[1] != '*' && part[^1] == '*')
        {
            return new BotRule("", part);
        }
        var lines = part.Split('\n', 2);
        return new BotRule(Bare(lines[0].Trim()), lines.Length > 1 ? lines[1].Trim() : "");
    }

    private static string Bare(string name) => TypedNumber().Replace(name, "");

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

    /// <summary>What Discord would refuse in these rules, or null.</summary>
    public static string? Problem(IReadOnlyList<BotRule> rules)
    {
        if (rules.Count == 0)
        {
            return "Write the rules first.";
        }
        if (rules.Count > MostRules)
        {
            return $"Discord allows {MostRules} rules in one post, and there are {rules.Count}.";
        }
        var numbered = Numbered(rules).ToList();
        for (var i = 0; i < numbered.Count; i++)
        {
            if (numbered[i].Name.Length > MostName)
            {
                return $"The first line of rule {i + 1} is too long. Put the details on the line below it.";
            }
            if (numbered[i].Text.Length > MostText)
            {
                return $"Rule {i + 1} is too long. Discord allows {MostText:N0} characters for each.";
            }
        }
        return numbered.Sum(r => r.Name.Length + r.Text.Length) > MostInAll ? $"The rules are too long for one post. Discord allows about {MostInAll:N0} characters." : null;
    }

    /// <summary>Turns #name into a link to that channel. A name the server doesn't have stays as it was typed.</summary>
    public static string LinkChannels(string text, IReadOnlyDictionary<string, string> channels) =>
        ChannelName().Replace(text, m => channels.TryGetValue(m.Groups[1].Value, out var id) ? $"<#{id}>" : m.Value);

    /// <summary>The other way: a link to a channel as #name.</summary>
    public static string NameChannels(string text, Func<string, string?> name) => ChannelLink().Replace(text, m => name(m.Groups[1].Value) is { } n ? $"#{n}" : m.Value);

    [GeneratedRegex(@"\n[ \t]*\n\s*")]
    private static partial Regex EmptyLines();

    [GeneratedRegex(@"^\d{1,2}[.)]\s+")]
    private static partial Regex TypedNumber();

    [GeneratedRegex(@"(?<![\w<])#([\p{L}\p{N}_-]+)")]
    private static partial Regex ChannelName();

    [GeneratedRegex(@"<#(\d+)>")]
    private static partial Regex ChannelLink();
}
