namespace RabbidLab.Server;

/// <summary>an exported file next to what is here. everything in File has the id it has here</summary>
public sealed class TemplateComparison
{
    private readonly Dictionary<string, object> next;
    private readonly Dictionary<string, object> now;
    private readonly Dictionary<string, string> fileKeys;

    private TemplateComparison(TemplateContents file, TemplateContents here, IReadOnlyDictionary<string, string> keys)
    {
        File = file;
        Here = here;
        Keys = keys;
        next = TemplateItems.In(file).ToDictionary(item => item.Key, item => item.Value);
        now = TemplateItems.In(here).ToDictionary(item => item.Key, item => item.Value);
        fileKeys = keys.ToDictionary(key => key.Value, key => key.Key);
    }

    public TemplateContents File { get; }

    public TemplateContents Here { get; }

    /// <summary>the key something has in the file, and the one it has here</summary>
    public IReadOnlyDictionary<string, string> Keys { get; }

    public static TemplateComparison Of(TemplateContents contents, TemplateFiles files)
    {
        var things = files.Things();
        var keys = Matched(contents, things);
        Dictionary<string, string> ids = [];
        foreach (var (inFile, here) in keys)
        {
            ids[TemplateItems.IdOf(inFile)] = TemplateItems.IdOf(here);
        }

        var ours = files.ContentsOf(TemplateFiles.WithNeeds(keys.Values, things), withInstallers: false);
        // the ones in the file went through this when it was read
        TemplateReader.Loosen(ours);
        return new TemplateComparison(TemplateItems.WithIds(contents, ids), ours, keys);
    }

    /// <summary>the thing as it is in the file</summary>
    public object Next(string key) => next[key];

    /// <summary>the thing as it is here, null when it isn't</summary>
    public object? Now(string key) => now.GetValueOrDefault(key);

    public string KeyInFile(string key) => fileKeys[key];

    /// <summary>in one sentence, null when it's the same or not here at all</summary>
    public string? Difference(string key) =>
        Now(key) is { } current ? TemplateDifference.Between(Here, current, File, Next(key)) : null;

    /// <summary>the same thing has the same id, or was made here by hand with the same name</summary>
    private static Dictionary<string, string> Matched(TemplateContents contents, IReadOnlyList<TemplateThing> things)
    {
        var items = TemplateItems.In(contents);
        var here = things.Select(thing => thing.Key).ToHashSet();
        var taken = items.Select(item => item.Key).Where(here.Contains).ToHashSet();
        Dictionary<string, string> keys = [];
        foreach (var item in items)
        {
            keys[item.Key] = item.Key;
            if (!here.Contains(item.Key) && SameName(item) is { } found)
            {
                taken.Add(found.Key);
                keys[item.Key] = found.Key;
            }
        }

        return keys;

        TemplateThing? SameName(TemplateItem item)
        {
            var kind = TemplateItems.KindOf(item.Key);
            var name = item.Name.Trim();
            return things.FirstOrDefault(thing =>
                TemplateItems.KindOf(thing.Key) == kind
                && string.Equals(thing.Name, name, StringComparison.OrdinalIgnoreCase)
                && !taken.Contains(thing.Key));
        }
    }
}
