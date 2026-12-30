using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>gPLink is [LDAP://cn={GUID},cn=policies,...;flags] for each link, and link order 1 comes last in it</summary>
public static partial class GpoLinks
{
    public const int Disabled = 1;
    public const int Enforced = 2;

    /// <summary>Raw is how AD wrote it, links to other domains have to go back like that</summary>
    public sealed record Entry(string Raw, string? Gpo, int Flags);

    /// <summary>in link order, 1 first</summary>
    public static List<Entry> Parse(string? gPLink)
    {
        var links = new List<Entry>();
        foreach (Match item in Item().Matches(gPLink ?? ""))
        {
            var path = item.Groups[1].Value;
            var isNumber = int.TryParse(item.Groups[2].Value, CultureInfo.InvariantCulture, out var flags);
            links.Add(new Entry(path, FindGuid(path), isNumber ? flags : 0));
        }

        links.Reverse();
        return links;
    }

    /// <summary>takes them in link order</summary>
    public static string Build(IEnumerable<Entry> links)
    {
        var items = links.Reverse().Select(link => $"[{link.Raw};{link.Flags.ToString(CultureInfo.InvariantCulture)}]");
        var gPLink = string.Concat(items);

        // GPMC leaves a space too when the last link goes
        return gPLink.Length == 0 ? " " : gPLink;
    }

    public static string PathOf(string gpo, string baseDn) => $"LDAP://cn={gpo},cn=policies,cn=system,{baseDn}";

    /// <summary>the first {GUID} in it, in capitals</summary>
    public static string? FindGuid(string? text) =>
        Guid().Match(text ?? "") is { Success: true } match ? match.Value.ToUpperInvariant() : null;

    [GeneratedRegex(@"\[(LDAP://[^;\]]+);(\d+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex Item();

    [GeneratedRegex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}")]
    private static partial Regex Guid();
}
