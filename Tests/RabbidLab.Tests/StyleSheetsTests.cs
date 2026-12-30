using System.Text.RegularExpressions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the order of the style sheets, and rules that make a browser work more than it has to</summary>
public sealed partial class StyleSheetsTests
{
    [GeneratedRegex(@"<link rel=""stylesheet"" href=""Assets/([\w-]+\.css)"">")]
    private static partial Regex Link();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();

    [GeneratedRegex(@"([^{};]+)\{")]
    private static partial Regex Head();

    private static List<string> SheetsOf(string page)
    {
        var text = File.ReadAllText(Path.Combine(Repo.Web, page));
        return Link().Matches(text).Select(link => link.Groups[1].Value).ToList();
    }

    [Theory]
    [InlineData("index.html")]
    [InlineData("signin.html")]
    public void Every_sheet_a_page_loads_is_there(string page)
    {
        var sheets = SheetsOf(page);

        Assert.NotEmpty(sheets);
        Assert.Equal(sheets.Distinct(), sheets);
        // themes.css is made by Themes.cs
        Assert.DoesNotContain(sheets, sheet => sheet != "themes.css" && !File.Exists(Path.Combine(Repo.Assets, sheet)));
    }

    [Fact]
    public void The_themes_go_through_the_sheets_in_the_order_of_the_page()
    {
        var page = SheetsOf("index.html");

        Assert.Equal(page.Where(Themes.Order.Contains), Themes.Order.Where(page.Contains));
    }

    [Fact]
    public void Nothing_after_a_has_can_be_any_element()
    {
        // the browser looks at the whole page again at every change
        foreach (var file in Directory.GetFiles(Repo.Assets, "*.css"))
        {
            var css = Comment().Replace(File.ReadAllText(file), "");
            var slow = Head().Matches(css).Select(head => head.Groups[1].Value).SelectMany(Selectors).Where(EndsInAnything);
            Assert.True(!slow.Any(), $"{Path.GetFileName(file)}: {string.Join(" and ", slow)}");
        }
    }

    // only at commas that are not in brackets
    private static List<string> Selectors(string head) => Split(head, ",");

    private static bool EndsInAnything(string selector)
    {
        var steps = Split(selector, " \r\n>+~");
        var has = steps.FindIndex(step => step.Contains(":has(", StringComparison.Ordinal));
        return has >= 0 && steps.Skip(has + 1).Any(IsAnything);
    }

    private static bool IsAnything(string step) =>
        step[0] == '*' || (step[0] == ':' && !step.StartsWith(":is(", StringComparison.Ordinal));

    private static List<string> Split(string text, string at)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is '(' or '[')
            {
                depth++;
            }
            else if (i < text.Length && text[i] is ')' or ']')
            {
                depth--;
            }
            else if (i == text.Length || (depth == 0 && at.Contains(text[i])))
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }
        return parts.Where(part => part.Length > 0).ToList();
    }
}
