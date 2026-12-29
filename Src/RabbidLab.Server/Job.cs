namespace RabbidLab.Server;

/// <summary>one step of a job</summary>
public sealed class JobPart
{
    public string Kind { get; set; } = Jobs.RunScript;

    /// <summary>an id for a script, package, software group or setup, the text of a message, or when to restart</summary>
    public string? Pick { get; set; }

    public ScanStep? Scan { get; set; }

    /// <summary>the script's options, or how a reimage treats people and their files</summary>
    public Dictionary<string, List<string>>? Set { get; set; }

    // the lists are never changed in place, so sharing them is fine
    public JobPart Copy() => new()
    {
        Kind = Kind,
        Pick = Pick,
        Scan = Scan,
        Set = Set,
    };
}

/// <summary>steps that run in order, by hand, on a schedule or from a workflow</summary>
public sealed class Job : IRunsOn
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public bool On { get; set; } = true;
    public List<JobPart> Steps { get; set; } = [];

    // both null is every computer, both empty is none
    public List<string>? Groups { get; set; }
    public List<string>? Clients { get; set; }

    public string If { get; set; } = RunsOn.Always;
    public string? IfText { get; set; }

    /// <summary>old files only, a job had one group once</summary>
    public string? Group { get; set; }

    public string When { get; set; } = JobSchedule.Daily;
    public string At { get; set; } = "02:00";
    public string? Date { get; set; }

    /// <summary>0 is Sunday</summary>
    public int Day { get; set; }

    public string MonthDay { get; set; } = "1";

    public string Ends { get; set; } = JobSchedule.Never;
    public string? Until { get; set; }
    public int Times { get; set; } = 10;

    /// <summary>what to do when it's due and the last run is still going</summary>
    public string Busy { get; set; } = Jobs.Skip;

    public int Retry { get; set; }

    /// <summary>wait for computers that are off, or skip them</summary>
    public string Offline { get; set; } = Jobs.Wait;

    /// <summary>stop on a computer where a step failed, or keep going there</summary>
    public string Fails { get; set; } = Jobs.Stop;

    public bool Alert { get; set; } = true;

    public string? By { get; set; }
    public DateTime Made { get; set; }
    public DateTime Changed { get; set; }

    /// <summary>only counts the runs the schedule started</summary>
    public int Runs { get; set; }

    /// <summary>the due time it last ran for, so it can't run twice for the same one</summary>
    public string? LastSlot { get; set; }

    /// <summary>due times someone chose to skip</summary>
    public List<string> Skips { get; set; } = [];
}

public sealed class JobsFile
{
    public List<Job> Jobs { get; set; } = [];
}

/// <summary>what the page sends to add or change a job</summary>
public sealed record JobForm
{
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string? About { get; init; }
    public bool? On { get; init; }
    public List<JobPart>? Steps { get; init; }

    /// <summary>every computer, Groups and Clients don't count then</summary>
    public bool All { get; init; }

    public List<string>? Groups { get; init; }
    public List<string>? Clients { get; init; }
    public string? If { get; init; }
    public string? IfText { get; init; }

    public string? When { get; init; }
    public string? At { get; init; }
    public string? Date { get; init; }
    public int? Day { get; init; }
    public string? MonthDay { get; init; }
    public string? Ends { get; init; }
    public string? Until { get; init; }
    public int? Times { get; init; }

    public string? Busy { get; init; }
    public int? Retry { get; init; }
    public string? Offline { get; init; }
    public string? Fails { get; init; }
    public bool? Alert { get; init; }

    /// <summary>run it as soon as it's saved</summary>
    public bool Run { get; init; }

    /// <summary>how many computers it erases, typed in by hand</summary>
    public int? Count { get; init; }
}
