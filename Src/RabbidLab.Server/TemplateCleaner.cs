namespace RabbidLab.Server;

/// <summary>makes copies of things without anything of this company in them, and keeps the questions that leaves for the next one</summary>
public sealed class TemplateCleaner(DeviceGroups groups, Images images)
{
    private readonly Dictionary<string, List<TemplatePlace>> asked = [];

    public List<TemplateInstaller> Installers { get; } = [];

    /// <summary>what is asked for one thing, by its key</summary>
    public IReadOnlyList<string> QuestionsFor(string key) =>
        [.. TemplateQuestions.Labels.Keys.Where(question => asked.TryGetValue(question, out var places) && places.Exists(place => place.Of == key))];

    public List<TemplateQuestion> Questions() =>
    [
        .. TemplateQuestions.Labels
            .Where(label => asked.ContainsKey(label.Key))
            .Select(label => new TemplateQuestion(label.Key, label.Value, asked[label.Key])),
    ];

    public Job Clean(Job original)
    {
        var job = TemplateFiles.Copy(original);
        var key = $"job:{job.Id}";
        CleanComputers(key, job);
        job.By = null;
        job.Runs = 0;
        job.LastSlot = null;
        job.Skips = [];
        for (var number = 0; number < job.Steps.Count; number++)
        {
            if (job.Steps[number].Scan is { } scan)
            {
                scan.Targets = [];
                Ask("ranges", new TemplatePlace(key, number));
            }
        }

        return job;
    }

    public Workflow Clean(Workflow original)
    {
        var flow = TemplateFiles.Copy(original);
        CleanComputers($"flow:{flow.Id}", flow);
        flow.By = null;
        flow.LastRun = null;
        flow.LastJobRun = null;
        flow.Draft = null;
        return flow;
    }

    public PersonJob Clean(PersonJob original)
    {
        var job = TemplateFiles.Copy(original);
        job.By = null;
        var key = $"pjob:{job.Id}";
        foreach (var field in job.Fields.Where(field => field.Choices.Exists(TemplateQuestions.IsOurs)))
        {
            field.Choices.RemoveAll(TemplateQuestions.IsOurs);
            Ask("choices", new TemplatePlace(key, Name: field.Label));
        }

        for (var number = 0; number < job.Steps.Count; number++)
        {
            CleanValues(job.Steps[number], new TemplatePlace(key, number));
            AskForSettings(original.Steps[number], new TemplatePlace(key, number));
        }

        return job;
    }

    public DeviceApp Clean(DeviceApp original, bool withInstallers)
    {
        var app = TemplateFiles.Copy(original);
        app.By = null;
        app.Path = null;
        app.Files = null;
        var files = TemplateFiles.InstallersOf(original).ToList();
        foreach (var (part, path) in files)
        {
            var name = NameOf(path);
            Installers.Add(new TemplateInstaller(app.Id, part, name, withInstallers ? $"installers/{app.Id}/{part}/{name}" : null));
        }

        if (files.Count > 0)
        {
            Ask("share", new TemplatePlace($"app:{app.Id}"));
        }

        if (app.Detect is { Type: "script" } detect)
        {
            app.Detect = detect with { Value = NameOf(detect.Value) };
        }

        return app;
    }

    public Setup Clean(Setup original)
    {
        var setup = TemplateFiles.Copy(original);
        setup.By = null;
        if (!string.IsNullOrEmpty(setup.Image))
        {
            Ask("image", new TemplatePlace($"setup:{setup.Id}", Name: images.Find(setup.Image)?.Name));
            setup.Image = null;
        }

        return setup;
    }

    /// <summary>roles come as copies already, so this one is changed as it is</summary>
    public Role Clean(Role role)
    {
        role.Members = [];
        if (role.Scope.Count > 0)
        {
            // no OUs would mean every OU, so the import has to ask before it makes the role
            Ask("scope", new TemplatePlace($"role:{role.Id}"));
            role.Scope = [];
        }

        return role;
    }

    /// <summary>also a copy already</summary>
    public AlertType Clean(AlertType type)
    {
        if (type.To.Count > 0)
        {
            Ask("alerts", new TemplatePlace($"alert:{type.Id}"));
            type.To = [];
        }

        return type;
    }

    private static string NameOf(string path) => path[(path.LastIndexOf('\\') + 1)..];

    private void Ask(string question, TemplatePlace place)
    {
        if (!asked.TryGetValue(question, out var places))
        {
            places = [];
            asked[question] = places;
        }

        places.Add(place);
    }

    private void CleanComputers(string key, IRunsOn target)
    {
        // a name without * or ? is one computer
        var isOneName = target.If == RunsOn.NameLike && target.IfText is { } text && !text.Contains('*') && !text.Contains('?');
        if (isOneName || target.Clients is { Count: > 0 })
        {
            Ask("computers", new TemplatePlace(key));
        }

        if (isOneName)
        {
            target.IfText = null;
        }

        target.Clients = target.Clients is null ? null : [];
        target.Groups = target.Groups?.FindAll(id => groups.Find(id) is not null);
    }

    private void CleanValues(PersonStep step, TemplatePlace place)
    {
        foreach (var (value, text) in step.Values.ToList())
        {
            if (TemplateQuestions.ForValue(step.Kind, value) is not { } question)
            {
                continue;
            }

            var lines = PersonSteps.Lines(text);
            var fields = lines.Where(TemplateQuestions.IsField).ToList();
            if (fields.Count == lines.Length)
            {
                continue;
            }

            if (fields.Count > 0)
            {
                step.Values[value] = string.Join('\n', fields);
            }
            else
            {
                step.Values.Remove(value);
            }

            Ask(question, place with { Value = value });
        }
    }

    // left open, these steps use what's set under Settings, Active Directory
    private void AskForSettings(PersonStep original, TemplatePlace place)
    {
        if (original.Kind == "create")
        {
            Ask("member", place);
        }

        var setting = original.Kind switch
        {
            "create" when IsOpen("ou") => "newou",
            "move" when IsOpen("ou") => "leavers",
            "archive" when IsOpen("to") => "archive",
            _ => null,
        };
        if (setting is not null)
        {
            Ask(setting, place);
        }

        bool IsOpen(string value) => string.IsNullOrWhiteSpace(original.Values.GetValueOrDefault(value));
    }
}
