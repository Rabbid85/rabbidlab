using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>The computers a job runs on, or that can start a workflow: groups with the groups inside them, computers added one by one, and of those only the ones that match If.
/// Groups and Clients both null means every computer.</summary>
public interface IRunsOn
{
    List<string>? Groups { get; }
    List<string>? Clients { get; }
    string If { get; }
    string? IfText { get; }
}

/// <summary>The conditions in IRunsOn.If.</summary>
public static class RunsOn
{
    public const string Always = "always";
    public const string NameLike = "name"; // * and ? are wildcards
    public const string WindowsHas = "windows";
    public const string WindowsHasNot = "notwindows";
    public const string NobodySignedIn = "nobody";
    public static readonly IReadOnlyList<string> Conditions = [Always, NameLike, WindowsHas, WindowsHasNot, NobodySignedIn];

    public const int MaxText = 100;

    /// <summary>Whether a condition says which computers by something that stays the same: the name or the Windows edition.</summary>
    public static bool Narrows(string? condition) => condition is NameLike or WindowsHas or WindowsHasNot;

    public static bool Everywhere(IRunsOn on) => on.Groups is null && on.Clients is null;

    public static bool Matches(IRunsOn on, Client c) => on.If switch
    {
        NameLike => Regex.IsMatch(c.Computer, "^" + Regex.Escape(on.IfText ?? "").Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)),
        WindowsHas => (c.Os ?? "").Contains(on.IfText ?? "", StringComparison.OrdinalIgnoreCase),
        WindowsHasNot => !(c.Os ?? "").Contains(on.IfText ?? "", StringComparison.OrdinalIgnoreCase),
        NobodySignedIn => string.IsNullOrWhiteSpace(c.User),
        _ => true,
    };

    /// <summary>Why a condition can't be saved, or null when it can.</summary>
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
        return condition == NameLike ? "Enter a computer name pattern, for example SHOP-* or *-LT." : "Enter text to match in the Windows edition, for example Server.";
    }

    /// <summary>The text a condition uses, as it is kept.</summary>
    public static string? Kept(string? condition, string? text) => Narrows(condition) ? text!.Trim() : null;

    /// <summary>A condition in words, after the computers: "All computers named SHOP-*".</summary>
    public static string Words(IRunsOn on) => on.If switch
    {
        NameLike => $" named {on.IfText}",
        WindowsHas => $" with {on.IfText} in the OS name",
        WindowsHasNot => $" without {on.IfText} in the OS name",
        NobodySignedIn => " with no user signed in",
        _ => "",
    };
}
