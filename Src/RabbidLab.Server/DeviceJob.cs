namespace RabbidLab.Server;

/// <summary>one script of a job, with the text it had when the job was made</summary>
public sealed class JobStep
{
    public string Title { get; set; } = "";
    public string Language { get; set; } = DeviceScripts.PowerShell;
    public string Text { get; set; } = "";
    public int Minutes { get; set; } = DeviceScripts.UsualMinutes;

    /// <summary>keep going when it fails, clients before 1.1.568 stop anyway</summary>
    public bool GoOn { get; set; }

    public JobStep Copy() => (JobStep) MemberwiseClone();
}

/// <summary>how a step went, its output is in a file of its own</summary>
public sealed class StepOutcome
{
    public int? Exit { get; set; }
    public double Seconds { get; set; }
    public bool TimedOut { get; set; }
}

/// <summary>one computer of a job</summary>
public sealed class JobTarget
{
    public string Client { get; set; } = "";
    public string Computer { get; set; } = "";
    public string State { get; set; } = DeviceJobs.Waiting;
    public DateTime? Sent { get; set; }
    public DateTime? Finished { get; set; }
    public string? Problem { get; set; }
    public List<StepOutcome> Steps { get; set; } = [];

    /// <summary>goes in place of DeviceJobs.SecretMark, gone once the computer has it</summary>
    public string? Secret { get; set; }
}

/// <summary>something somebody ran on a few computers</summary>
public sealed class DeviceJob
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public string By { get; set; } = "";
    public string Kind { get; set; } = DeviceJobs.Script;
    public string Title { get; set; } = "";
    public string? Script { get; set; }
    public string? Workflow { get; set; }

    /// <summary>too late after this, whoever hasn't got it by then doesn't get it</summary>
    public DateTime Expires { get; set; }

    public List<JobStep> Steps { get; set; } = [];
    public List<JobTarget> Targets { get; set; } = [];

    /// <summary>who marked it as resolved</summary>
    public string? Resolved { get; set; }

    /// <summary>who ran it again</summary>
    public string? Retried { get; set; }
}

/// <summary>what to queue. Life is how long it waits for a computer that's off</summary>
public sealed record NewDeviceJob(string By, string Kind, string Title, IReadOnlyList<JobStep> Steps, TimeSpan Life)
{
    public string? Script { get; init; }
    public string? Workflow { get; init; }

    /// <summary>by client id</summary>
    public IReadOnlyDictionary<string, string>? Secrets { get; init; }
}

/// <summary>what a client gets</summary>
public sealed record TakenJob(string Id, IReadOnlyList<JobStep> Steps);

/// <summary>what a client sends back</summary>
public sealed record JobReport(string? Id, bool Refused = false, string? Problem = null, List<StepReport>? Steps = null);

public sealed record StepReport(int? Exit = null, string? Output = null, double Seconds = 0, bool TimedOut = false);
