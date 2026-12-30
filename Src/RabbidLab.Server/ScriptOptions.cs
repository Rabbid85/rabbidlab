using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>something a built-in script asks for when it's run. Key is the PowerShell variable the answer goes into</summary>
public sealed class ScriptOption
{
    public required string Key { get; init; }
    public required string Kind { get; init; }
    public required string Label { get; init; }

    /// <summary>for one of a few (pick) and any of a few (ticks)</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>how long the script may run, for each choice of a pick that decides that</summary>
    public IReadOnlyList<int> Minutes { get; init; } = [];

    public string? Unit { get; init; }
    public int Least { get; init; } = 1;
    public int Most { get; init; } = 1;

    /// <summary>an example of a text</summary>
    public string? Hint { get; init; }

    /// <summary>what a text has to look like</summary>
    public string? Pattern { get; init; }

    /// <summary>what the page starts with</summary>
    public IReadOnlyList<string> Value { get; init; } = [];

    /// <summary>what a step runs with that was saved before the script had options, when that isn't Value</summary>
    public IReadOnlyList<string>? Before { get; init; }
}

/// <summary>checks what somebody chose for a built-in script, and puts it into the script</summary>
public static class ScriptOptions
{
    public const string Services = "services";
    public const string Pick = "pick";
    public const string Ticks = "ticks";
    public const string Number = "number";
    public const string Text = "text";

    /// <summary>the display names of the services, in the same order, for titles</summary>
    public const string ShownServices = "services.shown";

    public const int MostServices = 50;
    public const int MostText = 200;
    private const int MostServiceName = 256;

    // --- the values ---
    /// <summary>a value for every option: what was chosen, or what it starts with</summary>
    public static Dictionary<string, List<string>> Filled(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        var filled = script.Options.ToDictionary(option => option.Key, option => ValueOf(option, set));
        if (set?.GetValueOrDefault(ShownServices) is { } shown
            && filled.GetValueOrDefault(Services) is { } names
            && shown.Count == names.Count)
        {
            filled[ShownServices] = [.. shown.Zip(names, (name, service) => IsShowable(name) ? name : service)];
        }
        return filled;
    }

    private static List<string> ValueOf(ScriptOption option, Dictionary<string, List<string>>? set)
    {
        if (set is null)
        {
            return [.. option.Before ?? option.Value];
        }
        return set.GetValueOrDefault(option.Key) is { } chosen ? Tidy(option, chosen) : [.. option.Value];
    }

    private static List<string> Tidy(ScriptOption option, List<string> chosen)
    {
        var values = chosen.Select(value => value?.Trim() ?? "");
        return option.Kind switch
        {
            Ticks => [.. option.Choices.Where(values.Contains)],
            Services => [.. values.Where(value => value.Length > 0)],
            _ => [.. values.Take(1)],
        };
    }

    private static bool IsShowable(string? name) => name is { Length: > 0 and <= MostServiceName } && !name.Any(char.IsControl);

    /// <summary>what a step keeps, null for a script without options</summary>
    public static Dictionary<string, List<string>>? Kept(DeviceScript? script, Dictionary<string, List<string>>? set) =>
        script is null || script.Options.Count == 0 || set is null ? null : Filled(script, set);

    // --- checking ---
    /// <summary>why the script can't run with these values, null when it can</summary>
    public static string? Problem(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        var filled = Filled(script, set);
        var problem = script.Options.Select(option => ProblemWith(option, filled[option.Key])).FirstOrDefault(found => found is not null);
        return problem is null ? null : $"{script.Name}: {problem}";
    }

    private static string? ProblemWith(ScriptOption option, List<string> values)
    {
        var value = values.FirstOrDefault() ?? "";
        return option.Kind switch
        {
            Services => ProblemWithServices(values),
            Ticks => values.Count > 0 ? null : $"select at least one under {option.Label}.",
            Pick => option.Choices.Contains(value) ? null : $"select one under {option.Label}.",
            Number => IsInRange(option, value) ? null : $"enter a number from {option.Least} to {option.Most} under {option.Label}.",
            _ => ProblemWithText(option, value),
        };
    }

