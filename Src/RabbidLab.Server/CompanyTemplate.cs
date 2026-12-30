namespace RabbidLab.Server;

/// <summary>what one kind of company gets. it only keeps what was picked, what that needs is worked out each time</summary>
public sealed class CompanyTemplate
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }

    /// <summary>keys, like job:5ab3</summary>
    public List<string> Picks { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

/// <summary>templates.json</summary>
public sealed class CompanyTemplatesFile
{
    public List<CompanyTemplate> Templates { get; set; } = [];
}

public sealed record CompanyTemplateForm(string? Id, string? Name, string? About, List<string>? Picks);
