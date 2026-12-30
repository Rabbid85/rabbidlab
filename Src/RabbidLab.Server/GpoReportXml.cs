using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RabbidLab.Server;

/// <summary>every extension in a GPMC report has its own XML namespace, so this goes by the plain names</summary>
internal static partial class GpoReportXml
{
    private const int LongestValue = 400;

    /// <summary>follows the names down, null when one isn't there</summary>
    public static XElement? Child(this XElement? element, params ReadOnlySpan<string> path)
    {
        foreach (var name in path)
        {
            element = element.Children(name).FirstOrDefault();
        }

        return element;
    }

    public static IEnumerable<XElement> Children(this XElement? element, string name) =>
        element?.Elements().Where(child => child.Name.LocalName == name) ?? [];

    /// <summary>null when it's empty too</summary>
    public static string? ChildText(this XElement? element, params ReadOnlySpan<string> path) =>
        PlainText.Trimmed(element.Child(path)?.Value);

    public static int? ToNumber(string? text) => int.TryParse(text, CultureInfo.InvariantCulture, out var number) ? number : null;

    public static string EnabledText(string? value) => value switch
    {
        "true" => "Enabled",
        "false" => "Disabled",
        _ => value ?? "Set",
    };

    /// <summary>the ones with something in them, with commas</summary>
    public static string JoinValues(IEnumerable<XElement> elements, int most = int.MaxValue) =>
        string.Join(", ", elements.Select(element => element.Value.Trim()).Where(value => value.Length > 0).Take(most));

    public static string Shorten(string value) => value.Length > LongestValue ? value[..LongestValue] + "…" : value;

    /// <summary>MinimumPasswordLength is Minimum password length</summary>
    public static string SplitWords(string name)
    {
        var words = Capitals().Replace(name, " $1").Trim();
        return words.Length == 0 ? name : char.ToUpperInvariant(words[0]) + words[1..].ToLowerInvariant();
    }

    [GeneratedRegex("(?<=[a-z0-9])([A-Z])")]
    private static partial Regex Capitals();
}
