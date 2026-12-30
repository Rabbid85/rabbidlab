using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

// goes over the rules of the style sheets, each one that sets a color is written again under every theme
public static partial class Themes
{
    private const string Header =
        "/* Made by Themes.cs from the style sheets in Assets; theme.js picks one with data-theme on <html>. */\n";

    private static readonly string[] Conditions = ["@media", "@supports", "@container"];

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    // even with no color in it, var(--title) has to beat another rule's themed color too
    [GeneratedRegex("""
        ^(--
        |color$
        |background(-color|-image)?$
        |border(-(top|right|bottom|left|block|inline)(-(start|end))?)?(-color)?$
        |outline(-color)?$
        |(box|text)-shadow$
        |fill$
        |stroke$
        |(caret|accent)-color$
        |text-decoration(-color)?$
        |column-rule(-color)?$)
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex SetsColor();

    // the red alarm bar
    [GeneratedRegex(@"\.alarm\b")]
    private static partial Regex LooksTheSame();

    [GeneratedRegex(@"background(-color)?\s*:[^;]*var\(--(accent|ember)[^;]*")]
    private static partial Regex AccentBackground();

    [GeneratedRegex(@"^html(?=$|[ .\[])")]
    private static partial Regex StartsAtHtml();

    /// <summary>every theme's rules for these style sheets</summary>
    public static string Build(IReadOnlyList<string> sheets)
    {
        var withoutComments = sheets.Select(sheet => Comment().Replace(sheet, "")).ToList();
        var css = new StringBuilder(Header);
        foreach (var theme in Names)
        {
            foreach (var sheet in withoutComments)
            {
                AddRules(css, theme, sheet);
            }
        }

        return css.ToString();
    }

    private static void AddRules(StringBuilder css, string theme, string sheet)
    {
        var at = 0;
        var open = sheet.IndexOf('{');
        while (open >= 0)
        {
            var close = ClosingBrace(sheet, open);
            var head = sheet[at..open].Trim();
            var body = sheet[(open + 1)..close];
            if (Conditions.Any(condition => head.StartsWith(condition, StringComparison.Ordinal)))
            {
                AddCondition(css, theme, head, body);
            }
            else if (head.Length > 0 && !head.StartsWith('@'))
            {
                AddRule(css, theme, head, body);
            }

            at = Math.Min(close + 1, sheet.Length);
            open = sheet.IndexOf('{', at);
        }
    }

    private static int ClosingBrace(string sheet, int open)
    {
        var depth = 0;
        for (var i = open; i < sheet.Length; i++)
        {
            if (sheet[i] == '{')
            {
                depth++;
            }
            else if (sheet[i] == '}' && --depth == 0)
            {
                return i;
            }
        }

        return sheet.Length;
    }

    private static void AddCondition(StringBuilder css, string theme, string head, string body)
    {
        var rules = new StringBuilder();
        AddRules(rules, theme, body);
        if (rules.Length > 0)
        {
            css.Append(head).Append(" {\n").Append(rules).Append("}\n");
        }
    }

    private static void AddRule(StringBuilder css, string theme, string selectors, string body)
    {
        // what stays the same is written again too, or a theme's rule for every button would beat it
        foreach (var group in SplitSelectors(selectors).GroupBy(selector => LooksTheSame().IsMatch(selector)))
        {
            var declarations = Declarations(theme, body, isTurned: !group.Key);
            if (declarations.Count == 0)
            {
                continue;
            }

            var scoped = string.Join(", ", group.Select(selector => Scope(selector, theme)));
            css.Append(scoped).Append(" { ").Append(string.Join("; ", declarations)).Append("; }\n");
        }
    }

    private static List<string> Declarations(string theme, string body, bool isTurned)
    {
        var onAccent = IsOnAccent(body);
        var kept = new List<string>();
        foreach (var declaration in body.Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            var name = declaration[..colon].Trim();
            var value = declaration[(colon + 1)..].Trim();
            if (name == "color-scheme")
            {
                if (theme == "light")
                {
                    kept.Add($"{name}: {value.Replace("dark", "light")}");
                }
            }
            else if (SetsColor().IsMatch(name))
            {
                kept.Add($"{name}: {(isTurned ? Turn(value, theme, onAccent, IsText(name)) : value)}");
            }
        }

        return kept;
    }

    // white on a solid accent stays white, a faint wash of it doesn't count
    private static bool IsOnAccent(string body) =>
        AccentBackground().Match(body) is { Success: true } background && !background.Value.Contains("transparent");

    private static bool IsText(string property) => property is "color" or "--ok" or "--red" or "--amber";

    // not at the commas inside :is(), :not() and :has()
    private static List<string> SplitSelectors(string selectors)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < selectors.Length; i++)
        {
            switch (selectors[i])
            {
                case '(':
                    depth++;
                    break;
                case ')':
                    depth--;
                    break;
                case ',' when depth == 0:
                    parts.Add(selectors[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }

        parts.Add(selectors[start..].Trim());
        return parts;
    }

    /// <summary>a selector under html[data-theme], always one step stronger than the original</summary>
    public static string Scope(string selector, string theme)
    {
        var tag = $"[data-theme=\"{theme}\"]";
        if (selector.StartsWith(":root", StringComparison.Ordinal))
        {
            return selector.Insert(":root".Length, tag);
        }

        return StartsAtHtml().IsMatch(selector) ? selector.Insert("html".Length, tag) : $"{tag} {selector}";
    }
}
