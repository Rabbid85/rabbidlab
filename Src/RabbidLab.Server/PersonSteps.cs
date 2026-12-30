using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>every step a job for a person can have, and what's wrong with a job</summary>
public static partial class PersonSteps
{
    /// <summary>Confirm means they sign in again before running it, same as by hand</summary>
    public sealed record Kind(string Key, string Group, string Label, string Permission, bool Confirm, IReadOnlyList<string> Values);

    private const string Account = "Account";
    private const string Details = "Details";
    private const string Groups = "Groups";
    private const string Files = "Files and computers";

    public static readonly IReadOnlyList<Kind> All =
    [
        new("create", Account, "Create user", Permissions.AdCreate, true, ["name", "logon", "ou", "template"]),
        new("enable", Account, "Enable the account", Permissions.AdEnable, false, []),
        new("disable", Account, "Disable the account", Permissions.AdEnable, false, []),
        new("password", Account, "Reset the password to a random value", Permissions.AdPassword, true, ["change"]),
        new("expire", Account, "Set account expiration", Permissions.AdChange, false, ["date"]),
        new("delete", Account, "Delete the account", Permissions.AdDelete, false, []),
        new("props", Details, "Set properties", Permissions.AdChange, false, ["title", "department", "company", "office"]),
        new("manager", Details, "Set the manager", Permissions.AdChange, false, ["manager"]),
        new("reports", Details, "Clear the manager and reassign direct reports", Permissions.AdChange, false, ["to"]),
        new("contact", Details, "Remove the phone number and office", Permissions.AdChange, false, []),
        new("hide", Details, "Hide from address lists", Permissions.AdChange, false, []),
        new("note", Details, "Add a note", Permissions.AdChange, false, ["text"]),
        new("move", Details, "Move to another OU", Permissions.AdChange, false, ["ou"]),
        new("groups", Groups, "Add to groups", Permissions.AdGroups, true, ["groups"]),
        new("ungroup", Groups, "Remove from groups", Permissions.AdGroups, true, ["keep"]),
        new("home", Files, "Create a home folder", Permissions.AdChange, false, ["path", "drive"]),
        new("archive", Files, "Move the home folder to the archive share", Permissions.AdChange, false, ["to"]),
        new("purge", Files, "Delete the archived home folder", Permissions.AdChange, false, []),
        new("signout", Files, "Sign out of every computer", Permissions.SeatsActions, false, []),
        new("computers", Files, "Disable their computers", Permissions.AdEnable, false, []),
        new("email", "Email", "Email a person", Permissions.AdView, false, ["to", "about", "subject", "text"]),
    ];

    /// <summary>works in braces without asking for it. Manager is their own, unless the job asks for one</summary>
    public static readonly string[] Known = ["Name", "Logon name", "Manager", "Start date", "Last day", "Started by"];

    /// <summary>the value of a step that can be changed for one person</summary>
    public static readonly IReadOnlyDictionary<string, string> Settable = new Dictionary<string, string>
    {
        ["reports"] = "to",
        ["note"] = "text",
        ["move"] = "ou",
        ["ungroup"] = "keep",
        ["archive"] = "to",
    };

    /// <summary>an email that says what the job did, so there's no message to write</summary>
    public const string Finished = "done";
    public const string BadShare = @"Enter the archive share, such as \\FS01\Archive$.";
    public const int LongestValue = 4000;

    private const int MostFields = 20;
    private const int MostSteps = 30;
    private const int LongestLabel = 40;

    private static readonly string[] FieldKinds = ["text", "choice", "user", "ou", "date"];

    [GeneratedRegex(@"\{([^{}]{1,64})\}")]
    private static partial Regex Token();

    public static Kind Of(string key) => All.First(kind => kind.Key == key);

    public static bool Exists(string key) => All.Any(kind => kind.Key == key);

    /// <summary>makes the user it runs on</summary>
    public static bool Makes(IReadOnlyList<PersonStep> steps) => steps.Count > 0 && steps[0].Kind == "create";

    /// <summary>a password reset asks for a new one at the next sign-in unless it's turned off</summary>
    public static bool MustChange(PersonStep step) => step.Values.GetValueOrDefault("change") != "no";

