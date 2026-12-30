using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbidLab.Tests;

/// <summary>Shared page parts are defined once (parts.js, side-panel.js, grid-ticks.js) and never redefined in a page's own script.</summary>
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
            "boxes.indexOf(box)", // a list's ticks: grid-ticks.js
            "=> `<section class=\"jb-part\"", "<div class=\"ds-r\">${right}</div>",
            "<div class=\"who\"><span class=\"pic\">${svg(", "(iso ? new Date(iso).getTime() : 0);",
        ];
        string[] owners = ["parts.js", "side-panel.js", "grid-ticks.js"];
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
    public void The_page_loads_what_every_script_uses_before_the_scripts_of_its_pages()
    {
        var scripts = ScriptsOfThePage();
        string[] first = ["palette.js", "backdrop-kinds.js", "backdrop.js", "skeleton.js", "release-notes.js", "basics.js"];
        // later scripts take what these give from RabbidLab while they load
        string[] forAll =
        [
            "dates.js", "requests.js", "session.js", "access.js", "pages.js", "busy.js", "toasts.js", "undo.js", "sure.js", "page-top.js",
            "drop-list.js", "copy.js", "side-panel.js", "stepper.js", "live.js",
        ];

        Assert.Equal(first, scripts.Take(first.Length));
        var parts = scripts.IndexOf("parts.js");
        Assert.All(forAll, name => Assert.InRange(scripts.IndexOf(name), first.Length, parts - 1));
        Assert.True(parts < scripts.IndexOf("grid.js"));
    }

    [Fact]
    public void Every_shared_name_is_given_once()
    {
        // the later one would quietly take the place of the first
        var given = ScriptsOfThePage()
            .SelectMany(file => NamesGiven(File.ReadAllText(Path.Combine(Web, "Assets", file))).Select(name => (Name: name, File: file)))
            .ToList();
        var twice = given
            .GroupBy(x => x.Name)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} in {string.Join(", ", g.Select(x => x.File))}");

        Assert.True(given.Count > 100);
        Assert.Empty(twice);
    }

    private static List<string> ScriptsOfThePage()
    {
        var page = File.ReadAllText(Path.Combine(Web, "index.html"));
        return Regex.Matches(page, @"<script src=""Assets/([\w-]+\.js)"" defer></script>").Select(script => script.Groups[1].Value).ToList();
    }

    /// <summary>The names a script puts on window.RabbidLab, one alone or several in an object.</summary>
    private static List<string> NamesGiven(string script)
    {
        var names = Regex.Matches(script, @"^  R\.(\w+) = ", RegexOptions.Multiline).Select(alone => alone.Groups[1].Value).ToList();
        foreach (Match several in Regex.Matches(script, @"^  (Object\.assign\(R, |window\.RabbidLab = )\{", RegexOptions.Multiline))
        {
            names.AddRange(KeysOf(script[(several.Index + several.Length)..]));
        }
        return names;
    }

    /// <summary>The keys of an object, from the text after its first brace.</summary>
    private static List<string> KeysOf(string text)
    {
        var keys = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; depth >= 0; i++)
        {
            if (depth == 0 && text[i] is ',' or '}')
            {
                keys.Add(Regex.Match(text[start..i], @"^\s*(\w*)").Groups[1].Value);
                start = i + 1;
            }

            if (text[i] is '{' or '(' or '[')
            {
                depth++;
            }
            else if (text[i] is '}' or ')' or ']')
            {
                depth--;
            }
        }
        return keys.Where(key => key.Length > 0).ToList();
    }

    [Fact]
    public void Only_copy_js_writes_to_the_clipboard()
    {
        // over plain http the browser has no clipboard, and only copy.js knows the other way
        var others = Directory.GetFiles(Path.Combine(Web, "Assets"), "*.js")
            .Where(file => Path.GetFileName(file) != "copy.js" && File.ReadAllText(file).Contains("navigator.clipboard", StringComparison.Ordinal))
            .Select(Path.GetFileName);

        Assert.Empty(others);
    }

    [Fact]
    public void An_id_is_used_in_one_place_only()
    {
        // A button with an id that another window also has gets no clicks: the page gives them to the first one.
        var page = new Regex(@"(?<![\w-])id=""([a-z][\w-]*)""|\.id = '([\w-]+)'");
        string Id(Match m) => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        var index = page.Matches(File.ReadAllText(Path.Combine(Web, "index.html"))).Select(Id).ToList();
        Assert.True(index.Count > 1000);
        Assert.Empty(index.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key));
        // dw-title is the title of whatever the side panel shows.
        var scripts = Directory.GetFiles(Path.Combine(Web, "Assets"), "*.js")
            .SelectMany(f => page.Matches(File.ReadAllText(f)).Select(Id).Distinct().Select(id => (Id: id, File: Path.GetFileName(f))));
        var twice = scripts.Concat(index.Select(id => (Id: id, File: "index.html"))).Where(x => x.Id != "dw-title")
            .GroupBy(x => x.Id).Where(g => g.Count() > 1).Select(g => $"{g.Key} in {string.Join(", ", g.Select(x => x.File))}");
        Assert.Empty(twice);
    }

    [Fact]
    public void Only_the_sign_in_card_blurs_what_is_behind_it()
    {
        string[] glass = ["signin.css", "signin-where.css", "signin-notice.css"];
        foreach (var file in Directory.GetFiles(Path.Combine(Web, "Assets"), "*.css").Where(f => !glass.Contains(Path.GetFileName(f))))
        {
            Assert.DoesNotContain("backdrop-filter", File.ReadAllText(file));
        }
    }

    [Fact]
    public void Nothing_marks_a_state_with_a_small_dot()
    {
        var small = new Regex(@"(?<![\w-])width:\s*(\d+)px");
        foreach (var file in Directory.GetFiles(Path.Combine(Web, "Assets"), "*.css"))
        {
            var dots = Regex.Matches(File.ReadAllText(file), @"[^{}]*\{[^{}]*\}")
                .Select(rule => rule.Value)
                .Where(rule => rule.Contains("border-radius: 50%", StringComparison.Ordinal))
                .Where(rule => small.Match(rule) is { Success: true } width && int.Parse(width.Groups[1].Value, CultureInfo.InvariantCulture) <= 14);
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
        string[] owners = ["Ids.cs"];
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
