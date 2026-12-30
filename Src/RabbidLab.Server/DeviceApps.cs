using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>a package on the Software page</summary>
public sealed class DeviceApp
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Publisher { get; set; }
    public string? About { get; set; }
    public string Category { get; set; } = DeviceApps.Other;

    // old files have no type, those are all winget
    public string Type { get; set; } = DeviceApps.Winget;

    public string Winget { get; set; } = "";
    public string? Version { get; set; }
    public string? Path { get; set; }
    public string? Framework { get; set; }
    public string? Switches { get; set; }

    /// <summary>typed by hand, replaces the one we'd build from the path and switches</summary>
    public string? Command { get; set; }

    public PackageDetection? Detect { get; set; }

    /// <summary>in minutes</summary>
    public int? TimeLimit { get; set; }

    /// <summary>exit codes that count as success</summary>
    public List<int>? Codes { get; set; }

    /// <summary>required, never or always</summary>
    public string? Restart { get; set; }

    public string? Uninstall { get; set; }
    public List<PackageStep>? Steps { get; set; }
    public List<string>? Files { get; set; }

    /// <summary>how it starts in Installed apps, if that isn't the name we gave it</summary>
    public string? Shows { get; set; }

    public string? By { get; set; }
    public DateTime Changed { get; set; }

    [JsonIgnore]
    public bool BuiltIn { get; set; }

    /// <summary>built-in ones match Installed apps by this instead of Shows</summary>
    [JsonIgnore]
    public Regex? Pattern { get; set; }

    [JsonIgnore]
    public IReadOnlyList<VsCodeExtension> Extensions { get; set; } = [];
}

public sealed record VsCodeExtension(string Id, string Name);

public sealed class DeviceAppsFile
{
    public List<DeviceApp> Apps { get; set; } = [];
}

/// <summary>how we tell it's installed: product code, file, registry key or a script</summary>
public sealed record PackageDetection(string Type, string Value, string? Version = null);

/// <summary>something to run before or after the install</summary>
public sealed record PackageStep(string When, string Type, string Text);

public sealed record AppForm(
    string? Id,
    string? Name,
    string? Winget,
    string? Publisher = null,
    string? About = null,
    string? Category = null,
    string? Shows = null,
    string? Type = null,
    string? Version = null,
    string? Path = null,
    string? Framework = null,
    string? Switches = null,
    string? Command = null,
    PackageDetection? Detect = null,
    int? TimeLimit = null,
    List<int>? Codes = null,
    string? Restart = null,
    string? Uninstall = null,
    List<PackageStep>? Steps = null,
    List<string>? Files = null);

/// <summary>the packages on the Software page, saved in apps.json</summary>
public sealed partial class DeviceApps(DataFolder folder, TimeProvider clock)
{
    public const string Other = "Other";
    public const string Winget = "winget";
    public const string Msi = "msi";
    public const string Exe = "exe";
    public const string Script = "script";

    public const int MaxApps = 300;
    public const int MaxName = 80;

    /// <summary>minutes, unless the package says otherwise</summary>
    public const int UsualTimeLimit = 30;

    /// <summary>winget downloads first, so it gets longer</summary>
    public const int WingetTimeLimit = 45;

    /// <summary>packages in one install job</summary>
    public const int MostAtOnce = Jobs.MaxSteps;

