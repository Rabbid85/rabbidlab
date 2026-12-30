using System.Text.RegularExpressions;

namespace RabbidLab.Shared;

/// <summary>which WMI queries may be run on a device: only reads, and only on that computer itself</summary>
public static class WmiAsk
{
    public const string DefaultSpace = @"root\cimv2";
    public const int MaxQuery = 4000;
    private const int LongestSpace = 200;

    // \\another-computer\root would go to that computer
    private static readonly Regex LocalSpace = new(@"^root(\\[A-Za-z0-9_]+)*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ReadQuery = new(
        @"^(select|associators\s+of|references\s+of)\s",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Space(string? text) => string.IsNullOrWhiteSpace(text) ? DefaultSpace : text!.Trim().Replace('/', '\\');

    /// <summary>why it can't be the namespace, null when it can</summary>
    public static string? BadSpace(string? text)
    {
        var space = Space(text);
        var isLocal = space.Length <= LongestSpace && LocalSpace.IsMatch(space);
        return isLocal ? null : @"Enter a local WMI namespace, such as root\cimv2.";
    }

    /// <summary>why it can't be run, null when it can</summary>
    public static string? BadQuery(string? text)
    {
        var query = text?.Trim() ?? "";
        if (query.Length == 0)
        {
            return "Enter a query, such as SELECT * FROM Win32_BIOS.";
        }

        if (query.Length > MaxQuery)
        {
            return $"Queries can be up to {MaxQuery} characters.";
        }

        return ReadQuery.IsMatch(query)
            ? null
            : "Only read queries are allowed. Start the query with SELECT, ASSOCIATORS OF or REFERENCES OF.";
    }
}
