using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>the text files inside a GPO</summary>
public static partial class GpoText
{
    /// <summary>changes keys in one [section] of GptTmpl.inf, adds whatever isn't there</summary>
    public static string SetInf(string text, string section, IReadOnlyDictionary<string, string> values)
    {
        var lineBreak = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var start = FindSection(lines, section);
        if (start < 0)
        {
            start = AddSection(lines, section);
        }

        var end = FindSectionEnd(lines, start);
        foreach (var (key, value) in values)
        {
            var line = $"{key} = {value}";
            var at = lines.FindIndex(start + 1, end - start - 1, existing => IsSame(existing.Split('=')[0], key));
            if (at >= 0)
            {
                lines[at] = line;
            }
            else
            {
                lines.Insert(end, line);
                end++;
            }
        }

        return string.Join(lineBreak, lines);
    }

    private static int FindSection(List<string> lines, string section) =>
        lines.FindIndex(line => IsSame(line, $"[{section}]"));

    // [Unicode] has to stay the first one
    private static int AddSection(List<string> lines, string section)
    {
        var unicode = FindSection(lines, "Unicode");
        var next = unicode < 0 ? 0 : lines.FindIndex(unicode + 1, IsHeading);
        var at = next < 0 ? lines.Count : next;
        lines.Insert(at, $"[{section}]");
        return at;
    }

    // blank lines at the end belong to whatever comes after
    private static int FindSectionEnd(List<string> lines, int start)
    {
        var next = lines.FindIndex(start + 1, IsHeading);
        var end = next < 0 ? lines.Count : next;
        while (end > start + 1 && lines[end - 1].Trim().Length == 0)
        {
            end--;
        }

        return end;
    }

    private static bool IsHeading(string line) => line.TrimStart().StartsWith('[');

    private static bool IsSame(string text, string other) => text.Trim().Equals(other, StringComparison.OrdinalIgnoreCase);

    /// <summary>computers only read a GPO again when this number went up</summary>
    public static (string Text, int Version) BumpGpt(string text, int adVersion)
    {
        var match = VersionLine().Match(text);
        var fileVersion = match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var next = Math.Max(fileVersion, adVersion) + 1;
        var line = $"Version={next.ToString(CultureInfo.InvariantCulture)}";
        var bumped = match.Success
            ? text[..match.Index] + line + text[(match.Index + match.Length)..]
            : $"{text.TrimEnd()}\r\n{line}\r\n";
        return (bumped, next);
    }

    /// <summary>gives the encoding back too, it has to be written the same way</summary>
    public static (string Text, Encoding Encoding) Decode(byte[] data) => data switch
    {
        [0xFF, 0xFE, ..] => (Encoding.Unicode.GetString(data, 2, data.Length - 2), Encoding.Unicode),
        [0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8.GetString(data, 3, data.Length - 3), new UTF8Encoding(true)),
        _ => (Encoding.Latin1.GetString(data), Encoding.Latin1),
    };

    public static byte[] Encode(string text, Encoding encoding) => [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];

    [GeneratedRegex(@"^Version=(\d+)", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex VersionLine();
}
