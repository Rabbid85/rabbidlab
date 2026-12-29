namespace RabbidLab.Server;

/// <summary>how one step of a run went</summary>
public sealed class RunStep
{
    /// <summary>how many steps it became on the computers, a software group is several</summary>
    public int Parts { get; set; }

    public string Title { get; set; } = "";
    public string Kind { get; set; } = "";
    public string State { get; set; } = JobRunner.Waiting;
    public string? Note { get; set; }

    /// <summary>the Devices job it went out with</summary>
    public string? Device { get; set; }

    public DateTime? Started { get; set; }
    public DateTime? Finished { get; set; }

    public void End(string state, DateTime when, string? note)
    {
        State = state;
        Finished = when;
        Note = note;
    }
}

/// <summary>one run of a job, with its steps as they were when it started</summary>
public sealed class JobRun
{
    public string Id { get; set; } = "";
    public string Job { get; set; } = "";
    public string? Name { get; set; }
    public string By { get; set; } = "";
    public DateTime Started { get; set; }
    public DateTime? Finished { get; set; }
    public string State { get; set; } = JobRunner.Running;

    /// <summary>0 is the first go, higher is a retry</summary>
    public int Try { get; set; }

    /// <summary>the step it's on</summary>
    public int At { get; set; }

    public List<JobPart> Parts { get; set; } = [];
    public List<RunStep> Steps { get; set; } = [];

    /// <summary>computers still in the running for the next step</summary>
    public List<string> Clients { get; set; } = [];

    public List<string> FailedOn { get; set; } = [];
    public List<string> OffOn { get; set; } = [];

    /// <summary>keep going on a computer where a step failed</summary>
    public bool GoOn { get; set; }

    /// <summary>how many computers it started with</summary>
    public int Of { get; set; }

    public string? Problem { get; set; }

    /// <summary>when it gets another try by itself</summary>
    public DateTime? Again { get; set; }

    /// <summary>how often it ended this way that day, the history doesn't go back far enough to count</summary>
    public int Times { get; set; }

    public string? Resolved { get; set; }
    public string? Retried { get; set; }

    public IEnumerable<string> Everyone() => Clients.Union(FailedOn).Union(OffOn);
}
