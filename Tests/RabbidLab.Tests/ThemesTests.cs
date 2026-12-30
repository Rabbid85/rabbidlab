using System.Globalization;
using System.Net;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>The generated themes (Themes.cs): what each does to a colour, and themes.css as pages receive it.</summary>
public sealed class ThemesTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-themes-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public ThemesTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
    }

    public void Dispose()
    {
        app.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // Still in use; the temp folder is cleaned up later.
        }
    }

    private static (int R, int G, int B) Rgb(string hex) =>
        (int.Parse(hex[1..3], NumberStyles.HexNumber), int.Parse(hex[3..5], NumberStyles.HexNumber), int.Parse(hex[5..7], NumberStyles.HexNumber));

    [Fact]
    public void Light_turns_the_dark_page_light_and_the_light_text_dark()
    {
        var page = Rgb(Themes.Turn("#0B0C14", "light"));
        var text = Rgb(Themes.Turn("#F2F3FA", "light"));

        Assert.True(page.R > 225 && page.G > 225 && page.B > 225, $"page {page}");
        Assert.True(text.R < 60 && text.G < 60 && text.B < 60, $"text {text}");
    }

    [Fact]
    public void Style_sheets_overrule_each_other_in_a_theme_as_they_do_on_the_page()
    {
        var page = File.ReadAllText(Path.Combine(ReleaseKeyTests.Root(), "Src", "RabbidLab.Server", "wwwroot", "index.html"));
        var places = Themes.Order.Select(file => page.IndexOf($"href=\"Assets/{file}\"", StringComparison.Ordinal)).Where(place => place >= 0).ToList();

        Assert.True(places.Count > 10);
        Assert.Equal(places.Order(), places);
    }

    [Theory]
    [InlineData("carbon")]
    [InlineData("mocha")]
    [InlineData("slate")]
    [InlineData("light")]
    public void A_colour_like_the_accent_keeps_its_hue(string theme) =>
        Assert.Equal("#4C00FF", Themes.Turn("#4C00FF", theme));

    [Fact]
    public void Carbon_has_no_tint_and_mocha_is_warmer_than_slate()
    {
        var carbon = Rgb(Themes.Turn("#11131D", "carbon"));
        var mocha = Rgb(Themes.Turn("#11131D", "mocha"));
        var slate = Rgb(Themes.Turn("#11131D", "slate"));

        Assert.True(carbon.R == carbon.G && carbon.G == carbon.B, $"carbon {carbon}");
        Assert.True(mocha.R > mocha.B, $"mocha {mocha}");
        Assert.True(slate.B > slate.R, $"slate {slate}");
    }

    [Fact]
    public void A_theme_rule_sits_under_its_name_and_outranks_the_original_by_one_step()
    {
        Assert.Equal(":root[data-theme=\"light\"]", Themes.Scope(":root", "light"));
        Assert.Equal("html[data-theme=\"slate\"].auth", Themes.Scope("html.auth", "slate"));
        Assert.Equal("[data-theme=\"mocha\"] .rail a:hover", Themes.Scope(".rail a:hover", "mocha"));
    }

    [Fact]
    public void Built_rules_keep_variables_media_and_white_on_the_accent_and_leave_keyframes_and_pictures_alone()
    {
        var css = Themes.Build([
            ":root { --night: #0B0C14; --gap: 12px; }\n"
            + ".a:not(.b, .c) { color: #F2F3FA; padding: 4px; }\n"
            + ".on { color: var(--accent); }\n"
            + "button.go { background: var(--ember); color: #fff; }\n"
            + ".icon { background-image: url(\"data:image/svg+xml,%3Csvg fill='%23000'%3E\"); }\n"
            + "@media (max-width: 600px) { .a { border-color: #2A2D3E; } }\n"
            + "@container (max-width: 400px) { .a { border-left: 1px solid #2A2D3E; } }\n"
            + "@keyframes spin { to { color: #fff; } }\n",
        ]);
        var light = string.Join('\n', css.Split('\n').Where(l => l.Contains("\"light\"") || l.StartsWith("@media", StringComparison.Ordinal) || l == "}"));

        Assert.Contains(":root[data-theme=\"light\"] { --night: #", light);
        Assert.Contains("--gap: 12px", light); // a variable is written again whatever it holds
        Assert.Contains("[data-theme=\"light\"] .a:not(.b, .c) { color: #", light);
        Assert.DoesNotContain("padding", light);
        Assert.Contains("[data-theme=\"light\"] .on { color: var(--accent); }", light);
        Assert.Contains("[data-theme=\"light\"] button.go { background: var(--ember); color: #fff; }", light);
        Assert.Contains("%23000", light);
        Assert.Contains("@media (max-width: 600px) {", light);
        Assert.Contains("@container (max-width: 400px) {", css);
        Assert.DoesNotContain("spin", css);
        Assert.Equal(Themes.Names.Length, css.Split(":root[data-theme=").Length - 1);
    }

    [Fact]
    public void Colours_written_with_a_slash_are_turned_too()
    {
        var panel = Themes.Turn("rgb(7 7 22 / .8)", "light");

        Assert.StartsWith("rgba(", panel);
        Assert.True(int.Parse(panel[5..].Split(',')[0], CultureInfo.InvariantCulture) > 200, panel);
    }

    [Theory]
    [InlineData("#5FD4A0")]
    [InlineData("#F2BE6B")]
    [InlineData("#FF6B7D")]
    public void Coloured_words_are_dark_enough_to_read_in_light(string colour)
    {
        static double Part(int v) => v / 255.0 <= 0.03928 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        var (r, g, b) = Rgb(Themes.Turn(colour, "light", text: true));
        var contrast = 1.05 / (0.2126 * Part(r) + 0.7152 * Part(g) + 0.0722 * Part(b) + 0.05);

        Assert.True(contrast >= 4.5, $"{contrast:0.0} to 1");
    }

    [Fact]
    public void The_red_alarm_bar_looks_the_same_in_every_theme()
    {
        var css = Themes.Build([".alarm, .stat { color: #F2F3FA; }\n"]);

        foreach (var theme in Themes.Names)
        {
            Assert.Contains($"[data-theme=\"{theme}\"] .alarm {{ color: #F2F3FA; }}", css);
        }
        Assert.DoesNotContain("[data-theme=\"light\"] .stat { color: #F2F3FA; }", css);
    }

    [Fact]
    public async Task The_pages_get_themes_css_signed_in_or_not_and_a_304_while_it_hasnt_changed()
    {
        var page = app.RawPage();

        var first = await page.GetAsync("/Assets/themes.css");
        var css = await first.Content.ReadAsStringAsync();
        var again = new HttpRequestMessage(HttpMethod.Get, "/Assets/themes.css");
        again.Headers.TryAddWithoutValidation("If-None-Match", first.Headers.ETag?.Tag);
        var second = await page.SendAsync(again);
        var squeezed = new HttpRequestMessage(HttpMethod.Get, "/Assets/themes.css");
        squeezed.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip");
        var gz = await page.SendAsync(squeezed);
        var gzBytes = await gz.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("gzip", gz.Content.Headers.ContentEncoding);
        Assert.True(gzBytes.Length < css.Length / 4, $"{gzBytes.Length} of {css.Length}");
        Assert.Equal("text/css", first.Content.Headers.ContentType?.MediaType);
        foreach (var theme in Themes.Names)
        {
            Assert.Contains($":root[data-theme=\"{theme}\"]", css);
            Assert.Contains($"[data-theme=\"{theme}\"] .signin-card", css); // the sign-in page's style sheet is in it too
        }
        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
    }
}