    public static readonly IReadOnlyList<string> Types = [Winget, Msi, Exe, Script];
    public static readonly IReadOnlyList<string> Categories = ["Browsers", "Developer tools", "Admin tools", "Utilities", "Office", "Media", "Runtimes", Other];

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9+_-]{0,31}(\.[A-Za-z0-9+_-]{1,32}){1,7}$")]
    private static partial Regex WingetId();

    private readonly JsonFile<DeviceAppsFile> file = folder.Json<DeviceAppsFile>("apps.json", JsonStyle.Indented);
    private readonly ConditionalWeakTable<DeviceInventory, Matches> matches = new();
    private int edits; // matches from before the last edit are stale

    private sealed record Matches(int Edits, Dictionary<string, DeviceProgram> Programs);

    public IReadOnlyList<DeviceApp> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Apps, .. BuiltInApps.All];
        }
    }

    public DeviceApp? Find(string? id)
    {
        if (BuiltInApps.Find(id) is { } builtIn)
        {
            return builtIn;
        }

        lock (file.Gate)
        {
            return file.Read().Apps.FirstOrDefault(a => a.Id == id);
        }
    }

    /// <summary>what's wrong with a winget id, null when it's fine</summary>
    public static string? BadId(string? winget)
    {
        if (string.IsNullOrWhiteSpace(winget))
        {
            return "Enter the package's winget ID, such as Mozilla.Firefox.";
        }

        var id = winget.Trim();
        if (id.Length > 128 || !WingetId().IsMatch(id))
        {
            return "Enter a winget ID in the form Publisher.App. Use letters, digits, + - and _, with dots between the parts.";
        }
        return null;
    }

    /// <summary>add a package or change the one with this id</summary>
    public (DeviceApp? App, string? Problem) Save(AppForm form, string by, string? newId = null)
    {
        if (BuiltInApps.Is(form.Id))
        {
            return (null, "Built-in packages cannot be edited.");
        }

        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return (null, "Name is required.");
        }
        if (name.Length > MaxName || name.Any(char.IsControl))
        {
            return (null, $"Names can be up to {MaxName} characters.");
        }

        var type = Types.FirstOrDefault(t => t == (form.Type ?? Winget).Trim().ToLowerInvariant());
        if (type is null)
        {
            return (null, "Choose the installer type: Windows Installer (MSI), Executable (EXE), PowerShell script or winget package.");
        }

        PackageSettings? settings = null;
        if (type == Winget)
        {
            if (BadId(form.Winget) is { } badId)
            {
                return (null, badId);
            }
        }
        else
        {
            (settings, var problem) = PackageSettings.Check(type, form);
            if (settings is null)
            {
                return (null, problem);
            }
        }

        var winget = type == Winget ? form.Winget!.Trim() : "";
        lock (file.Gate)
        {
            var saved = file.Read();
            if (Taken(saved, form.Id, name, winget) is { } taken)
            {
                return (null, taken);
            }

            var app = saved.Apps.FirstOrDefault(a => a.Id == form.Id);
            if (app is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, "That package no longer exists.");
                }
                if (saved.Apps.Count >= MaxApps)
                {
                    return (null, $"You can add up to {MaxApps} packages.");
                }

                app = new DeviceApp { Id = newId ?? Ids.New() };
                saved.Apps.Add(app);
            }

            app.Name = name;
            app.Type = type;
            app.Winget = winget;
            app.Category = CategoryNamed(form.Category);
            app.Publisher = PlainText.Line(form.Publisher, 80);
            app.About = PlainText.Line(form.About, 200);
            app.Shows = PlainText.Line(form.Shows, 80);
            app.By = by;
            app.Changed = clock.GetUtcNow().UtcDateTime;
            Apply(settings, app);

            file.Save(saved);
            Interlocked.Increment(ref edits);
            return (app, null);
        }
    }

    private static string? Taken(DeviceAppsFile saved, string? id, string name, string winget)
    {
        var others = saved.Apps.Where(a => a.Id != id).Concat(BuiltInApps.All).ToList();
        if (others.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"A package named {name} already exists.";
        }

        if (winget.Length == 0)
        {
            return null;
        }

        var same = others.FirstOrDefault(a => string.Equals(a.Winget, winget, StringComparison.OrdinalIgnoreCase));
        return same is null ? null : $"{same.Name} already uses the winget ID {same.Winget}.";
    }

    private static string CategoryNamed(string? name) =>
        Categories.FirstOrDefault(c => string.Equals(c, name?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Other;

    // winget has no settings, and one that used to be an MSI loses the ones it had
    private static void Apply(PackageSettings? settings, DeviceApp app)
    {
        app.Version = settings?.Version;
        app.Path = settings?.Path;
        app.Framework = settings?.Framework;
        app.Switches = settings?.Switches;
        app.Command = settings?.Command;
        app.Detect = settings?.Detect;
        app.TimeLimit = settings?.TimeLimit;
        app.Codes = settings?.Codes;
        app.Restart = settings?.Restart;
        app.Uninstall = settings?.Uninstall;
        app.Steps = settings is { Steps.Count: > 0 } ? settings.Steps : null;
        app.Files = settings is { Files.Count: > 0 } ? settings.Files : null;
    }

    public DeviceApp? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Apps.FirstOrDefault(a => a.Id == id) is not { } app)
            {
                return null;
            }

            saved.Apps.Remove(app);
            file.Save(saved);
            Interlocked.Increment(ref edits);
            return app;
        }
    }

    /// <summary>which packages a computer has, by package id</summary>
    public IReadOnlyDictionary<string, DeviceProgram> On(DeviceInventory? inventory)
    {
        if (inventory is null)
        {
            return new Dictionary<string, DeviceProgram>();
        }

        var now = Volatile.Read(ref edits);
        if (matches.TryGetValue(inventory, out var known) && known.Edits == now)
        {
            return known.Programs;
        }

        Dictionary<string, DeviceProgram> installed = [];
        foreach (var app in All())
        {
            if (inventory.Software?.FirstOrDefault(program => IsThis(app, program.Name)) is { } program)
            {
                installed[app.Id] = program;
            }
        }

        matches.AddOrUpdate(inventory, new Matches(now, installed));
        return installed;
    }

    private static bool IsThis(DeviceApp app, string program)
    {
        if (app.Pattern is { } pattern)
        {
            return pattern.IsMatch(program);
        }

        var start = string.IsNullOrWhiteSpace(app.Shows) ? app.Name : app.Shows;
        return program.StartsWith(start, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>their names, or how many when there's more than three</summary>
    public static string Names(IReadOnlyList<DeviceApp> apps) =>
        apps.Count <= 3 ? string.Join(", ", apps.Select(a => a.Name)) : $"{apps.Count} packages";

    /// <summary>the job step that installs it</summary>
    public static JobStep Step(DeviceApp app) => new()
    {
        Title = $"Install {app.Name}",
        Language = DeviceScripts.PowerShell,
        Minutes = TimeLimitOf(app),
        Text = DeviceScripts.Clean(app.Type == Winget ? WingetScripts.Install(app) : PackageScripts.Install(app)),
    };

    public static int TimeLimitOf(DeviceApp app) => app.Type == Winget ? WingetTimeLimit : app.TimeLimit ?? UsualTimeLimit;
}
