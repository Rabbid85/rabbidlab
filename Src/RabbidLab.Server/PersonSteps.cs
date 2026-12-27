using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>A value a job for a person asks for each time it runs: its label, kind (text, choice, user, ou, date), whether it is required, and the options of a choice.</summary>
public sealed class PersonField
{
    public string Label { get; set; } = "";
    public string Kind { get; set; } = "text";
    public bool Required { get; set; }
    public List<string> Choices { get; set; } = [];
}

/// <summary>One step of a job for a person: its kind and what it is set to, with {Field} for a value asked for or known when it runs.</summary>
public class PersonStep
{
    public string Kind { get; set; } = "";
    public Dictionary<string, string> Values { get; set; } = [];
}

/// <summary>Everything a job can do for a person: the kinds of step, what they take, and how each reads as a sentence.</summary>
public static partial class PersonSteps
{
    /// <summary>A kind of step: its group in Add a step, the permission it takes, whether that takes Confirm it's you, and what it can be set to.</summary>
    public sealed record Kind(string Key, string Group, string Label, string Permission, bool Confirm, IReadOnlyList<string> Values);

    public static readonly IReadOnlyList<Kind> All =
    [
        new("create", "Account", "Create user", Permissions.AdCreate, true, ["name", "logon", "ou", "template"]),
        new("enable", "Account", "Enable the account", Permissions.AdEnable, false, []),
        new("disable", "Account", "Disable the account", Permissions.AdEnable, false, []),
        new("password", "Account", "Reset the password to a random value", Permissions.AdPassword, true, ["change"]),
        new("expire", "Account", "Set account expiration", Permissions.AdChange, false, ["date"]),
        new("delete", "Account", "Delete the account", Permissions.AdDelete, false, []),
        new("props", "Details", "Set properties", Permissions.AdChange, false, ["title", "department", "company", "office"]),
        new("manager", "Details", "Set the manager", Permissions.AdChange, false, ["manager"]),
        new("reports", "Details", "Clear the manager and reassign direct reports", Permissions.AdChange, false, ["to"]),
        new("contact", "Details", "Remove the phone number and office", Permissions.AdChange, false, []),
        new("hide", "Details", "Hide from address lists", Permissions.AdChange, false, []),
        new("note", "Details", "Add a note", Permissions.AdChange, false, ["text"]),
        new("move", "Details", "Move to another OU", Permissions.AdChange, false, ["ou"]),
        new("groups", "Groups", "Add to groups", Permissions.AdGroups, true, ["groups"]),
        new("ungroup", "Groups", "Remove from groups", Permissions.AdGroups, true, ["keep"]),
        new("home", "Files and computers", "Create a home folder", Permissions.AdChange, false, ["path", "drive"]),
        new("archive", "Files and computers", "Move the home folder to the archive share", Permissions.AdChange, false, ["to"]),
        new("purge", "Files and computers", "Delete the archived home folder", Permissions.AdChange, false, []),
        new("signout", "Files and computers", "Sign out of every computer", Permissions.SeatsActions, false, []),
        new("computers", "Files and computers", "Disable their computers", Permissions.AdEnable, false, []),
        new("email", "Email", "Email a person", Permissions.AdView, false, ["to", "about", "subject", "text"]),
    ];

    public static readonly string[] FieldKinds = ["text", "choice", "user", "ou", "date"];

    /// <summary>What can be in braces besides the job's own fields. Manager is the person's own, unless the job asks for one.</summary>
    public static readonly string[] Known = ["Name", "Logon name", "Manager", "Start date", "Last day", "Started by"];

    /// <summary>What can be set for one person when a job runs: the kind of step, and which of its values.</summary>
    public static readonly IReadOnlyDictionary<string, string> Settable = new Dictionary<string, string> { ["reports"] = "to", ["note"] = "text", ["move"] = "ou", ["ungroup"] = "keep", ["archive"] = "to" };

    public const string Finished = "done"; // an email's about: what the job did, instead of a message

    [GeneratedRegex(@"\{([^{}]{1,64})\}")]
    private static partial Regex Token();

    public static Kind Of(string key) => All.First(k => k.Key == key);

    public static bool Makes(IReadOnlyList<PersonStep> steps) => steps.FirstOrDefault()?.Kind == "create";

