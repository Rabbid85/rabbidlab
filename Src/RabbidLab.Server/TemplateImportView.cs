namespace RabbidLab.Server;

/// <summary>what the import page shows</summary>
public sealed class TemplateImportView(
    TemplateFiles files,
    TemplateAnswers answers,
    Images images,
    Channels channels,
    IDirectoryTools directory)
{
    /// <summary>everything in the file next to what is here, the questions that are still open, and how far it is</summary>
    public object Of(TemplateImport import)
    {
        Dictionary<string, (string State, string? Note)> states;
        List<string> problems;
        bool isRunning;
        lock (import.Gate)
        {
            states = new(import.States);
            problems = [.. import.Problems];
            isRunning = import.Running;
        }

        var compared = TemplateComparison.Of(import.Contents, files);
        return new
        {
            id = import.Id,
            name = import.Contents.Name,
            about = import.Contents.About,
            made = import.Contents.Made,
            running = isRunning,
            rows = TemplateItems.In(import.Contents).Select(item => Row(import, compared, item, states)).ToList(),
            problems,
            ad = directory.State() is { ReadOnly: false },
            asks = OpenQuestions(compared),
            images = images.All().Select(image => new { id = image.Id, name = image.Name }),
            channels = channels.Brief(),
        };
    }

    /// <summary>one thing as it is here and as it is in the file, line by line. null when it isn't in the file</summary>
    public object? Item(TemplateImport import, string key)
    {
        var compared = TemplateComparison.Of(import.Contents, files);
        if (!compared.Keys.TryGetValue(key, out var ours))
        {
            return null;
        }

        var here = compared.Now(ours);
        var next = compared.Next(ours);
        return new
        {
            here = here is null ? null : TemplateWords.Lines(compared.Here, here),
            file = TemplateWords.Lines(compared.File, next),
            hereText = (here as DeviceScript)?.Text,
            fileText = (next as DeviceScript)?.Text,
        };
    }

    private static object Row(
        TemplateImport import,
        TemplateComparison compared,
        TemplateItem item,
        Dictionary<string, (string State, string? Note)> states)
    {
        var key = compared.Keys[item.Key];
        var isHere = compared.Now(key) is not null;
        var note = compared.Difference(key);
        var state = note is null ? "same" : "diff";
        if (!isHere)
        {
            state = "new";
        }

        if (states.TryGetValue(item.Key, out var imported))
        {
            (state, note) = imported;
        }

        return new
        {
            key = item.Key,
            kind = TemplateItems.ShownKind(item.Key),
            name = item.Name,
            state,
            what = note,
            here = isHere,
            needs = TemplateItems.Needs(import.Contents, item.Value),
        };
    }

    // nobody has to answer about computers, a job without any says so once it's here
    private IEnumerable<object> OpenQuestions(TemplateComparison compared)
    {
        foreach (var question in compared.File.Asks.Where(question => question.Key != "computers"))
        {
            var open = question.For.FindAll(place => !answers.Has(compared, question.Key, place));
            if (open.Count > 0)
            {
                var needed = open.Where(place => TemplateQuestions.IsNeeded(compared.Next(place.Of), question.Key, place));
                yield return new
                {
                    key = question.Key,
                    label = TemplateQuestions.Labels[question.Key],
                    @for = KeysOf(open),
                    must = KeysOf(needed),
                };
            }
        }

        IEnumerable<string> KeysOf(IEnumerable<TemplatePlace> places) =>
            places.Select(place => compared.KeyInFile(place.Of)).Distinct();
    }
}
