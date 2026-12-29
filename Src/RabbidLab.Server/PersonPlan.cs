using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>a step for one person. State is empty until it runs, then done, skipped or failed</summary>
public sealed class PlanStep : PersonStep
{
    public bool Off { get; set; }
    public string State { get; set; } = "";
    public string Detail { get; set; } = "";
}

/// <summary>one job on its day. The steps are a copy, editing the job doesn't touch what's scheduled</summary>
public sealed class PlanStage
{
    public int N { get; set; }
    public int Days { get; set; }
    public DateTime At { get; set; }
    public string Job { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Goon { get; set; }
    public List<PlanStep> Steps { get; set; } = [];

    public string State { get; set; } = PersonPlans.Scheduled;
    public DateTime? Ran { get; set; }
    public string? RanBy { get; set; }

    /// <summary>why it failed when no step did</summary>
    public string? Problem { get; set; }

    /// <summary>who marked it as resolved</summary>
    public string? Resolved { get; set; }
    public bool Reminded { get; set; }

    /// <summary>it made the account</summary>
    public bool Created { get; set; }

    /// <summary>ids in the change journal, so a run can be undone in one go</summary>
    public List<string> Changes { get; set; } = [];

    [JsonIgnore]
    public PlanStep? Wrong => Steps.Find(step => step.State == PersonPlans.Failed);

    /// <summary>hasn't run, or failed and nobody dealt with it</summary>
    [JsonIgnore]
    public bool IsWaiting => State == PersonPlans.Scheduled || (State == PersonPlans.Failed && Resolved is null);

    [JsonIgnore]
    public IEnumerable<PlanStep> ActiveSteps => Steps.Where(step => !step.Off);

    /// <summary>what a run or a retry still has to do</summary>
    [JsonIgnore]
    public IEnumerable<PlanStep> StepsLeft => ActiveSteps.Where(step => step.State is not (PersonPlans.Done or PersonPlans.Skipped));
}

/// <summary>whoever scheduled it, their roles are checked again when it runs</summary>
public sealed class PlanWho
{
    public string Source { get; set; } = "";
    public string Username { get; set; } = "";
    public string? Domain { get; set; }
    public List<string> Groups { get; set; } = [];
    public string Name { get; set; } = "";

    public Who Who() => new(Source, Username, Domain, Groups);

    public static PlanWho Of(Who who, string name) => new()
    {
        Source = who.Source,
        Username = who.Username,
        Domain = who.Domain,
        Groups = [.. who.Groups],
        Name = name,
    };
}

/// <summary>a workflow or a job for one person</summary>
public sealed class PersonPlan
{
    public string Id { get; set; } = "";

    /// <summary>empty when it was a job by itself</summary>
    public string Flow { get; set; } = "";
    public string FlowName { get; set; } = "";
    public string When { get; set; } = PersonJobs.Hand;

    /// <summary>logon name, null until there is an account</summary>
    public string? User { get; set; }
    public string Name { get; set; } = "";
    public string? Dn { get; set; }
    public string? Sid { get; set; }
    public Dictionary<string, string> Values { get; set; } = [];

    /// <summary>the days of its jobs count from here</summary>
    public DateTime Day { get; set; }
    public PlanWho By { get; set; } = new();
    public DateTime Made { get; set; }

    /// <summary>where the home folder went, a later job deletes it there</summary>
    public string? Archived { get; set; }
    public List<PlanStage> Stages { get; set; } = [];

    [JsonIgnore]
    public bool Leaving => When == PersonJobs.Last;

    /// <summary>the logon name, or the full name when there's no account yet</summary>
    [JsonIgnore]
    public string UserOrName => User ?? Name;

    /// <summary>the job whose turn it is. One that failed holds the rest until somebody deals with it</summary>
    public PlanStage? Next() => Stages.Find(stage => stage.IsWaiting || stage.State == PersonPlans.Running);
}

/// <summary>leave a step out for this person, or give it its own value</summary>
public sealed record StepChange(int Stage, int Step, bool Off, string? Value);
