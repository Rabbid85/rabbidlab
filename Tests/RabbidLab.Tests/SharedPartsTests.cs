using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbidLab.Tests;

/// <summary>what the page scripts share is written once, and looks that were taken out stay out</summary>
public sealed class SharedPartsTests
{
    [Fact]
    public void No_page_script_has_its_own_copy_of_a_shared_part()
    {
        string[] once =
        [
            "const none = (text) => `<p class=\"muted dw-empty\">",
            "const oops = (e) =>",
            "class=\"icon dw-close\" data-dw-close",
            "const strip = (pairs) => `<div class=\"dw-strip\">",
            "const badge = (text, tone) => `<span class=\"ubadge",
            "const qa = (attr, icon, label) =>",
            "const muted = (",
            "const chip = (text, cls",
            "const section = (title, body",
            "=> `<section class=\"dw-sec\">",
            "boxes.indexOf(box)",
            "=> `<section class=\"jb-part\"",
            "<div class=\"ds-r\">${right}</div>",
            "<div class=\"who\"><span class=\"pic\">${svg(",
            "(iso ? new Date(iso).getTime() : 0);",
        ];
        string[] owners = ["parts.js", "side-panel.js", "grid-ticks.js"];
        var copies = Files("*.js", but: owners)
            .SelectMany(file => once.Where(part => HasText(file, part)).Select(part => $"{Path.GetFileName(file)}: {part}"));

        Assert.Empty(copies);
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
            .SelectMany(file => NamesGiven(Repo.ReadAsset(file)).Select(name => (Name: name, File: file)))
            .ToList();

        Assert.True(given.Count > 100);
        Assert.Empty(InTwoPlaces(given));
    }

    private static List<string> ScriptsOfThePage() =>
        Regex.Matches(File.ReadAllText(Path.Combine(Repo.Web, "index.html")), @"<script src=""Assets/([\w-]+\.js)"" defer></script>")
            .Select(script => script.Groups[1].Value)
            .ToList();

    private static IEnumerable<string> Files(string pattern, params string[] but) =>
        Directory.GetFiles(Repo.Assets, pattern).Where(file => !but.Contains(Path.GetFileName(file)));

    private static bool HasText(string file, string text) => File.ReadAllText(file).Contains(text, StringComparison.Ordinal);

    // what a script puts on window.RabbidLab, one name alone or several in an object
    private static List<string> NamesGiven(string script)
    {
        var names = Regex.Matches(script, @"^  R\.(\w+) = ", RegexOptions.Multiline).Select(alone => alone.Groups[1].Value).ToList();
        foreach (Match several in Regex.Matches(script, @"^  (Object\.assign\(R, |window\.RabbidLab = )\{", RegexOptions.Multiline))
        {
            names.AddRange(KeysOf(script[(several.Index + several.Length)..]));
        }
        return names;
    }

    // the keys of an object, from the text after its first brace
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
        Assert.DoesNotContain(Files("*.js", but: "copy.js"), file => HasText(file, "navigator.clipboard"));
    }

    [Fact]
    public void An_id_is_used_in_one_place_only()
    {
        // of two buttons with one id only the first gets clicks
        var index = IdsIn(Path.Combine(Repo.Web, "index.html"));

        // dw-title is the title of whatever the side panel shows
        var scripts = Files("*.js").SelectMany(file => IdsIn(file).Distinct()).Where(used => used.Name != "dw-title");

        Assert.True(index.Count > 1000);
        Assert.Empty(InTwoPlaces([.. index, .. scripts]));
    }

    private static List<(string Name, string File)> IdsIn(string file) =>
        Regex.Matches(File.ReadAllText(file), @"(?<![\w-])id=""([a-z][\w-]*)""|\.id = '([\w-]+)'")
            .Select(id => (id.Groups[1].Value + id.Groups[2].Value, Path.GetFileName(file)))
            .ToList();

    private static IEnumerable<string> InTwoPlaces(IEnumerable<(string Name, string File)> used) => used
        .GroupBy(place => place.Name)
        .Where(places => places.Count() > 1)
        .Select(places => $"{places.Key} in {string.Join(", ", places.Select(place => place.File))}");

    [Fact]
    public void Only_the_sign_in_card_blurs_what_is_behind_it()
    {
        string[] glass = ["signin.css", "signin-where.css", "signin-notice.css"];
        Assert.DoesNotContain(Files("*.css", but: glass), file => HasText(file, "backdrop-filter"));
    }

    [Fact]
    public void Nothing_marks_a_state_with_a_small_dot()
    {
        var dots = Files("*.css")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"[^{}]*\{[^{}]*\}"))
            .Select(rule => rule.Value)
            .Where(rule => rule.Contains("border-radius: 50%", StringComparison.Ordinal) && WidthOf(rule) <= 14);

        Assert.Empty(dots);
    }

    private static int WidthOf(string rule) => Regex.Match(rule, @"(?<![\w-])width:\s*(\d+)px") is { Success: true } width
        ? int.Parse(width.Groups[1].Value, CultureInfo.InvariantCulture)
        : int.MaxValue;

    [Fact]
    public void The_server_has_one_set_of_json_settings()
    {
        // the last two write files that look different on purpose
        string[] owners = ["JsonStyle.cs", "Settings.cs", "TemplateFiles.cs"];

        Assert.Empty(ServerFilesWith("new(JsonSerializerDefaults", but: owners));
    }

    private static IEnumerable<string?> ServerFilesWith(string text, params string[] but) => Directory.GetFiles(Repo.Server, "*.cs")
        .Where(file => HasText(file, text))
        .Select(Path.GetFileName)
        .Except(but);

    [Fact]
    public void Ids_are_made_in_one_place() =>
        Assert.Empty(ServerFilesWith("RandomNumberGenerator.GetBytes(8)", but: "Ids.cs"));

    [Fact]
    public void Nothing_has_a_dotted_background()
    {
        var dotted = new Regex(@"radial-gradient\([^;]*\b0 0 \/ \d+px \d+px");

        Assert.DoesNotContain(Files("*.css"), file => dotted.IsMatch(File.ReadAllText(file)));
    }

    // date-box.js has both, chrome's own are white and look like no other box
    [Fact]
    public void Dates_and_times_are_never_the_browsers_own_boxes()
    {
        var own = new Regex(@"type=""(date|time|datetime-local|month|week)""");
        var pages = Directory.GetFiles(Repo.Web, "*.html");

        Assert.DoesNotContain(Files("*.js").Concat(pages), file => own.IsMatch(File.ReadAllText(file)));
    }
}
