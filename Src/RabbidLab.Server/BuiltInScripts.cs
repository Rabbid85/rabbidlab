namespace RabbidLab.Server;

/// <summary>scripts for common jobs that come with the console. nobody can edit or delete one, Duplicate makes a copy that can be</summary>
public static partial class BuiltInScripts
{
    public const string Prefix = "builtin-";
    private static readonly DateTime Changed = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    // how Add scripts groups them. who may run one goes by its category (DeviceScripts), not by this
    private static readonly (string Topic, BuiltIn[] Scripts)[] Groups =
    [
        ("Services", [.. ServiceScripts, .. DebloatScripts]),
        ("Printing", PrintingScripts),
        ("Disk and cleanup", DiskScripts),
        ("Windows Update", UpdateScripts),
        ("Repair", RepairScripts),
        ("Network", NetworkScripts),
        ("Security", SecurityScripts),
        ("Users", UserScripts),
        ("Domain", DomainScripts),
        ("Software", SoftwareScripts),
        ("Power and startup", PowerScripts),
    ];

    public static readonly IReadOnlyList<string> Topics = [.. Groups.Select(group => group.Topic)];
    public static readonly IReadOnlyList<DeviceScript> All =
        [.. Groups.SelectMany(group => group.Scripts.Select(script => ToScript(group.Topic, script)))];

    public static bool Is(string? id) => id is not null && id.StartsWith(Prefix, StringComparison.Ordinal);

    public static DeviceScript? Find(string? id) => Is(id) ? All.FirstOrDefault(script => script.Id == id) : null;

    private sealed record BuiltIn(string Id, string Name)
    {
        public required string About { get; init; }
        public required string Body { get; init; }
        public string Language { get; init; } = DeviceScripts.PowerShell;
        public int Minutes { get; init; } = DeviceScripts.UsualMinutes;

        /// <summary>like "{action} {services}", null when the name says enough</summary>
        public string? Says { get; init; }
        public IReadOnlyList<ScriptOption> Options { get; init; } = [];
    }

    private static DeviceScript ToScript(string topic, BuiltIn builtIn)
    {
        var script = new DeviceScript
        {
            Id = Prefix + builtIn.Id,
            Name = builtIn.Name,
            About = builtIn.About,
            Topic = topic,
            Language = builtIn.Language,
            Text = DeviceScripts.Clean(builtIn.Body),
            Body = builtIn.Body,
            Minutes = builtIn.Minutes,
            Says = builtIn.Says,
            Options = builtIn.Options,
            Changed = Changed,
            BuiltIn = true,
        };
        script.Text = ScriptOptions.TextOf(script, null);
        return script;
    }

    // --- what a script asks for ---
    /// <summary>before is what steps run with that were saved when the script had no options yet</summary>
    private static ScriptOption TheServices(params string[] before) => new()
    {
        Key = ScriptOptions.Services,
        Kind = ScriptOptions.Services,
        Label = "Services",
        Before = before,
    };

    /// <summary>starts with the first one. minutes is how long the script may run, for each choice</summary>
    private static ScriptOption Pick(string key, string label, string[] choices, params int[] minutes) => new()
    {
        Key = key,
        Kind = ScriptOptions.Pick,
        Label = label,
        Choices = choices,
        Value = [choices[0]],
        Minutes = minutes,
    };

    private static ScriptOption Ticks(string key, string label, string[] choices, params string[] ticked) => new()
    {
        Key = key,
        Kind = ScriptOptions.Ticks,
        Label = label,
        Choices = choices,
        Value = ticked,
    };

    private static ScriptOption Hours(string label, int hours) => new()
    {
        Key = "hours",
        Kind = ScriptOptions.Number,
        Label = label,
        Unit = "hours",
        Value = [$"{hours}"],
        Least = 1,
        Most = 8760,
    };

    private static ScriptOption Days(string label, int days) => new()
    {
        Key = "days",
        Kind = ScriptOptions.Number,
        Label = label,
        Unit = "days",
        Value = [$"{days}"],
        Least = 1,
        Most = 3650,
    };

    private static ScriptOption Typed(string key, string label, string hint, string pattern) => new()
    {
        Key = key,
        Kind = ScriptOptions.Text,
        Label = label,
        Hint = hint,
        Pattern = pattern,
    };
}
