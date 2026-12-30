namespace RabbidLab.Server;

/// <summary>what this company filled in earlier, so importing a newer file doesn't ask again</summary>
public sealed class TemplateAnswers(
    Jobs jobs,
    PersonJobs people,
    DeviceApps apps,
    SetupStore setups,
    Roles roles,
    Alerts alerts,
    IDirectoryTools directory)
{
    // where windows puts new users as long as nobody picked an OU
    private const string DefaultPlace = "CN=Users,";

    public bool Has(TemplateComparison compared, string question, TemplatePlace place)
    {
        var id = TemplateItems.IdOf(place.Of);
        return question switch
        {
            "newou" or "member" or "leavers" or "archive" when place.Value is null => HasSetting(question),
            "ranges" => compared.Next(place.Of) is Job job && Ranges(job, place.Step ?? 0).Count > 0,
            "share" => apps.Find(id)?.Path is { Length: > 0 },
            "image" => setups.Find(id)?.Image is { Length: > 0 },
            "scope" => roles.Find(id)?.Scope.Count > 0,
            "alerts" => alerts.Type(id)?.To.Count > 0,
            "choices" => Choices(id, place.Name).Count > 0,
            _ => ForStep(compared, place).Count > 0,
        };
    }

    /// <summary>one value of a step, without {Manager} and the like because those come from the file</summary>
    public List<string> ForStep(TemplateComparison compared, TemplatePlace place)
    {
        if (place is not { Step: { } number, Value: { } value } || compared.Next(place.Of) is not PersonJob next)
        {
            return [];
        }

        if (people.Job(next.Id) is not { } here)
        {
            return [];
        }

        var step = SameStep(here.Steps, next.Steps, number, step => step.Kind);
        return [.. PersonSteps.Lines(step?.Values.GetValueOrDefault(value)).Where(line => !TemplateQuestions.IsField(line))];
    }

    /// <summary>the ranges a scan step of this job already has</summary>
    public List<ScanTarget> Ranges(Job next, int number) =>
        jobs.Find(next.Id) is { } here ? SameStep(here.Steps, next.Steps, number, step => step.Kind)?.Scan?.Targets ?? [] : [];

    /// <summary>the OUs and groups to choose from in a field of a job</summary>
    public List<string> Choices(string job, string? label) =>
        people.Job(job)?.Fields.Find(field => field.Label == label)?.Choices.FindAll(TemplateQuestions.IsOurs) ?? [];

    private bool HasSetting(string question) => directory.State() is { } ad && question switch
    {
        "newou" => !ad.NewUsers.StartsWith(DefaultPlace, StringComparison.OrdinalIgnoreCase),
        "member" => ad.NewUserGroups is { Count: > 0 },
        "leavers" => ad.LeaverOu.Length > 0,
        _ => ad.ArchiveShare.Length > 0,
    };

    // steps have no id. the second email in the file is the second email here
    private static T? SameStep<T>(List<T> here, List<T> file, int number, Func<T, string> kindOf) where T : class
    {
        var kind = kindOf(file[number]);
        var before = file.Take(number).Count(step => kindOf(step) == kind);
        return here.Where(step => kindOf(step) == kind).Skip(before).FirstOrDefault();
    }
}
