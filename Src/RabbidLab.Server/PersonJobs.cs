using System.Security.Cryptography;
using System.Text.Json;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>A job for a person: what it asks for and its steps. Goon: a step that fails does not stop the ones after it.</summary>
public sealed class PersonJob
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public List<PersonField> Fields { get; set; } = [];
    public List<PersonStep> Steps { get; set; } = [];
    public bool Goon { get; set; }
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

/// <summary>A job of a workflow for people, and how many days after the start date or the last day it runs.</summary>
public sealed class PersonFlowJob
{
    public string Job { get; set; } = "";
    public int Days { get; set; }
}

/// <summary>A workflow for people: what starts it and its jobs, each on its day.</summary>
public sealed class PersonFlow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public bool On { get; set; } = true;

    /// <summary>first (a new user starts), last (a user is offboarded) or hand (someone runs it on a user).</summary>
    public string When { get; set; } = PersonJobs.Hand;
    public List<PersonFlowJob> Jobs { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

public sealed class PeopleFile
{
    public List<PersonJob> Jobs { get; set; } = [];
    public List<PersonFlow> Flows { get; set; } = [];
    public List<PersonPlan> Plans { get; set; } = [];

    /// <summary>The last OU and archive share used, which the next run starts from when the job leaves them open.</summary>
    public string? MoveTo { get; set; }
    public string? ArchiveTo { get; set; }
}

public sealed record PersonJobForm(string? Id, string? Name, string? About, List<PersonField>? Fields, List<PersonStep>? Steps, bool Goon = false);

public sealed record PersonFlowForm(string? Id, string? Name, string? About, bool On, string? When, List<PersonFlowJob>? Jobs);

/// <summary>The jobs and workflows for people (people.json). What runs or is scheduled for each person is in the same file (PersonPlans.cs).</summary>
public sealed class PersonJobs(DataFolder folder, TimeProvider clock)
{
    public const string First = "first";
    public const string Last = "last";
    public const string Hand = "hand";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public JsonFile<PeopleFile> File { get; } = folder.Json<PeopleFile>("people.json", Json);

    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, Json), Json)!;

    public static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private T Read<T>(Func<PeopleFile, T> read)
    {
        lock (File.Gate)
        {
            return Copy(read(File.Read()));
        }
    }

    public List<PersonJob> Jobs() => Read(f => f.Jobs);

    public List<PersonFlow> Flows() => Read(f => f.Flows);

    public PersonJob? Job(string? id) => Read(f => f.Jobs.FirstOrDefault(j => j.Id == id));

    public PersonFlow? Flow(string? id) => Read(f => f.Flows.FirstOrDefault(w => w.Id == id));

    /// <summary>The enabled workflows that run on a user someone picks, which an alert can start.</summary>
    public List<PersonFlow> ForAlerts() => [.. Flows().Where(w => w.On && w.When == Hand)];

    private (T?, string?) Change<T>(Func<PeopleFile, (T?, string?)> change) where T : class
    {
        lock (File.Gate)
        {
            var f = File.Read();
            var (done, why) = change(f);
            if (done is null)
            {
                return (null, why);
            }
            File.Save(f);
            return (Copy(done), null);
        }
    }

    public (PersonJob? Job, string? Problem) SaveJob(PersonJobForm form, string by, string? make = null)
    {
        if (Words.Blank(form.Name) is not { Length: <= 80 } name)
        {
            return (null, "Enter a name of up to 80 characters.");
        }
        var (fields, steps) = (form.Fields ?? [], form.Steps ?? []);
        if (PersonSteps.Bad(fields, steps) is { } bad)
        {
            return (null, bad);
        }
        return Change<PersonJob>(f =>
        {
            var old = f.Jobs.FirstOrDefault(j => j.Id == form.Id);
            if (old is null && form.Id is { Length: > 0 })
            {
                return (null, "That job no longer exists.");
            }
            var makes = PersonSteps.Makes(steps);
            if (old is not null && makes != PersonSteps.Makes(old.Steps) && f.Flows.FirstOrDefault(w => w.Jobs.Any(j => j.Job == old.Id)) is { } user)
            {
                return (null, makes ? $"The workflow {user.Name} runs this job on a user who already exists, so it cannot create one." : $"The workflow {user.Name} needs this job to create the user.");
            }
            var job = old ?? new PersonJob { Id = make ?? NewId() };
            (job.Name, job.About, job.Goon, job.By, job.Changed) = (name, Words.Blank(form.About), form.Goon, by, Now);
            job.Fields = [.. fields.Select(x => new PersonField { Label = x.Label.Trim(), Kind = x.Kind, Required = x.Required, Choices = x.Kind == "choice" ? [.. x.Choices.Select(c => c.Trim()).Where(c => c.Length > 0)] : [] })];
            job.Steps = [.. steps.Select(s => new PersonStep { Kind = s.Kind, Values = s.Values.Where(v => PersonSteps.Of(s.Kind).Values.Contains(v.Key) && !string.IsNullOrWhiteSpace(v.Value)).ToDictionary(v => v.Key, v => v.Value.Trim()) })];
            if (old is null)
            {
                f.Jobs.Add(job);
            }
            return (job, null);
        });
    }

    public (PersonJob? Job, string? Problem) DeleteJob(string id) => Change<PersonJob>(f =>
    {
        if (f.Jobs.FirstOrDefault(j => j.Id == id) is not { } job)
        {
            return (null, "That job no longer exists.");
        }
        if (f.Flows.FirstOrDefault(w => w.Jobs.Any(j => j.Job == id)) is { } user)
        {
            return (null, $"The workflow {user.Name} runs the job {job.Name}. Remove the job from the workflow first.");
        }
        f.Jobs.Remove(job);
        return (job, null);
    });

    public (PersonFlow? Flow, string? Problem) SaveFlow(PersonFlowForm form, string by, string? make = null) => Change<PersonFlow>(f =>
    {
        if (Words.Blank(form.Name) is not { Length: <= 80 } name)
        {
            return (null, "Enter a name of up to 80 characters.");
        }
        var jobs = (form.Jobs ?? []).OrderBy(j => j.Days).ToList(); // the order given, within a day
        if (jobs.Count is 0 or > 20)
        {
            return (null, "Add 1 to 20 jobs.");
        }
        if (jobs.Any(j => j.Days is < 0 or > 365))
        {
            return (null, "A job can run up to 365 days later.");
        }
        var found = jobs.Select(j => f.Jobs.FirstOrDefault(x => x.Id == j.Job)).ToList();
        if (found.Contains(null))
        {
            return (null, "One of its jobs no longer exists. Remove it from the workflow.");
        }
        if (form.When is not (First or Last or Hand))
        {
            return (null, "Select what starts the workflow.");
        }
        var makes = PersonSteps.Makes(found[0]!.Steps);
        if (found.Skip(1).FirstOrDefault(j => PersonSteps.Makes(j!.Steps)) is { } later)
        {
            return (null, $"{later.Name} creates the user, so it can only be the first job.");
        }
        if (makes != (form.When == First))
        {
            return (null, makes ? $"{found[0]!.Name} creates a user, so the workflow can only start when a new user starts." : "A workflow for a new user needs a first job that creates the user.");
        }
        var old = f.Flows.FirstOrDefault(w => w.Id == form.Id);
        if (old is null && form.Id is { Length: > 0 })
        {
            return (null, "The workflow no longer exists.");
        }
        var flow = old ?? new PersonFlow { Id = make ?? NewId() };
        (flow.Name, flow.About, flow.On, flow.When, flow.Jobs, flow.By, flow.Changed) = (name, Words.Blank(form.About), form.On, form.When, jobs, by, Now);
        if (old is null)
        {
            f.Flows.Add(flow);
        }
        return (flow, null);
    });

    public PersonFlow? TurnOn(string id, bool on) => Change<PersonFlow>(f =>
    {
        if (f.Flows.FirstOrDefault(w => w.Id == id) is not { } flow)
        {
            return (null, null);
        }
        flow.On = on;
        return (flow, null);
    }).Item1;

    public PersonFlow? DeleteFlow(string id) => Change<PersonFlow>(f =>
    {
        var flow = f.Flows.FirstOrDefault(w => w.Id == id);
        f.Flows.RemoveAll(w => w.Id == id);
        return (flow, null);
    }).Item1;
}
