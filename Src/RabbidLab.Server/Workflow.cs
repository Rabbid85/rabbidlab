namespace RabbidLab.Server;

/// <summary>a job the workflow runs, only its steps count, not its computers or schedule</summary>
public sealed class WorkflowStep
{
    public string Kind { get; set; } = Workflows.RunJob;
    public string? Job { get; set; }

    // old files only, WorkflowJobs turns these into jobs
    public string? Script { get; set; }
    public string? App { get; set; }
    public Dictionary<string, List<string>>? Set { get; set; }
}

/// <summary>jobs that run on a computer when something happens to it</summary>
public sealed class Workflow : IRunsOn
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public bool On { get; set; }

    /// <summary>what starts it</summary>
    public string When { get; set; } = Workflows.Approved;

    /// <summary>percent free on C, for low disk</summary>
    public int Below { get; set; } = 10;

    public List<string>? Groups { get; set; }
    public List<string>? Clients { get; set; }
    public string If { get; set; } = RunsOn.Always;
    public string? IfText { get; set; }

    public List<WorkflowStep> Steps { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
    public DateTime? LastRun { get; set; }
    public string? LastJobRun { get; set; }

    /// <summary>saved but not published, computers still run what's above</summary>
    public WorkflowDraft? Draft { get; set; }

    /// <summary>never published, so it doesn't run at all yet</summary>
    public bool Unpublished { get; set; }

    // old files only, from when it could have a schedule or a tier
    public List<int>? Days { get; set; }
    public string? Time { get; set; }
    public string? LastSlot { get; set; }
    public int? Tier { get; set; }
}

/// <summary>what the workflow turns into once it's published</summary>
public sealed class WorkflowDraft : IRunsOn
{
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public string When { get; set; } = Workflows.Approved;
    public int Below { get; set; } = 10;
    public List<string>? Groups { get; set; }
    public List<string>? Clients { get; set; }
    public string If { get; set; } = RunsOn.Always;
    public string? IfText { get; set; }
    public List<WorkflowStep> Steps { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }

    // old files only
    public List<int>? Days { get; set; }
    public string? Time { get; set; }
}

public sealed class WorkflowsFile
{
    public List<Workflow> Workflows { get; set; } = [];
}

/// <summary>what the page sends to add or change a workflow</summary>
public sealed record WorkflowForm
{
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string? About { get; init; }
    public bool On { get; init; }
    public string? When { get; init; }
    public int? Below { get; init; }
    public List<string>? Jobs { get; init; }

    /// <summary>every computer, Groups and Clients don't count then</summary>
    public bool All { get; init; }

    public List<string>? Groups { get; init; }
    public List<string>? Clients { get; init; }
    public string? If { get; init; }
    public string? IfText { get; init; }

    /// <summary>false keeps it a draft, anything else goes live right away</summary>
    public bool? Publish { get; init; }
}
