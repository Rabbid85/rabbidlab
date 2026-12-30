using System.Globalization;

namespace RabbidLab.Server;

public static class PlainText
{
    /// <summary>one clean line cut to fit, null when there's nothing left</summary>
    public static string? Line(string? text, int longest)
    {
        var line = string.Concat((text ?? "").Where(c => !char.IsControl(c))).Trim();
        if (line.Length == 0)
        {
            return null;
        }
        return line.Length > longest ? line[..longest] : line;
    }

    /// <summary>null when there's nothing in it</summary>
    public static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>the same but for capital letters</summary>
    public static bool IsSame(string? one, string? other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>a list from a form without its empty entries</summary>
    public static List<string> Filled(List<string>? texts) => [.. (texts ?? []).Where(text => !string.IsNullOrWhiteSpace(text))];

    public static string LowerFirst(string text) =>
        text.Length == 0 ? "" : char.ToLowerInvariant(text[0]) + text[1..];

    public static string UpperFirst(string text) =>
        text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>DEGRADED to Degraded, for what devices shout at us</summary>
    public static string Sentence(string text) => UpperFirst(text.ToLowerInvariant().Replace('_', ' '));

    /// <summary>1 sensor, 1,200 sensors</summary>
    public static string Count(int number, string one, string many) =>
        $"{number.ToString("N0", CultureInfo.InvariantCulture)} {(number == 1 ? one : many)}";

    /// <summary>a, b and c</summary>
    public static string Listed(IReadOnlyList<string> names) =>
        names.Count < 2 ? string.Concat(names) : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
}
