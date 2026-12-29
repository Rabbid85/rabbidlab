namespace RabbidLab.Tests;

/// <summary>Shared page parts are defined once (parts.js, console.js, grid.js) and never redefined in a page's own script.</summary>
public sealed class SharedPartsTests
{
    private static readonly string Web = Path.Combine(ReleaseKeyTests.Root(), "Src", "RabbidLab.Server", "wwwroot");

    [Fact]
    public void No_page_script_has_its_own_copy_of_a_shared_part()
    {
        string[] once =
        [
            "const none = (text) => `<p class=\"muted dw-empty\">", "const oops = (e) =>", "class=\"icon dw-close\" data-dw-close",
            "const strip = (pairs) => `<div class=\"dw-strip\">${pairs.map(([l, v]) => `<div><span class=\"l\">${esc(l)}", "const badge = (text, tone) => `<span class=\"ubadge",
            "const qa = (attr, icon, label) =>", "const muted = (", "const chip = (text, cls",
            "const section = (title, body, right = '') => `<section class=\"dw-sec\"><div class=\"dw-sec-head\"><h3>${title}</h3>${right}</div>${body}</section>`;",
            "(title, body) => `<section class=\"dw-sec\"><div class=\"dw-sec-head\"><h3>${title}</h3></div>${body}</section>`;",
            "boxes.indexOf(box)", // a list's ticks: grid.js tick and ticks
            "=> `<section class=\"jb-part\"", "<div class=\"ds-r\">${right}</div>",
            "<div class=\"who\"><span class=\"pic\">${svg(", "(iso ? new Date(iso).getTime() : 0);",
        ];
        string[] owners = ["parts.js", "console.js", "grid.js"];
        foreach (var file in Directory.GetFiles(Path.Combine(Web, "Assets"), "*.js").Where(f => !owners.Contains(Path.GetFileName(f))))
        {
            var text = File.ReadAllText(file);
            foreach (var part in once)
            {
                Assert.False(text.Contains(part, StringComparison.Ordinal), $"{Path.GetFileName(file)} has its own copy of: {part}");
            }
        }
    }

    [Fact]
    public void The_page_loads_the_shared_parts_right_after_the_console_script()
    {
        var page = File.ReadAllText(Path.Combine(Web, "index.html")).ReplaceLineEndings("\n");
        Assert.Contains("<script src=\"Assets/console.js\" defer></script>\n<script src=\"Assets/parts.js\" defer></script>\n", page);
        // Each name is on RabbidLab once: parts.js adds to what console.js made, and never replaces one of its own.
        var parts = File.ReadAllText(Path.Combine(Web, "Assets", "parts.js"));
        var added = System.Text.RegularExpressions.Regex.Match(parts, @"Object\.assign\(R, \{([^}]*)\}\)").Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var console = File.ReadAllText(Path.Combine(Web, "Assets", "console.js"));
        var given = System.Text.RegularExpressions.Regex.Match(console, @"window\.RabbidLab = \{([^\n]*)").Groups[1].Value;
        Assert.NotEmpty(added);
        Assert.All(added, name => Assert.DoesNotMatch($@"(?<![\w$]){System.Text.RegularExpressions.Regex.Escape(name)}(?![\w$:(])\s*,", given));
    }

    [Fact]
    public void An_id_is_used_in_one_place_only()
    {
        // A button with an id that another window also has gets no clicks: the page gives them to the first one.
        var page = new System.Text.RegularExpressions.Regex(@"(?<![\w-])id=""([a-z][\w-]*)""|\.id = '([\w-]+)'");
        string Id(System.Text.RegularExpressions.Match m) => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        var index = page.Matches(File.ReadAllText(Path.Combine(Web, "index.html"))).Select(Id).ToList();
        Assert.True(index.Count > 1000);
        Assert.Empty(index.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key));
        // The sign-in page is a page of its own, and dw-title is the title of whatever the side panel shows.
        var scripts = Directory.GetFiles(Path.Combine(Web, "Assets"), "*.js").Where(f => Path.GetFileName(f) != "signin.js")
            .SelectMany(f => page.Matches(File.ReadAllText(f)).Select(Id).Distinct().Select(id => (Id: id, File: Path.GetFileName(f))));
        var twice = scripts.Concat(index.Select(id => (Id: id, File: "index.html"))).Where(x => x.Id != "dw-title")
            .GroupBy(x => x.Id).Where(g => g.Count() > 1).Select(g => $"{g.Key} in {string.Join(", ", g.Select(x => x.File))}");
        Assert.Empty(twice);
    }

    [Fact]
    public void Only_the_sign_in_card_blurs_what_is_behind_it()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Web, "Assets"), "*.css").Where(f => Path.GetFileName(f) != "signin.css"))
        {
            Assert.DoesNotContain("backdrop-filter", File.ReadAllText(file));
        }
    }

    [Fact]
    public void Nothing_marks_a_state_with_a_small_dot()
    {
        var small = new System.Text.RegularExpressions.Regex(@"(?<![\w-])width:\s*(\d+)px");
        foreach (var file in Directory.GetFiles(Path.Combine(Web, "Assets"), "*.css"))
        {
            var dots = File.ReadAllLines(file).Where(l => l.Contains("border-radius: 50%", StringComparison.Ordinal) && small.Match(l) is { Success: true } m && int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) <= 14);
            Assert.Empty(dots);
        }
    }

    [Fact]
    public void The_server_has_one_set_of_json_settings()
    {
        // these two write files that look different on purpose
        string[] owners = ["JsonStyle.cs", "Settings.cs", "TemplateFiles.cs"];
        var server = Path.Combine(ReleaseKeyTests.Root(), "Src", "RabbidLab.Server");
        foreach (var file in Directory.GetFiles(server, "*.cs").Where(f => !owners.Contains(Path.GetFileName(f))))
        {
            Assert.False(File.ReadAllText(file).Contains("new(JsonSerializerDefaults", StringComparison.Ordinal), $"{Path.GetFileName(file)} makes its own json settings, use JsonStyle");
        }
    }

    [Fact]
    public void Ids_are_made_in_one_place()
    {
        // this one is a stamp and not an id
        string[] owners = ["Ids.cs", "CompanySignIn.cs"];
        var server = Path.Combine(ReleaseKeyTests.Root(), "Src", "RabbidLab.Server");
        foreach (var file in Directory.GetFiles(server, "*.cs").Where(f => !owners.Contains(Path.GetFileName(f))))
        {
            Assert.False(File.ReadAllText(file).Contains("RandomNumberGenerator.GetBytes(8)", StringComparison.Ordinal), $"{Path.GetFileName(file)} makes its own ids, use Ids.New()");
        }
    }

    [Fact]
    public void Nothing_has_a_dotted_background()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Web, "Assets"), "*.css"))
        {
            Assert.DoesNotMatch(@"radial-gradient\([^;]*\b0 0 \/ \d+px \d+px", File.ReadAllText(file));
        }
    }
}
