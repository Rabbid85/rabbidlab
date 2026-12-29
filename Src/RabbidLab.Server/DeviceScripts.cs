using System.Text;
using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>a script in the library, runs as SYSTEM</summary>
public sealed class DeviceScript
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public string Language { get; set; } = DeviceScripts.PowerShell;
    public string Text { get; set; } = "";
    public int Minutes { get; set; } = DeviceScripts.UsualMinutes;
    public string? By { get; set; }
    public DateTime Changed { get; set; }

    /// <summary>by name, a role needs a level in every one of them</summary>
    public List<string> Categories { get; set; } = [];

    /// <summary>has its own level per role, its categories don't count then</summary>
    public bool Own { get; set; }

    /// <summary>one of ours, never in scripts.json</summary>
    [JsonIgnore]
    public bool BuiltIn { get; set; }

    [JsonIgnore]
    public IReadOnlyList<ScriptOption> Options { get; set; } = [];

    /// <summary>the script without its options, Text has them on top as variables</summary>
    [JsonIgnore]
    public string Body { get; set; } = "";

    /// <summary>like "{action} {services}", null when the name says enough</summary>
    [JsonIgnore]
    public string? Says { get; set; }

    [JsonIgnore]
    public string? Topic { get; set; }

    public DeviceScript Copy() => (DeviceScript) MemberwiseClone();
}

/// <summary>where somebody put a built-in script</summary>
public sealed class ScriptPlace
{
    public List<string> Categories { get; set; } = [];
    public bool Own { get; set; }
}

/// <summary>scripts.json</summary>
public sealed class DeviceScriptsFile
{
    public List<DeviceScript> Scripts { get; set; } = [];

    /// <summary>null in files from before 1.1.552</summary>
    public List<string>? Categories { get; set; }

    /// <summary>by id, only the ones somebody moved</summary>
    public Dictionary<string, ScriptPlace> BuiltIn { get; set; } = [];
}

/// <summary>the script library</summary>
public sealed class DeviceScripts(DataFolder folder, TimeProvider clock)
{
    public const string PowerShell = "powershell";
    public const string Command = "cmd";
    public const int MaxScripts = 500;
    public const int MaxText = 100_000;
    public const int MaxName = 80;
    public const int MaxAbout = 200;
    public const int UsualMinutes = 10;
    public const int MaxMinutes = 240;
    public const int MostCategories = 40;
    public const int MostCategoryName = 40;

    private const string Checks = "Checks";
    private const string Domain = "Domain";
    private const string Fixes = "Fixes";
    private const string Software = "Software and settings";
    private const string Gone = "That script no longer exists.";

    /// <summary>what a new library starts with</summary>
    public static readonly IReadOnlyList<string> Starting = [Checks, Domain, Fixes, Software];

    private static readonly Dictionary<string, string[]> BuiltInHomes = new()
    {
        [Checks] =
        [
            "network", "signed-in", "uptime", "disk-space",
            "disk-health", "local-admins", "recent-updates", "system-errors",
            "windows-update-sources", "whoami", "list-services", "printers",
            "test-connection", "bitlocker-status", "failed-sign-ins", "installed-software",
            "startup-programs", "debloat-check",
        ],
        [Domain] = ["secure-channel", "find-dc", "dc-list", "domain-trusts", "domain-report"],
        [Fixes] =
        [
            "clear-temp", "clear-print-queue", "flush-dns", "gpupdate",
            "defender-scan", "start-stopped-services", "old-print-jobs", "component-cleanup",
            "reset-windows-update", "repair-system-files", "check-disk", "repair-wmi",
            "sync-clock", "renew-ip", "reset-network", "update-defender",
        ],
        [Software] =
        [
            "wake-on-lan", "winget-install", "winget-uninstall", "winget-update",
            "restart-service", "service-startup", "end-program", "old-profiles",
            "uninstall-update", "firewall-on", "sign-out-disconnected", "power-plan",
            "debloat", "debloat-undo",
        ],
    };

