using System.IO.Compression;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>reads an exported file. it can come from anywhere, so nothing in it is taken for granted</summary>
public static class TemplateReader
{
    private const long MostText = 64L * 1024 * 1024;
    private const int MostThings = 3000;
    private const int BufferSize = 128 * 1024;
    private const string NotExported = "This is not a file that Company templates exported.";

    /// <summary>what's in it, or why it can't be imported</summary>
    public static async Task<(TemplateContents? Contents, string? Problem)> Read(string path, CancellationToken stop)
    {
        try
        {
            await using var zip = await ZipFile.OpenReadAsync(path, stop);
            if (zip.Entries.Count > MostThings || zip.GetEntry("setup.json") is not { Length: <= MostText } setup)
            {
                return (null, NotExported);
            }

            using var text = new MemoryStream();
            await Unpack(setup, text, MostText, stop);
            using var json = JsonDocument.Parse(text.ToArray());
            if (FormatOf(json.RootElement) is not { } format || HasNull(json.RootElement))
            {
                return (null, NotExported);
            }

            if (format > new TemplateContents().Format)
            {
                return (null, $"This file was exported by a newer version of {Product.Title}. Update this server, then import it.");
            }

            var contents = json.RootElement.Deserialize<TemplateContents>(TemplateFiles.Json)!;
            if (Problem(contents, zip) is { } problem)
            {
                return (null, problem);
            }

            contents.Asks = KnownQuestions(contents);
            Loosen(contents);
            return (contents, null);
        }
        catch (Exception problem) when (problem is InvalidDataException or JsonException or NotSupportedException)
        {
            return (null, NotExported);
        }
    }

    /// <summary>stops when there is more in it than it says, a small zip can hold a terabyte</summary>
    public static async Task Unpack(ZipArchiveEntry entry, Stream to, long most, CancellationToken stop)
    {
        await using var from = await entry.OpenAsync(stop);
        var buffer = new byte[BufferSize];
        var total = 0L;
        while (await from.ReadAsync(buffer, stop) is > 0 and var count)
        {
            total += count;
            if (total > most)
            {
                throw new InvalidDataException("An entry is larger than it says.");
            }

            await to.WriteAsync(buffer.AsMemory(0, count), stop);
        }
    }

    /// <summary>an export takes out the name when it's one computer. with nothing left it would run on all of them, so it gets none</summary>
    public static void Loosen(TemplateContents contents)
    {
        foreach (var target in contents.Jobs.Concat<IRunsOn>(contents.Workflows))
        {
            if (RunsOn.Narrows(target.If) && string.IsNullOrWhiteSpace(target.IfText))
            {
                target.If = RunsOn.Always;
                target.IfText = null;
                target.Groups = [];
                target.Clients = [];
            }
        }
    }

    private static int? FormatOf(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        return format.TryGetInt32(out var number) ? number : 0;
    }

    // an export never writes null
    private static bool HasNull(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.Null => true,
        JsonValueKind.Array => json.EnumerateArray().Any(HasNull),
        JsonValueKind.Object => json.EnumerateObject().Any(value => HasNull(value.Value)),
        _ => false,
    };

    private static string? Problem(TemplateContents contents, ZipArchive zip)
    {
        if (!HasGoodIds(contents) || !contents.Installers.TrueForAll(installer => IsGood(installer, contents, zip)))
        {
            return NotExported;
        }

        var isKnown = contents.PersonJobs.SelectMany(job => job.Steps).All(step => PersonSteps.All.Any(kind => kind.Key == step.Kind));
        return isKnown
            ? null
            : $"This file has a step that this version of {Product.Title} does not have. Update this server, then import it.";
    }

    private static bool HasGoodIds(TemplateContents contents)
    {
        var keys = TemplateItems.In(contents).ConvertAll(item => item.Key);
        if (keys.Count is 0 or > MostThings)
        {
            return false;
        }

        List<string> ids = [.. keys.Select(TemplateItems.IdOf), .. contents.Blocks.Select(block => block.Id)];
        return ids.Distinct().Count() == ids.Count
            && keys.TrueForAll(key => TemplateItems.IsId(TemplateItems.KindOf(key), TemplateItems.IdOf(key)))
            && contents.Blocks.TrueForAll(block => TemplateItems.IsId("block", block.Id));
    }

    private static bool IsGood(TemplateInstaller installer, TemplateContents contents, ZipArchive zip)
    {
        var isOfPackage = contents.Packages.Exists(app => app.Id == installer.Package) && installer.For is "path" or "files" or "detect";
        if (!isOfPackage || installer.Name is null || !Folders.IsName(installer.Name))
        {
            return false;
        }

        var entry = $"installers/{installer.Package}/{installer.For}/{installer.Name}";
        return installer.Entry is null || (installer.Entry == entry && zip.GetEntry(entry) is not null);
    }

    // without the ones a newer version asks, and the ones about something that isn't in the file
    private static List<TemplateQuestion> KnownQuestions(TemplateContents contents)
    {
        var items = TemplateItems.In(contents).ToDictionary(item => item.Key, item => item.Value);
        return
        [
            .. contents.Asks
                .Where(question => question is { Key: not null, For: not null } && TemplateQuestions.Labels.ContainsKey(question.Key))
                .Select(question => question with { For = question.For.FindAll(place => IsAbout(question.Key, place)) })
                .Where(question => question.For.Count > 0),
        ];

        bool IsAbout(string question, TemplatePlace place) =>
            place.Of is not null && items.TryGetValue(place.Of, out var item) && TemplateQuestions.Fits(item, question, place);
    }
}
