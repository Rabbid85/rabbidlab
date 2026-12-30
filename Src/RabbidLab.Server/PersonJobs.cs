using System.Text.Json;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>jobs and workflows for people. What runs on who is in the same file, PersonPlans does that part</summary>
public sealed class PersonJobs(DataFolder folder, TimeProvider clock)
{
    public const string First = "first";
    public const string Last = "last";
    public const string Hand = "hand";

    public const int MostDays = 365;
    private const int MostJobs = 20;
    private const int LongestName = 80;

    private const string NoName = "Enter a name of up to 80 characters.";
    private const string JobGone = "That job no longer exists.";
    private const string FlowGone = "The workflow no longer exists.";

    public JsonFile<PeopleFile> File { get; } = folder.Json<PeopleFile>("people.json", JsonStyle.Indented);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static T Copy<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, JsonStyle.Compact), JsonStyle.Compact)!;

    /// <summary>always a copy, the file itself stays in memory</summary>
    public T Read<T>(Func<PeopleFile, T> read)
    {
        lock (File.Gate)
        {
            return Copy(read(File.Read()));
        }
    }

    public List<PersonJob> Jobs() => Read(file => file.Jobs);

    public List<PersonFlow> Flows() => Read(file => file.Flows);

    public PersonJob? Job(string? id) => Read(file => file.Jobs.Find(job => job.Id == id));

    public PersonFlow? Flow(string? id) => Read(file => file.Flows.Find(flow => flow.Id == id));

    /// <summary>an alert can only start one that runs on a user who's already there</summary>
    public List<PersonFlow> ForAlerts() => [.. Flows().Where(flow => flow.On && flow.When == Hand)];

    public (PersonJob? Job, string? Problem) SaveJob(PersonJobForm form, string by, string? newId = null)
    {
        if (Words.Blank(form.Name) is not { Length: <= LongestName } name)
        {
            return (null, NoName);
        }

        var fields = PersonSteps.Clean(form.Fields);
        var steps = PersonSteps.Clean(form.Steps);
        if (PersonSteps.Problem(fields, steps) is { } problem)
        {
            return (null, problem);
        }

        return Save<PersonJob>(file =>
        {
            var job = file.Jobs.Find(job => job.Id == form.Id);
            if (job is null && !string.IsNullOrEmpty(form.Id))
            {
                return (null, JobGone);
            }

            if (job is not null && BreaksWorkflow(file, job, steps) is { } broken)
            {
                return (null, broken);
            }

            if (job is null)
            {
                job = new PersonJob { Id = newId ?? Ids.New() };
                file.Jobs.Add(job);
            }

            job.Name = name;
            job.About = Words.Blank(form.About);
            job.Fields = fields;
            job.Steps = steps;
            job.Goon = form.Goon;
            job.By = by;
            job.Changed = Now;
            return (job, null);
        });
    }

    public (PersonJob? Job, string? Problem) DeleteJob(string id) => Save<PersonJob>(file =>
    {
        if (file.Jobs.Find(job => job.Id == id) is not { } job)
        {
            return (null, JobGone);
        }

        if (WorkflowWith(file, id) is { } flow)
        {
            return (null, $"The workflow {flow.Name} runs the job {job.Name}. Remove the job from the workflow first.");
        }

        file.Jobs.Remove(job);
        return (job, null);
    });

    public (PersonFlow? Flow, string? Problem) SaveFlow(PersonFlowForm form, string by, string? newId = null)
    {
        if (Words.Blank(form.Name) is not { Length: <= LongestName } name)
        {
            return (null, NoName);
        }

        // the ones on the same day stay in the order they came in
        List<PersonFlowJob> jobs = [.. (form.Jobs ?? []).OfType<PersonFlowJob>().OrderBy(job => job.Days)];

        return Save<PersonFlow>(file =>
        {
            if (FlowProblem(file, form.When, jobs) is { } problem)
            {
                return (null, problem);
            }

            var flow = file.Flows.Find(flow => flow.Id == form.Id);
            if (flow is null && !string.IsNullOrEmpty(form.Id))
            {
                return (null, FlowGone);
            }

            if (flow is null)
            {
                flow = new PersonFlow { Id = newId ?? Ids.New() };
                file.Flows.Add(flow);
            }

            flow.Name = name;
            flow.About = Words.Blank(form.About);
            flow.On = form.On;
            flow.When = form.When!;
            flow.Jobs = jobs;
            flow.By = by;
            flow.Changed = Now;
            return (flow, null);
        });
    }

    public (PersonFlow? Flow, string? Problem) TurnOn(string id, bool on) => Save<PersonFlow>(file =>
    {
        if (file.Flows.Find(flow => flow.Id == id) is not { } flow)
        {
            return (null, FlowGone);
        }

        flow.On = on;
        return (flow, null);
    });

    public (PersonFlow? Flow, string? Problem) DeleteFlow(string id) => Save<PersonFlow>(file =>
    {
        if (file.Flows.Find(flow => flow.Id == id) is not { } flow)
        {
            return (null, FlowGone);
        }

        file.Flows.Remove(flow);
        return (flow, null);
    });

    // nothing is written when there's a problem
    private (T? Saved, string? Problem) Save<T>(Func<PeopleFile, (T? Saved, string? Problem)> change) where T : class
    {
        lock (File.Gate)
        {
            var file = File.Read();
            var (saved, problem) = change(file);
            if (saved is null)
            {
                return (null, problem);
            }

            File.Save(file);
            return (Copy(saved), null);
        }
    }

    private static PersonFlow? WorkflowWith(PeopleFile file, string jobId) =>
        file.Flows.Find(flow => flow.Jobs.Exists(job => job.Job == jobId));

    // a workflow for new users starts with the job that makes the user, and only that one
    private static string? BreaksWorkflow(PeopleFile file, PersonJob job, List<PersonStep> steps)
    {
        var makesUser = PersonSteps.Makes(steps);
        if (makesUser == PersonSteps.Makes(job.Steps) || WorkflowWith(file, job.Id) is not { } flow)
        {
            return null;
        }

        return makesUser
            ? $"The workflow {flow.Name} runs this job on a user who already exists, so it cannot create one."
            : $"The workflow {flow.Name} needs this job to create the user.";
    }

    private static string? FlowProblem(PeopleFile file, string? when, List<PersonFlowJob> flowJobs)
    {
        if (flowJobs.Count is 0 or > MostJobs)
        {
            return "Add 1 to 20 jobs.";
        }

        if (flowJobs.Exists(job => job.Days is < 0 or > MostDays))
        {
            return "A job can run up to 365 days later.";
        }

        var jobs = flowJobs.Select(flowJob => file.Jobs.Find(job => job.Id == flowJob.Job)).OfType<PersonJob>().ToList();
        if (jobs.Count < flowJobs.Count)
        {
            return "One of its jobs no longer exists. Remove it from the workflow.";
        }

        if (when is not (First or Last or Hand))
        {
            return "Select what starts the workflow.";
        }

        if (jobs.Skip(1).FirstOrDefault(job => PersonSteps.Makes(job.Steps)) is { } late)
        {
            return $"{late.Name} creates the user, so it can only be the first job.";
        }

        var makesUser = PersonSteps.Makes(jobs[0].Steps);
        if (makesUser && when != First)
        {
            return $"{jobs[0].Name} creates a user, so the workflow can only start when a new user starts.";
        }

        return !makesUser && when == First ? "A workflow for a new user needs a first job that creates the user." : null;
    }
}