    private static readonly Dictionary<string, string> CategoryOfBuiltIn = BuiltInHomes
        .SelectMany(home => home.Value.Select(id => (Id: BuiltInScripts.Prefix + id, Category: home.Key)))
        .ToDictionary(home => home.Id, home => home.Category);

    private readonly JsonFile<DeviceScriptsFile> file = folder.Json<DeviceScriptsFile>("scripts.json", JsonStyle.Indented);

    /// <summary>null when it can be saved or run</summary>
    public static string? Problem(string? language, string? text)
    {
        if (language is not (PowerShell or Command))
        {
            return "Select PowerShell or Command.";
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return "The script is empty.";
        }

        return text.Length > MaxText ? $"Scripts can be up to {MaxText:N0} characters." : null;
    }

    /// <summary>null when the script can go in all of them</summary>
    public static string? CategoryProblem(IReadOnlyCollection<string>? categories, IReadOnlyList<string> all)
    {
        if (categories is not { Count: > 0 })
        {
            return "Select at least one category.";
        }

        return categories.FirstOrDefault(category => !all.Contains(category)) is { } gone
            ? $"The category {gone} no longer exists. Open the script again."
            : null;
    }

    /// <summary>Windows line ends, one at the end</summary>
    public static string Clean(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd().Replace("\n", "\r\n") + "\r\n";

    /// <summary>the only way a value gets into a PowerShell script</summary>
    public static string Quote(string text) => "'" + Escape(text) + "'";

    /// <summary>PowerShell ends a string at curly quotes too, so those get doubled as well</summary>
    public static string Escape(string text)
    {
        var safe = new StringBuilder(text.Length + 8);
        foreach (var letter in text)
        {
            safe.Append(letter);
            if (letter is '\'' or '‘' or '’' or '‚' or '‛')
            {
                safe.Append(letter);
            }
        }

        return safe.ToString();
    }

    public static int Minutes(int? minutes) => Math.Clamp(minutes ?? UsualMinutes, 1, MaxMinutes);

    /// <summary>ours come last</summary>
    public IReadOnlyList<DeviceScript> All()
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            return
            [
                .. saved.Scripts.OrderBy(script => script.Name, StringComparer.OrdinalIgnoreCase).Select(script => Placed(script, null)),
                .. BuiltInScripts.All.Select(script => PlacedBuiltIn(saved, script)),
            ];
        }
    }

    public DeviceScript? Find(string? id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (BuiltInScripts.Find(id) is { } builtIn)
            {
                return PlacedBuiltIn(saved, builtIn);
            }

            return FindSaved(saved, id) is { } script ? Placed(script, null) : null;
        }
    }

    public IReadOnlyList<string> Categories()
    {
        lock (file.Gate)
        {
            return [.. CategoriesIn(file.Read())];
        }
    }

    /// <summary>null means it worked</summary>
    public string? AddCategory(string? name)
    {
        var category = name?.Trim() ?? "";
        if (category.Length is 0 or > MostCategoryName || category.Any(char.IsControl))
        {
            return $"Enter a category name of up to {MostCategoryName} characters.";
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            var categories = CategoriesIn(saved);
            if (categories.Contains(category, StringComparer.OrdinalIgnoreCase))
            {
                return $"A category named {category} already exists.";
            }

            if (categories.Count >= MostCategories)
            {
                return $"There can be up to {MostCategories} script categories.";
            }

            saved.Categories = [.. categories, category];
            file.Save(saved);
            return null;
        }
    }

    /// <summary>move a script, ours or theirs. Null means it worked</summary>
    public string? Place(string id, IReadOnlyCollection<string>? categories)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var all = CategoriesIn(saved);
            if (CategoryProblem(categories, all) is { } problem)
            {
                return problem;
            }

            List<string> chosen = [.. all.Where(categories!.Contains)];
            if (BuiltInScripts.Find(id) is { } builtIn)
            {
                saved.BuiltIn[id] = new ScriptPlace { Categories = chosen, Own = PlacedBuiltIn(saved, builtIn).Own };
            }
            else if (FindSaved(saved, id) is { } script)
            {
                script.Categories = chosen;
            }
            else
            {
                return Gone;
            }

            file.Save(saved);
            return null;
        }
    }

    /// <summary>its own levels per role, or back to what its categories give. False when it's gone</summary>
    public bool SetOwn(string id, bool own)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (BuiltInScripts.Find(id) is { } builtIn)
            {
                saved.BuiltIn[id] = new ScriptPlace { Categories = PlacedBuiltIn(saved, builtIn).Categories, Own = own };
            }
            else if (FindSaved(saved, id) is { } script)
            {
                script.Categories = Placed(script, null).Categories;
                script.Own = own;
            }
            else
            {
                return false;
            }

            file.Save(saved);
            return true;
        }
    }

    /// <summary>no categories in the form leaves it where it is. An import brings its own id for a new one</summary>
    public (DeviceScript? Script, string? Problem) Save(ScriptForm form, string by, string? newId = null)
    {
        if (BuiltInScripts.Is(form.Id))
        {
            return (null, "Built-in scripts cannot be edited. Duplicate the script to create your own copy.");
        }

        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return (null, "Script name is required.");
        }

        if (name.Length > MaxName)
        {
            return (null, $"Names can be up to {MaxName} characters.");
        }

        if (Problem(form.Language, form.Text) is { } problem)
        {
            return (null, problem);
        }

        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Scripts.Any(other => other.Id != form.Id && string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A script named {name} already exists.");
            }

            var all = CategoriesIn(saved);
            if (form.Categories is not null && CategoryProblem(form.Categories, all) is { } wrongCategory)
            {
                return (null, wrongCategory);
            }

            var script = FindSaved(saved, form.Id);
            if (script is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, Gone);
                }

                if (saved.Scripts.Count >= MaxScripts)
                {
                    return (null, $"The script library is limited to {MaxScripts} scripts.");
                }

                script = new DeviceScript { Id = newId ?? Ids.New() };
                saved.Scripts.Add(script);
            }

            script.Name = name;
            script.About = ShortAbout(form.About);
            script.Language = form.Language!;
            script.Text = Clean(form.Text!);
            script.Minutes = Minutes(form.Minutes);
            script.By = by;
            script.Changed = clock.GetUtcNow().UtcDateTime;
            script.Categories = form.Categories is null
                ? Placed(script, null).Categories
                : [.. all.Where(form.Categories.Contains)];

            file.Save(saved);
            return (script, null);
        }
    }

    public DeviceScript? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var script = FindSaved(saved, id);
            if (script is null)
            {
                return null;
            }

            saved.Scripts.Remove(script);
            file.Save(saved);
            return script;
        }
    }

    private static IReadOnlyList<string> CategoriesIn(DeviceScriptsFile saved) => saved.Categories ?? Starting;

    private static DeviceScript? FindSaved(DeviceScriptsFile saved, string? id) =>
        saved.Scripts.FirstOrDefault(script => script.Id == id);

    private static DeviceScript PlacedBuiltIn(DeviceScriptsFile saved, DeviceScript script) =>
        Placed(script, saved.BuiltIn.GetValueOrDefault(script.Id));

    // a copy, the ones we hand out must not change the library
    private static DeviceScript Placed(DeviceScript script, ScriptPlace? place)
    {
        var copy = script.Copy();
        copy.Own = place?.Own ?? script.Own;
        copy.Categories = [.. place?.Categories ?? script.Categories];

        // a script from before categories could do anything, so it lands in Software and settings
        if (copy.Categories.Count == 0)
        {
            copy.Categories.Add(CategoryOfBuiltIn.GetValueOrDefault(script.Id, Software));
        }

        return copy;
    }

    private static string? ShortAbout(string? about)
    {
        var text = about?.Trim() ?? "";
        if (text.Length == 0)
        {
            return null;
        }

        return text.Length > MaxAbout ? text[..MaxAbout] : text;
    }
}
