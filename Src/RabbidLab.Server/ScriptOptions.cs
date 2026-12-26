using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>Something a built-in script asks for when it is run. Key is the PowerShell variable its answer goes into.</summary>
public sealed class ScriptOption
{
    public required string Key { get; init; }
    public required string Kind { get; init; }
    public required string Label { get; init; }

    /// <summary>What can be chosen, for one of a few (pick) and any of a few (ticks).</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>For a pick that decides how long the script may run: the minutes of each choice.</summary>
    public IReadOnlyList<int> Minutes { get; init; } = [];

    public string? Unit { get; init; }
    public int Least { get; init; } = 1;
    public int Most { get; init; } = 1;

    /// <summary>An example for a text, and what a text has to look like.</summary>
    public string? Hint { get; init; }
    public string? Pattern { get; init; }

    /// <summary>What the page starts with.</summary>
    public IReadOnlyList<string> Value { get; init; } = [];

    /// <summary>What a step saved before the script had options runs with, when that isn't Value.</summary>
    public IReadOnlyList<string>? Before { get; init; }
}

/// <summary>The options of built-in scripts: checking what someone chose, and putting it into the script as PowerShell variables.</summary>
public static class ScriptOptions
{
    public const string Services = "services";
    public const string Pick = "pick";
    public const string Ticks = "ticks";
    public const string Number = "number";
    public const string Text = "text";

    /// <summary>Beside the service names: their display names, in the same order, for titles.</summary>
    public const string ShownServices = "services.shown";

    public const int MostServices = 50;
    public const int MostText = 200;
    private const int MostServiceName = 256;

    /// <summary>The value of every option: what was chosen, else what it starts with. A step from before the script had options gets what the script did then.</summary>
    public static Dictionary<string, List<string>> Filled(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        var filled = script.Options.ToDictionary(o => o.Key, o => set is null ? [.. o.Before ?? o.Value] : set.GetValueOrDefault(o.Key) is { } chosen ? Tidy(o, chosen) : o.Value.ToList());
        if (set?.GetValueOrDefault(ShownServices) is { } shown && filled.GetValueOrDefault(Services) is { } names && shown.Count == names.Count)
        {
            filled[ShownServices] = [.. shown.Select((s, i) => s is { Length: > 0 and <= MostServiceName } && !s.Any(char.IsControl) ? s : names[i])];
        }
        return filled;
    }

    // Choices in the script's own order, and nothing twice.
    private static List<string> Tidy(ScriptOption o, List<string> chosen)
    {
        var values = chosen.Select(v => v?.Trim() ?? "");
        return o.Kind switch
        {
            Ticks => [.. o.Choices.Where(values.Contains)],
            Services => [.. values.Where(v => v.Length > 0)],
            _ => [.. values.Take(1)],
        };
    }

    /// <summary>What a step keeps: the values of the script's own options, or null for a script without any.</summary>
    public static Dictionary<string, List<string>>? Kept(DeviceScript? script, Dictionary<string, List<string>>? set) =>
        script is null || script.Options.Count == 0 || set is null ? null : Filled(script, set);

    /// <summary>Why the script can't run with these values, or null when it can.</summary>
    public static string? Problem(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        var filled = Filled(script, set);
        return script.Options.Select(o => Problem(o, filled[o.Key])).FirstOrDefault(p => p is not null) is { } problem ? $"{script.Name}: {problem}" : null;
    }

    private static string? Problem(ScriptOption o, List<string> values)
    {
        var label = char.ToLowerInvariant(o.Label[0]) + o.Label[1..];
        var value = values.FirstOrDefault() ?? "";
        switch (o.Kind)
        {
            case Services when values.Count == 0:
                return "select at least one service.";
            case Services when values.Count > MostServices:
                return $"select up to {MostServices} services.";
            case Services:
                return values.Any(v => v.Length > MostServiceName || v.Any(ch => char.IsControl(ch) || ch is '/' or '\\' or '*' or '?')) ? "one of the service names is not a service name." : null;
            case Ticks:
                return values.Count == 0 ? $"select at least one under {o.Label}." : null;
            case Pick:
                return o.Choices.Contains(value) ? null : $"select one under {o.Label}.";
            case Number:
                return int.TryParse(value, out var n) && n >= o.Least && n <= o.Most ? null : $"enter a number from {o.Least} to {o.Most} under {o.Label}.";
            default:
                return value.Length == 0 ? $"enter the {label}."
                    : value.Length > MostText || value.Any(char.IsControl) || (o.Pattern is not null && !Regex.IsMatch(value, o.Pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
                        ? $"the {label} is not valid.{(o.Hint is null ? "" : $" Example: {o.Hint}")}" : null;
        }
    }

    /// <summary>The script as it runs: each value as a variable at the top, quoted, then the script itself.</summary>
    public static string TextOf(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        if (script.Options.Count == 0)
        {
            return script.Text;
        }
        var filled = Filled(script, set);
        var top = new StringBuilder();
        foreach (var o in script.Options)
        {
            var values = filled[o.Key];
            top.Append('$').Append(o.Key).Append(" = ").Append(o.Kind switch
            {
                Services or Ticks => $"@({string.Join(", ", values.Select(DeviceScripts.Quote))})",
                Number => int.TryParse(values.FirstOrDefault(), out var n) ? n : 0,
                _ => DeviceScripts.Quote(values.FirstOrDefault() ?? ""),
            }).Append('\n');
        }
        return DeviceScripts.Clean($"{top}\n{script.Body}");
    }

    /// <summary>What the script does with these values, as lists and the timeline name it.</summary>
    public static string Title(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        if (script.Says is null)
        {
            return script.Name;
        }
        var filled = Filled(script, set);
        var title = script.Says;
        foreach (var o in script.Options)
        {
            var values = (o.Kind == Services ? filled.GetValueOrDefault(ShownServices) : null) ?? filled[o.Key];
            var words = values.Count > 2 ? $"{values[0]} and {values.Count - 1} more services" : string.Join(" and ", values);
            if (words.Length == 0 && title.Contains($"{{{o.Key}}}", StringComparison.Ordinal))
            {
                return script.Name;
            }
            title = title.Replace($"{{{o.Key}}}", words, StringComparison.Ordinal);
        }
        return title;
    }

    /// <summary>How long it may run with these values.</summary>
    public static int Minutes(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        if (script.Options.FirstOrDefault(o => o.Minutes.Count > 0) is not { } o)
        {
            return script.Minutes;
        }
        var at = o.Choices.ToList().IndexOf(Filled(script, set)[o.Key].FirstOrDefault() ?? "");
        return at >= 0 ? o.Minutes[at] : script.Minutes;
    }

    /// <summary>A library script as a job's step.</summary>
    public static JobStep Step(DeviceScript script, Dictionary<string, List<string>>? set = null) =>
        new() { Title = Title(script, set), Language = script.Language, Text = TextOf(script, set), Minutes = Minutes(script, set) };

    /// <summary>The options as the pages draw them.</summary>
    public static IEnumerable<object> Shown(DeviceScript script) => script.Options.Select(o => new
    {
        key = o.Key, kind = o.Kind, label = o.Label, choices = o.Choices, minutes = o.Minutes, unit = o.Unit, least = o.Least, most = o.Most, hint = o.Hint, pattern = o.Pattern, value = o.Value, before = o.Before ?? o.Value,
    });
}
