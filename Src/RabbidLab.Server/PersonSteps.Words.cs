namespace RabbidLab.Server;

// a step as a sentence, and the values that go in it
public static partial class PersonSteps
{
    /// <summary>puts the values in for each {Field}</summary>
    public static string Fill(string? text, IReadOnlyDictionary<string, string> values) =>
        Token().Replace(text ?? "", match => values.GetValueOrDefault(match.Groups[1].Value, "")).Trim();

    public static bool HasField(string text) => Token().IsMatch(text);

    public static bool IsDn(string text) => text.Contains('=') && text.Contains(',');

    /// <summary>just the name out of a dn, anything else stays what it is</summary>
    public static string Shown(string text) => IsDn(text) ? Ldap.Name(text) : text;

    public static string[] Lines(string? text) =>
        (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>without values the {Field} stays in, that's how the job page shows it</summary>
    public static string Sentence(PersonStep step, IReadOnlyDictionary<string, string>? values = null)
    {
        var shown = values?.ToDictionary(value => value.Key, value => Shown(value.Value), StringComparer.OrdinalIgnoreCase);

        string Value(string key)
        {
            var text = step.Values.GetValueOrDefault(key) ?? "";
            return shown is null ? text : Fill(text, shown);
        }

        switch (step.Kind)
        {
            case "create":
                return CreateSentence(Value);
            case "groups":
                return $"Add to {Names(Value("groups"))}";
            case "ungroup":
                return Value("keep") is { Length: > 0 } keep
                    ? $"Remove from groups, keeping {Names(keep)}"
                    : "Remove from every group except the primary group";
            case "manager":
                return Value("manager") is { Length: > 0 } manager ? $"Set the manager to {Shown(manager)}" : "Clear the manager";
            case "reports":
                return Value("to") is { Length: > 0 } boss
                    ? $"Clear the manager and move direct reports to {Shown(boss)}"
                    : "Clear the manager";
            case "props":
                return PropertiesSentence(Value);
            case "move":
                return Value("ou") is { Length: > 0 } ou ? $"Move to {Shown(ou)}" : "Move to the OU selected when it runs";
            case "password":
                return MustChange(step)
                    ? "Reset the password to a random value, changed at next sign-in"
                    : "Reset the password to a random value";
            case "expire":
                return $"Set the account to expire on {Value("date")}";
            case "note":
                return Value("text") is { Length: > 0 } note ? $"Add the note “{note}”" : "Add the note entered when it runs";
            case "home":
                return $"Create the home folder {Value("path")}{After(" as ", Value("drive"))}";
            case "archive":
                return Value("to") is { Length: > 0 } share
                    ? $"Move the home folder to {share}"
                    : "Move the home folder to the share entered when it runs";
            case "delete":
                return "Delete the account. It can be restored from the Recycle Bin.";
            case "email":
                var who = Value("to") is { Length: > 0 } to ? Shown(to) : "the manager";
                var what = step.Values.GetValueOrDefault("about") == Finished ? "what was done" : $"“{Value("subject")}”";
                return $"Email {who} {what}";
            default:
                return Of(step.Kind).Label;
        }
    }

    private static string Names(string lines) => string.Join(", ", Lines(lines).Select(Shown));

    private static string After(string words, string value) => value.Length > 0 ? words + value : "";

    private static string CreateSentence(Func<string, string> value)
    {
        var where = After(" in ", Shown(value("ou")));
        var copied = After(", copying ", value("template"));
        return $"Create {value("name")} ({value("logon")}){where}{copied}";
    }

    private static string PropertiesSentence(Func<string, string> value)
    {
        (string Label, string Value)[] properties =
        [
            ("job title", value("title")),
            ("department", value("department")),
            ("company", value("company")),
            ("office", value("office")),
        ];
        var set = properties
            .Where(property => property.Value.Length > 0)
            .Select(property => $"{property.Label} to {property.Value}")
            .ToList();
        return set.Count > 0 ? $"Set {string.Join(", ", set)}" : "Set properties";
    }
}
