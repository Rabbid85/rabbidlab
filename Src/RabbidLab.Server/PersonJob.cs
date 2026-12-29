namespace RabbidLab.Server;

/// <summary>something a job asks for when it runs. Kind is text, choice, user, ou or date</summary>
public sealed class PersonField
{
    public string Label { get; set; } = "";
    public string Kind { get; set; } = "text";
    public bool Required { get; set; }
    public List<string> Choices { get; set; } = [];
}

/// <summary>values can have a {Field} in them, it's filled in when the job runs</summary>
public class PersonStep
{
    public string Kind { get; set; } = "";
    public Dictionary<string, string> Values { get; set; } = [];
}

/// <summary>a job for a person. Goon means keep going when a step fails</summary>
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

/// <summary>a job in a workflow, days counts from the start date or the last day</summary>
public sealed class PersonFlowJob
{
    public string Job { get; set; } = "";
    public int Days { get; set; }
}

public sealed class PersonFlow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public bool On { get; set; } = true;

    /// <summary>first for a new user, last for an offboarding, hand for everything else</summary>
    public string When { get; set; } = PersonJobs.Hand;
    public List<PersonFlowJob> Jobs { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

/// <summary>people.json</summary>
public sealed class PeopleFile
{
    public List<PersonJob> Jobs { get; set; } = [];
    public List<PersonFlow> Flows { get; set; } = [];
    public List<PersonPlan> Plans { get; set; } = [];

    /// <summary>the last ou and archive share somebody picked, the next run starts with them</summary>
    public string? MoveTo { get; set; }
    public string? ArchiveTo { get; set; }
}

public sealed record PersonJobForm(
    string? Id,
    string? Name,
    string? About,
    List<PersonField>? Fields,
    List<PersonStep>? Steps,
    bool Goon = false);

public sealed record PersonFlowForm(string? Id, string? Name, string? About, bool On, string? When, List<PersonFlowJob>? Jobs);
