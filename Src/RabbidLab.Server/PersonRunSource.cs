namespace RabbidLab.Server;

/// <summary>what to run on whom. Days are the days of its jobs, in order</summary>
public sealed record PersonRunForm(
    string? Flow,
    string? Job,
    List<string>? Users,
    Dictionary<string, string>? Values,
    string? When,
    List<int>? Days,
    List<StepChange>? Changes);

/// <summary>the workflow or job they picked, the way it is right now</summary>
public sealed record PersonRunSource(string Flow, string Name, string When, List<PersonField> Fields, List<PlanStage> Stages)
{
    public static PersonRunSource Of(PersonJobs store, string? flowId, string? jobId) =>
        string.IsNullOrEmpty(flowId) ? OfJob(store, jobId) : OfFlow(store, flowId);

    private static PersonRunSource OfJob(PersonJobs store, string? id)
    {
        var job = store.Job(id) ?? throw new ToolProblem("That job no longer exists.", StatusCodes.Status404NotFound);
        var when = PersonSteps.Makes(job.Steps) ? PersonJobs.First : PersonJobs.Hand;
        return new PersonRunSource("", job.Name, when, job.Fields, [Stage(job, 1, 0)]);
    }

    private static PersonRunSource OfFlow(PersonJobs store, string id)
    {
        var flow = store.Flow(id) ?? throw new ToolProblem("The workflow no longer exists.", StatusCodes.Status404NotFound);
        if (!flow.On)
        {
            throw new ToolProblem($"{flow.Name} is disabled. Enable it to run it.");
        }

        var all = store.Jobs();
        var jobs = flow.Jobs
            .Select(flowJob => all.Find(job => job.Id == flowJob.Job) ?? throw new ToolProblem($"A job of {flow.Name} no longer exists."))
            .ToList();
        var stages = jobs.Select((job, index) => Stage(job, index + 1, flow.Jobs[index].Days));
        return new PersonRunSource(flow.Id, flow.Name, flow.When, FieldsOf(jobs), [.. stages]);
    }

    // two jobs that ask for the same thing only get asked once
    private static List<PersonField> FieldsOf(List<PersonJob> jobs) =>
    [
        .. jobs.SelectMany(job => job.Fields).GroupBy(field => field.Label, StringComparer.OrdinalIgnoreCase).Select(same => new PersonField
        {
            Label = same.First().Label,
            Kind = same.First().Kind,
            Choices = same.First().Choices,
            Required = same.Any(field => field.Required),
        }),
    ];

    private static PlanStage Stage(PersonJob job, int number, int days) => new()
    {
        N = number,
        Days = days,
        Job = job.Id,
        Name = job.Name,
        Goon = job.Goon,
        Steps = [.. job.Steps.Select(step => new PlanStep { Kind = step.Kind, Values = step.Values })],
    };
}

/// <summary>reads what they filled in, and says what's wrong with it</summary>
public static class PersonRunForms
{
    private const int MostUsers = 50;

    public static List<string> Users(List<string>? typed)
    {
        var users = (typed ?? [])
            .Select(user => user?.Trim() ?? "")
            .Where(user => user.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return users.Count <= MostUsers ? users : throw new ToolProblem($"Select up to {MostUsers} users.");
    }

    /// <summary>an empty one stays in, or {Manager} would turn into their own manager</summary>
    public static Dictionary<string, string> Values(List<PersonField> fields, Dictionary<string, string>? typed)
    {
        var given = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (field, value) in typed ?? [])
        {
            given[field.Trim()] = (value ?? "").Trim();
        }

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            values[field.Label] = given.GetValueOrDefault(field.Label, "");
        }

        if (fields.Find(field => field.Required && values[field.Label].Length == 0) is { } empty)
        {
            throw new ToolProblem($"Enter {empty.Label}.");
        }

        if (fields.Find(field => !IsChoice(field, values[field.Label])) is { } odd)
        {
            throw new ToolProblem($"Pick one of the choices for {odd.Label}.");
        }
        return values;
    }

    private static bool IsChoice(PersonField field, string value) =>
        field.Kind != "choice" || value.Length == 0 || field.Choices.Contains(value);

    public static void SetDays(List<PlanStage> stages, List<int>? days, DateTime start, PlanTimes times)
    {
        for (var i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            if (stage.State == PersonPlans.Scheduled)
            {
                stage.Days = days is not null && i < days.Count ? Math.Clamp(days[i], 0, PersonJobs.MostDays) : stage.Days;
                var at = times.DaysAfter(start, stage.Days);

                // moved, so they get a new reminder the day before
                stage.Reminded = stage.Reminded && at == stage.At;
                stage.At = at;
            }

            if (i > 0 && stage.Days < stages[i - 1].Days)
            {
                throw new ToolProblem($"{stage.Name} must run after {stages[i - 1].Name}.");
            }
        }
    }

    public static void ChangeSteps(List<PlanStage> stages, List<StepChange>? changes)
    {
        foreach (var change in changes ?? [])
        {
            var stage = stages.ElementAtOrDefault(change.Stage);
            if (stage?.Steps.ElementAtOrDefault(change.Step) is not { } step)
            {
                throw new ToolProblem("The workflow was changed in the meantime. Open this again.", StatusCodes.Status409Conflict);
            }

            var isOpen = stage.State is PersonPlans.Scheduled or PersonPlans.Failed;
            if (isOpen && step.State is not (PersonPlans.Done or PersonPlans.Skipped))
            {
                ChangeStep(step, change);
            }
        }
    }

    private static void ChangeStep(PlanStep step, StepChange change)
    {
        // without that one there's no user for the rest
        step.Off = change.Off && step.Kind != "create";
        if (change.Value is not { } value || !PersonSteps.Settable.TryGetValue(step.Kind, out var key))
        {
            return;
        }

        if (value.Length > PersonSteps.LongestValue)
        {
            throw new ToolProblem("A value can be up to 4,000 characters.");
        }
        step.Values[key] = value.Trim();
    }

    /// <summary>what has to be there before any of it runs</summary>
    public static void CheckReady(List<PlanStage> stages)
    {
        var steps = stages.SelectMany(stage => stage.ActiveSteps).ToList();
        if (steps.Count == 0)
        {
            throw new ToolProblem("Select at least one step.");
        }

        if (steps.Exists(step => step.Kind == "move" && string.IsNullOrWhiteSpace(step.Values.GetValueOrDefault("ou"))))
        {
            throw new ToolProblem("Select the OU to move to.");
        }

        if (steps.Exists(step => step.Kind == "archive" && !PersonSteps.IsShare(step.Values.GetValueOrDefault("to", ""))))
        {
            throw new ToolProblem(PersonSteps.BadShare);
        }
    }
}
