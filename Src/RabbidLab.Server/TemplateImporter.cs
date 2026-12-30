namespace RabbidLab.Server;

/// <summary>runs an import. one at a time, so two people can't make the same thing twice</summary>
public sealed class TemplateImporter(
    TemplateFiles files,
    TemplateSaver saver,
    InstallerShare share,
    ActivityLog log,
    ILogger<TemplateImporter> logger)
{
    private const int MostAnswers = 200;
    private const int LongestAnswer = 400;

    private readonly SemaphoreSlim oneAtATime = new(1, 1);

    /// <summary>starts with what was ticked and whatever that needs. gives back why it can't</summary>
    public string? Start(TemplateImport import, TemplateImportForm form, Who who, string? address)
    {
        var answers = (form.Answers ?? []).ToDictionary(answer => answer.Key, answer => Cleaned(answer.Value));
        if (answers.GetValueOrDefault("share") is [var root, ..] && share.FolderProblem(root) is { } problem)
        {
            return problem;
        }

        var compared = TemplateComparison.Of(import.Contents, files);
        var keys = KeysToImport(compared, form.Picks ?? []);
        if (keys.Count == 0)
        {
            return "Select at least one item to import.";
        }

        lock (import.Gate)
        {
            if (import.Running)
            {
                return "This file is already being imported.";
            }

            import.Running = true;
            import.Problems.Clear();
        }

        var run = new TemplateImportRun(import, compared, answers, import.By, who);
        _ = Task.Run(() => Run(run, keys, address));
        return null;
    }

    private static List<string> Cleaned(List<string>? answer) =>
    [
        .. (answer ?? [])
            .Select(line => line?.Trim() ?? "")
            .Where(line => line.Length is > 0 and <= LongestAnswer && !line.Any(char.IsControl))
            .Distinct()
            .Take(MostAnswers),
    ];

    // with what those need and isn't here yet, without what is the same here already
    private static HashSet<string> KeysToImport(TemplateComparison compared, List<string> picks)
    {
        HashSet<string> keys = [];
        Stack<string> left = new(picks.Select(pick => compared.Keys.GetValueOrDefault(pick)).OfType<string>());
        while (left.TryPop(out var key))
        {
            if (keys.Add(key))
            {
                foreach (var need in TemplateItems.Needs(compared.File, compared.Next(key)).Where(need => compared.Now(need) is null))
                {
                    left.Push(need);
                }
            }
        }

        keys.RemoveWhere(key => compared.Now(key) is not null && compared.Difference(key) is null);
        return keys;
    }

    private async Task Run(TemplateImportRun run, HashSet<string> keys, string? address)
    {
        List<string> imported = [];
        List<string> failed = [];
        await oneAtATime.WaitAsync();
        try
        {
            foreach (var item in TemplateItems.In(run.File).Where(item => keys.Contains(item.Key)))
            {
                SetState(run, item.Key, TemplateImport.Importing, null);
                var (problem, note) = await Save(run, item);
                if (problem is null)
                {
                    imported.Add(item.Name);
                    SetState(run, item.Key, TemplateImport.Imported, note);
                }
                else
                {
                    failed.Add($"{item.Name}: {problem}");
                    SetState(run, item.Key, TemplateImport.Failed, problem);
                }
            }

            var problems = await saver.SaveSettings(run, keys);
            lock (run.Import.Gate)
            {
                run.Import.Problems.AddRange(problems);
            }
        }
        catch (Exception problem)
        {
            logger.LogError(problem, "The import of {Template} stopped", run.Import.Contents.Name);
        }
        finally
        {
            oneAtATime.Release();
            lock (run.Import.Gate)
            {
                run.Import.Running = false;
            }
        }

        Record(run, imported, failed, address);
    }

    private async Task<(string? Problem, string? Note)> Save(TemplateImportRun run, TemplateItem item)
    {
        try
        {
            return await saver.Save(run, item.Key, item.Value);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return (problem.Message, null);
        }
        catch (Exception problem)
        {
            logger.LogError(problem, "Importing {Name} failed", item.Name);
            return ("It could not be saved. The server log says why.", null);
        }
    }

    private static void SetState(TemplateImportRun run, string key, string state, string? note)
    {
        lock (run.Import.Gate)
        {
            run.Import.States[run.Compared.KeyInFile(key)] = (state, note);
        }
    }

    private void Record(TemplateImportRun run, List<string> imported, List<string> failed, string? address)
    {
        List<string> details = [];
        var result = "ok";
        if (imported.Count > 0)
        {
            details.Add($"Imported {string.Join(", ", imported)}");
        }

        if (failed.Count > 0)
        {
            details.Add($"Not imported: {string.Join(" ", failed)}");
            result = imported.Count > 0 ? "warning" : "failed";
        }

        var title = $"Imported from the company template {run.Import.Contents.Name}";
        log.Record(run.By, address, "admin", "template.import", title, result, string.Join(". ", details));
    }
}
