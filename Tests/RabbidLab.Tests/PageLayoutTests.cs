namespace RabbidLab.Tests;

/// <summary>What every page's top and lists keep to, read from the stylesheets and the page.</summary>
public sealed class PageLayoutTests
{
    private static string Web(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { ReleaseKeyTests.Root(), "Src", "RabbidLab.Server", "wwwroot" }.Concat(parts).ToArray()));

    [Fact]
    public void The_lists_on_Links_and_Sensors_start_and_end_where_the_top_of_the_page_does()
    {
        // 1.1.433 removed Overview's News block and its styles, which these lists had borrowed their side margins from, so they ran to the edge of the sidebar until 1.1.441. They now have their own rule.
        Assert.Contains(".sn-body { padding: 16px var(--side) 26px; }", Web("Assets", "sensors.css"));
        var page = Web("index.html");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(page, "<section class=\"sn-body\">").Count);
        Assert.DoesNotContain("class=\"news ", page);
    }

    [Fact]
    public void A_reload_shows_the_icon_before_any_script_of_the_page()
    {
        var page = Web("index.html");
        var body = page[page.IndexOf("<body", StringComparison.Ordinal)..];

        var icon = body.IndexOf("id=\"boot-wait\"", StringComparison.Ordinal);
        Assert.InRange(icon, 0, body.IndexOf("<script", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_page_starts_with_its_name_and_has_no_banner()
    {
        var page = Web("index.html");
        Assert.DoesNotContain("class=\"hero", page);
        foreach (System.Text.RegularExpressions.Match top in System.Text.RegularExpressions.Regex.Matches(page, "<header class=\"ptop\"[^>]*>\\s*(<[^>]*>)"))
        {
            Assert.StartsWith("<h1", top.Groups[1].Value);
        }
        foreach (var gone in new[] { "scene.js", "sky.js", "bake.js", "overview.css" })
        {
            Assert.DoesNotContain("Assets/" + gone, page);
        }
    }

    [Fact]
    public void A_reload_gets_its_outline_before_the_pages_are_even_parsed()
    {
        var page = Web("index.html");

        var script = page.IndexOf("Assets/reload.js", StringComparison.Ordinal);

        Assert.InRange(script, page.IndexOf("class=\"rail\"", StringComparison.Ordinal), page.IndexOf("<main", StringComparison.Ordinal));
    }
}