    private static string? ProblemWithServices(List<string> names)
    {
        if (names.Count == 0)
        {
            return "select at least one service.";
        }
        if (names.Count > MostServices)
        {
            return $"select up to {MostServices} services.";
        }
        return names.All(IsServiceName) ? null : "one of the service names is not a service name.";
    }

    private static bool IsServiceName(string name) =>
        name.Length <= MostServiceName && !name.Any(letter => char.IsControl(letter) || letter is '/' or '\\' or '*' or '?');

    private static bool IsInRange(ScriptOption option, string value) =>
        int.TryParse(value, out var number) && number >= option.Least && number <= option.Most;

    private static string? ProblemWithText(ScriptOption option, string value)
    {
        var label = PlainText.LowerFirst(option.Label);
        if (value.Length == 0)
        {
            return $"enter the {label}.";
        }
        if (value.Length <= MostText && !value.Any(char.IsControl) && Fits(option.Pattern, value))
        {
            return null;
        }
        var example = option.Hint is null ? "" : $" Example: {option.Hint}";
        return $"the {label} is not valid.{example}";
    }

    private static bool Fits(string? pattern, string value) =>
        pattern is null || Regex.IsMatch(value, pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // --- running ---
    /// <summary>the script as it runs, with each value as a quoted variable on top</summary>
    public static string TextOf(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        if (script.Options.Count == 0)
        {
            return script.Text;
        }

        var filled = Filled(script, set);
        var variables = new StringBuilder();
        foreach (var option in script.Options)
        {
            variables.Append($"${option.Key} = {Written(option, filled[option.Key])}\n");
        }
        return DeviceScripts.Clean($"{variables}\n{script.Body}");
    }

    private static string Written(ScriptOption option, List<string> values)
    {
        var value = values.FirstOrDefault() ?? "";
        return option.Kind switch
        {
            Services or Ticks => $"@({string.Join(", ", values.Select(DeviceScripts.Quote))})",
            Number => int.TryParse(value, out var number) ? $"{number}" : "0",
            _ => DeviceScripts.Quote(value),
        };
    }

    /// <summary>what the script does with these values, for lists and the timeline</summary>
    public static string Title(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        if (script.Says is null)
        {
            return script.Name;
        }

        var filled = Filled(script, set);
        var title = script.Says;
        foreach (var option in script.Options)
        {
            var place = $"{{{option.Key}}}";
            var shown = option.Kind == Services ? filled.GetValueOrDefault(ShownServices) : null;
            var words = WordsFor(shown ?? filled[option.Key]);
            if (words.Length == 0 && title.Contains(place, StringComparison.Ordinal))
            {
                return script.Name;
            }
            title = title.Replace(place, words, StringComparison.Ordinal);
        }
        return title;
    }

    private static string WordsFor(List<string> values) =>
        values.Count > 2 ? $"{values[0]} and {values.Count - 1} more services" : string.Join(" and ", values);

    /// <summary>how long it may run with these values</summary>
    public static int Minutes(DeviceScript script, Dictionary<string, List<string>>? set)
    {
        if (script.Options.FirstOrDefault(option => option.Minutes.Count > 0) is not { } decides)
        {
            return script.Minutes;
        }
        var chosen = Filled(script, set)[decides.Key].FirstOrDefault() ?? "";
        var index = decides.Choices.ToList().IndexOf(chosen);
        return index < 0 ? script.Minutes : decides.Minutes[index];
    }

    /// <summary>a script from the library as a step of a job</summary>
    public static JobStep Step(DeviceScript script, Dictionary<string, List<string>>? set = null) => new()
    {
        Title = Title(script, set),
        Language = script.Language,
        Text = TextOf(script, set),
        Minutes = Minutes(script, set),
    };

    /// <summary>the options for the page</summary>
    public static IEnumerable<object> Shown(DeviceScript script) => script.Options.Select(option => new
    {
        key = option.Key,
        kind = option.Kind,
        label = option.Label,
        choices = option.Choices,
        minutes = option.Minutes,
        unit = option.Unit,
        least = option.Least,
        most = option.Most,
        hint = option.Hint,
        pattern = option.Pattern,
        value = option.Value,
        before = option.Before ?? option.Value,
    });
}