    /// <summary>trimmed, and without what a field of that kind doesn't use</summary>
    public static List<PersonField> Clean(List<PersonField>? fields) =>
    [
        .. (fields ?? []).OfType<PersonField>().Select(field => new PersonField
        {
            Label = Words.Blank(field.Label) ?? "",
            Kind = field.Kind,
            Required = field.Required,
            Choices = field.Kind == "choice" ? [.. (field.Choices ?? []).Select(Words.Blank).OfType<string>()] : [],
        }),
    ];

    public static List<PersonStep> Clean(List<PersonStep>? steps) =>
    [
        .. (steps ?? []).OfType<PersonStep>().Select(step => new PersonStep
        {
            Kind = step.Kind,
            Values = Exists(step.Kind) ? CleanValues(Of(step.Kind), step.Values ?? []) : [],
        }),
    ];

    private static Dictionary<string, string> CleanValues(Kind kind, Dictionary<string, string> values) =>
        values.Where(value => kind.Values.Contains(value.Key) && !string.IsNullOrWhiteSpace(value.Value))
            .ToDictionary(value => value.Key, value => value.Value.Trim());

    /// <summary>why a job can't be saved like this, null when it's fine</summary>
    public static string? Problem(List<PersonField> fields, List<PersonStep> steps)
    {
        if (fields.Count > MostFields || steps.Count is 0 or > MostSteps)
        {
            return "A job has 1 to 30 steps and up to 20 fields.";
        }

        return FieldProblem(fields)
            ?? StepProblem(steps)
            ?? UnknownField(fields, steps)
            ?? steps.Select(MissingValue).FirstOrDefault(problem => problem is not null);
    }

    private static string? FieldProblem(List<PersonField> fields)
    {
        if (fields.Exists(field => field.Label.Length is 0 or > LongestLabel || field.Label.AsSpan().ContainsAny('{', '}')))
        {
            return "Each field needs a name of up to 40 characters, without { or }.";
        }

        if (fields.DistinctBy(field => field.Label, StringComparer.OrdinalIgnoreCase).Count() < fields.Count)
        {
            return "Each field needs its own name.";
        }

        if (fields.Find(field => !FieldKinds.Contains(field.Kind)) is { } odd)
        {
            return $"{odd.Label} is not a kind of field that can be asked for.";
        }

        var empty = fields.Find(field => field.Kind == "choice" && field.Choices.Count == 0);
        return empty is null ? null : $"Give {empty.Label} at least one choice.";
    }

    private static string? StepProblem(List<PersonStep> steps)
    {
        if (steps.Find(step => !Exists(step.Kind)) is { } unknown)
        {
            return $"{unknown.Kind} is not a step that can be run.";
        }

        if (steps.Skip(1).Any(step => step.Kind == "create"))
        {
            return "Create user can only be the first step.";
        }

        var isTooLong = steps.Exists(step => step.Values.Values.Any(value => value.Length > LongestValue));
        return isTooLong ? "A step's value can be up to 4,000 characters." : null;
    }

    private static string? UnknownField(List<PersonField> fields, List<PersonStep> steps)
    {
        var known = new HashSet<string>([.. fields.Select(field => field.Label), .. Known], StringComparer.OrdinalIgnoreCase);
        var unknown = steps.SelectMany(step => step.Values.Values).SelectMany(FieldsIn).FirstOrDefault(field => !known.Contains(field));
        return unknown is null ? null : $"{{{unknown}}} is not a field of this job.";
    }

    private static IEnumerable<string> FieldsIn(string text) => Token().Matches(text).Select(match => match.Groups[1].Value);

    private static string? MissingValue(PersonStep step)
    {
        bool IsEmpty(string key) => !step.Values.ContainsKey(key);

        switch (step.Kind)
        {
            case "create" when IsEmpty("name") || IsEmpty("logon"):
                return "Create user needs a name and a logon name.";
            case "expire" when IsEmpty("date"):
                return "Set account expiration needs a date.";
            case "home" when IsEmpty("path"):
                return "Create a home folder needs a path.";
            case "groups" when IsEmpty("groups"):
                return "Add to groups needs at least one group.";
            case "email" when IsEmpty("to"):
                return "Email a person needs someone to send it to.";
            case "email" when IsEmpty("subject") && step.Values.GetValueOrDefault("about") != Finished:
                return "Email a person needs a subject.";
            case "archive" when !IsEmpty("to") && !IsShare(step.Values["to"]):
                return BadShare;
            default:
                return null;
        }
    }

    public static bool IsShare(string path) => path.StartsWith(@"\\", StringComparison.Ordinal);
}
