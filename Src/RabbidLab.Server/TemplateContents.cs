namespace RabbidLab.Server;

/// <summary>something a template can hold. Uses are the keys it doesn't work without, Asks what the next company fills in</summary>
public sealed record TemplateThing(
    string Key,
    string Kind,
    string Name,
    IReadOnlyList<string> Lines,
    IReadOnlyList<string> Uses,
    IReadOnlyList<string> Asks,
    string? By,
    DateTime? Changed);

/// <summary>where an answer goes: a thing, one step of a job, one value of that step, or a field called Name</summary>
public sealed record TemplatePlace(string Of, int? Step = null, string? Value = null, string? Name = null);

public sealed record TemplateQuestion(string Key, string Label, List<TemplatePlace> For);

/// <summary>a file of a package. For is path, files or detect, and Entry is null when the installers were left out</summary>
public sealed record TemplateInstaller(string Package, string For, string Name, string? Entry);

/// <summary>setup.json in an exported file. older servers read it too, so names in here never change</summary>
public sealed class TemplateContents
{
    public int Format { get; set; } = 1;
    public string Version { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public DateTime Made { get; set; }
    public List<Job> Jobs { get; set; } = [];
    public List<PersonJob> PersonJobs { get; set; } = [];
    public List<Workflow> Workflows { get; set; } = [];
    public List<PersonFlow> PersonWorkflows { get; set; } = [];
    public List<DeviceScript> Scripts { get; set; } = [];
    public List<DeviceApp> Packages { get; set; } = [];
    public List<SoftwareGroup> SoftwareGroups { get; set; } = [];
    public List<SetupBlock> Blocks { get; set; } = [];
    public List<Setup> Setups { get; set; } = [];
    public List<DevicePolicy> Policies { get; set; } = [];
    public List<DeviceGroup> Groups { get; set; } = [];

    /// <summary>which policy a group uses, by the id of the group</summary>
    public Dictionary<string, string> GroupPolicies { get; set; } = [];
    public List<Role> Roles { get; set; } = [];
    public List<AlertType> AlertTypes { get; set; } = [];
    public List<TemplateQuestion> Asks { get; set; } = [];
    public List<TemplateInstaller> Installers { get; set; } = [];
}
