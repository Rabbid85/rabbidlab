using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;

namespace RabbidLab.Setup;

/// <summary>the headlines the update page shows, from RELEASE_NOTES in the console's own script</summary>
internal static class WhatsNew
{
    private const int MostShown = 4;

    // ['1.1.650', [ 'one note', 'another' ]],
    private static readonly Regex VersionBlock = new Regex(@"\['(\d+\.\d+\.\d+)', \[(.*?)\]\],", RegexOptions.Singleline);
    private static readonly Regex Note = new Regex(@"'((?:[^'\\]|\\.)*)'", RegexOptions.Singleline);

    /// <summary>empty when there is nothing newer to tell</summary>
    public static List<string> Since(string installed)
    {
        try
        {
            using var payload = Payload.Program();
            var script = payload?.Entries.FirstOrDefault(IsConsoleScript);
            if (script == null)
            {
                return new List<string>();
            }

            using var reader = new StreamReader(script.Open());
            return Parse(reader.ReadToEnd(), installed).Take(MostShown).ToList();
        }
        catch (Exception e) when (e is IOException || e is InvalidDataException)
        {
            return new List<string>();
        }
    }

    /// <summary>the first sentence of every note after the installed version, the newest first</summary>
    public static IEnumerable<string> Parse(string script, string installed)
    {
        var start = script.IndexOf("const RELEASE_NOTES = [", StringComparison.Ordinal);
        if (start < 0)
        {
            yield break;
        }

        Version.TryParse(installed ?? "", out var from);
        foreach (Match block in VersionBlock.Matches(script, start))
        {
            if (from != null && Version.Parse(block.Groups[1].Value) <= from)
            {
                yield break;
            }

            foreach (Match note in Note.Matches(block.Groups[2].Value))
            {
                yield return Headline(note.Groups[1].Value.Replace("\\'", "'"));
            }

            // nothing to compare with, so only the newest
            if (from == null)
            {
                yield break;
            }
        }
    }

    private static bool IsConsoleScript(ZipArchiveEntry entry) =>
        entry.FullName.Replace('\\', '/').EndsWith("wwwroot/Assets/console.js", StringComparison.OrdinalIgnoreCase);

    private static string Headline(string text)
    {
        var colon = text.IndexOf(": ", StringComparison.Ordinal);
        var end = text.IndexOf(". ", StringComparison.Ordinal);
        if (colon > 20 && (end < 0 || colon < end))
        {
            return text.Substring(0, colon) + ".";
        }

        return end > 0 ? text.Substring(0, end + 1) : text;
    }
}