    /// <summary>Why a job with these fields and steps can't be saved, or null.</summary>
    public static string? Bad(List<PersonField> fields, List<PersonStep> steps)
    {
        if (fields.Count > 20 || steps.Count is 0 or > 30)
        {
            return "A job has 1 to 30 steps and up to 20 fields.";
        }
        if (fields.Any(f => Words.Blank(f.Label) is not { Length: <= 40 } || f.Label.Contains('{') || f.Label.Contains('}')))
        {
            return "Each field needs a name of up to 40 characters, without { or }.";
        }
        if (fields.GroupBy(f => f.Label.Trim(), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
        {
            return "Each field needs its own name.";
        }
        if (fields.FirstOrDefault(f => !FieldKinds.Contains(f.Kind)) is { } odd)
        {
            return $"{odd.Label} is not a kind of field that can be asked for.";
        }
        if (fields.FirstOrDefault(f => f.Kind == "choice" && f.Choices.All(string.IsNullOrWhiteSpace)) is { } empty)
        {
            return $"Give {empty.Label} at least one choice.";
        }
        if (steps.FirstOrDefault(s => All.All(k => k.Key != s.Kind)) is { } unknown)
        {
            return $"{unknown.Kind} is not a step that can be run.";
        }
        if (steps.Skip(1).Any(s => s.Kind == "create"))
        {
            return "Create user can only be the first step.";
        }
        if (steps.SelectMany(s => s.Values.Values).Any(v => (v ?? "").Length > 4000))
        {
            return "A step's value can be up to 4,000 characters.";
        }
        var known = new HashSet<string>([.. fields.Select(f => f.Label.Trim()), .. Known], StringComparer.OrdinalIgnoreCase);
        if (steps.SelectMany(s => s.Values.Values).SelectMany(v => Token().Matches(v ?? "").Select(m => m.Groups[1].Value)).FirstOrDefault(t => !known.Contains(t)) is { } missing)
        {
            return $"{{{missing}}} is not a field of this job.";
        }
        foreach (var s in steps)
        {
            bool Empty(string key) => Words.Blank(s.Values.GetValueOrDefault(key)) is null;
            var wrong = s.Kind switch
            {
                "create" when Empty("name") || Empty("logon") => "Create user needs a name and a logon name.",
                "expire" when Empty("date") => "Set account expiration needs a date.",
                "home" when Empty("path") => "Create a home folder needs a path.",
                "groups" when Empty("groups") => "Add to groups needs at least one group.",
                "email" when Empty("to") => "Email a person needs someone to send it to.",
                "email" when s.Values.GetValueOrDefault("about") != Finished && Empty("subject") => "Email a person needs a subject.",
                "archive" when !Empty("to") && !s.Values["to"].TrimStart().StartsWith(@"\\", StringComparison.Ordinal) => BadShare,
                _ => null,
            };
            if (wrong is not null)
            {
                return wrong;
            }
        }
        return null;
    }

    public const string BadShare = @"Enter the archive share, such as \\FS01\Archive$.";

    /// <summary>A step's value with each {Field} filled in.</summary>
    public static string Fill(string? text, IReadOnlyDictionary<string, string> values) => Token().Replace(text ?? "", m => values.GetValueOrDefault(m.Groups[1].Value, "")).Trim();

    /// <summary>Whether a value is a distinguished name, as an OU, a group or someone's manager is.</summary>
    public static bool IsDn(string text) => text.Contains('=') && text.Contains(',');

    /// <summary>A distinguished name as people read it, and anything else as it is.</summary>
    public static string Shown(string text) => IsDn(text) ? Ldap.Name(text) : text;

    public static string[] Lines(string? text) => (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>A step as a sentence: with its {Field} left in, or with the values one person has.</summary>
    public static string Sentence(PersonStep s, IReadOnlyDictionary<string, string>? given = null)
    {
        var shown = given?.ToDictionary(v => v.Key, v => Shown(v.Value), StringComparer.OrdinalIgnoreCase);
        string V(string key) => shown is null ? s.Values.GetValueOrDefault(key) ?? "" : Fill(s.Values.GetValueOrDefault(key), shown);
        string Names(string key) => string.Join(", ", Lines(V(key)).Select(Shown));
        return s.Kind switch
        {
            "create" => $"Create {V("name")} ({V("logon")}){(V("ou").Length > 0 ? $" in {Shown(V("ou"))}" : "")}{(V("template").Length > 0 ? $", copying {V("template")}" : "")}",
            "groups" => $"Add to {Names("groups")}",
            "ungroup" => V("keep").Length > 0 ? $"Remove from groups, keeping {Names("keep")}" : "Remove from every group except the primary group",
            "manager" => V("manager").Length > 0 ? $"Set the manager to {Shown(V("manager"))}" : "Clear the manager",
            "reports" => V("to").Length > 0 ? $"Clear the manager and move direct reports to {Shown(V("to"))}" : "Clear the manager",
            "props" => string.Join(", ", new[] { ("job title", "title"), ("department", "department"), ("company", "company"), ("office", "office") }.Where(p => V(p.Item2).Length > 0).Select(p => $"{p.Item1} to {V(p.Item2)}")) is { Length: > 0 } set ? $"Set {set}" : "Set properties",
            "move" => V("ou").Length > 0 ? $"Move to {Shown(V("ou"))}" : "Move to the OU selected when it runs",
            "password" => Changes(s) ? "Reset the password to a random value, changed at next sign-in" : "Reset the password to a random value",
            "expire" => $"Set the account to expire on {V("date")}",
            "note" => V("text").Length > 0 ? $"Add the note “{V("text")}”" : "Add the note entered when it runs",
            "home" => $"Create the home folder {V("path")}{(V("drive").Length > 0 ? $" as {V("drive")}" : "")}",
            "archive" => V("to").Length > 0 ? $"Move the home folder to {V("to")}" : "Move the home folder to the share entered when it runs",
            "delete" => "Delete the account. It can be restored from the Recycle Bin.",
            "email" => $"Email {(V("to").Length > 0 ? Shown(V("to")) : "the manager")} {(s.Values.GetValueOrDefault("about") == Finished ? "what was done" : $"“{V("subject")}”")}",
            _ => Of(s.Kind).Label,
        };
    }

    /// <summary>Whether a password reset has the user pick a new one at the next sign-in.</summary>
    public static bool Changes(PersonStep s) => s.Values.GetValueOrDefault("change") != "no";
}
