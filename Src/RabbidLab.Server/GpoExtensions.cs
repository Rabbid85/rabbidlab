using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>gPCMachineExtensionNames, the list of what a GPO has settings for</summary>
public static partial class GpoExtensions
{
    // every editor is in this group too, and it goes first
    private const string AllEditors = "{00000000-0000-0000-0000-000000000000}";

    [GeneratedRegex(@"\[([^\]]*)\]")]
    private static partial Regex Group();

    [GeneratedRegex(@"\{[0-9A-Fa-f-]{36}\}")]
    private static partial Regex Id();

    /// <summary>[{extension}{editor}{editor}] each, sorted, Windows skips what isn't</summary>
    public static string Add(string? existing, IEnumerable<(string Extension, string Editor)> added)
    {
        var groups = new SortedDictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (Match group in Group().Matches(existing ?? ""))
        {
            var ids = Id().Matches(group.Groups[1].Value).Select(id => id.Value.ToUpperInvariant()).ToList();
            if (ids.Count > 0)
            {
                EditorsOf(groups, ids[0]).UnionWith(ids.Skip(1));
            }
        }

        foreach (var (extension, editor) in added)
        {
            EditorsOf(groups, extension.ToUpperInvariant()).Add(editor.ToUpperInvariant());
            EditorsOf(groups, AllEditors).Add(editor.ToUpperInvariant());
        }

        return string.Concat(groups.Select(group => $"[{group.Key}{string.Concat(group.Value)}]"));
    }

    private static SortedSet<string> EditorsOf(SortedDictionary<string, SortedSet<string>> groups, string extension)
    {
        if (!groups.TryGetValue(extension, out var editors))
        {
            editors = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            groups[extension] = editors;
        }

        return editors;
    }
}
