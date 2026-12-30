using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>which computers a job runs on, or which can start a workflow</summary>
public interface IRunsOn
{
    // both null is every computer, both empty is none
    List<string>? Groups { get; set; }
    List<string>? Clients { get; set; }

    /// <summary>of those, only the ones this is true for</summary>
    string If { get; set; }

    string? IfText { get; set; }
}

/// <summary>the conditions a job can have</summary>
public static class RunsOn
{
    public const string Always = "always";
    public const string NameLike = "name"; // takes * and ?
    public const string WindowsHas = "windows";
    public const string WindowsHasNot = "notwindows";
    public const string NobodySignedIn = "nobody";
    public static readonly IReadOnlyList<string> Conditions = [Always, NameLike, WindowsHas, WindowsHasNot, NobodySignedIn];

    public const int MaxText = 100;

    /// <summary>true for a name or Windows edition, those stay the same, who's signed in doesn't</summary>
    public static bool Narrows(string? condition) => condition is NameLike or WindowsHas or WindowsHasNot;

    public static bool Everywhere(IRunsOn target) => target.Groups is null && target.Clients is null;

    public static bool Matches(IRunsOn target, Client client)
    {
        var text = target.IfText ?? "";
        switch (target.If)
        {
            case NameLike:
                return IsLike(client.Computer, text);
            case WindowsHas:
                return HasText(client.Os, text);
            case WindowsHasNot:
                return !HasText(client.Os, text);
            case NobodySignedIn:
                return string.IsNullOrWhiteSpace(client.User);
            default:
                return true;
        }
    }

    private static bool HasText(string? os, string text) => (os ?? "").Contains(text, StringComparison.OrdinalIgnoreCase);

    private static bool IsLike(string name, string pattern)
    {
        var regex = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
        return Regex.IsMatch(name, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    /// <summary>what's wrong with a condition, null when it's fine</summary>
    public static string? Problem(string? condition, string? text)
    {
        if (!Conditions.Contains(condition ?? Always))
        {
            return "Select which of the computers it runs on.";
        }

        if (!Narrows(condition) || text?.Trim().Length is > 0 and <= MaxText)
        {
            return null;
        }

        return condition == NameLike
            ? "Enter a computer name pattern, for example SHOP-* or *-LT."
            : "Enter text to match in the Windows edition, for example Server.";
    }

    /// <summary>the text to save, null for a condition that has none</summary>
    public static string? Kept(string? condition, string? text) => Narrows(condition) ? text!.Trim() : null;

    /// <summary>goes behind the computers, like "All computers named SHOP-*"</summary>
    public static string Words(IRunsOn target) => target.If switch
    {
        NameLike => $" named {target.IfText}",
        WindowsHas => $" with {target.IfText} in the OS name",
        WindowsHasNot => $" without {target.IfText} in the OS name",
        NobodySignedIn => " with no user signed in",
        _ => "",
    };
}
