namespace RabbidLab.Server;

/// <summary>Who is all, me, or roles with the ids in Roles</summary>
public sealed record LinkForm(
    string? Name,
    string? Url,
    string? Description,
    string? Address,
    string? Group,
    string? Icon,
    int? Place = null,
    string? IconFrom = null,
    LinkWatch? Watch = null,
    string? Who = null,
    List<string>? Roles = null,
    string? Catalog = null);

/// <summary>Type is the alert type, without one it keeps its own or gets the default</summary>
public sealed record LinkWatch(bool On, string? Type = null);

public sealed record WatchLinksForm(List<string>? Watch, List<string>? Unwatch, string? Type = null);

public sealed record LinkHideForm(string? Id, bool Hidden);

public sealed record LinkArrangeForm(string? Group, List<string>? Ids);

public sealed record LinkChecksForm(int? Every, int? DownAfter, bool? Describe = null);

/// <summary>who saves it. With an Owner it's only theirs, Testing allows Developer tools addresses</summary>
public sealed record LinkSaver(string Name, string? Owner = null, bool Testing = false);

/// <summary>the exported file. No ids in it, so the links are new wherever it's imported</summary>
public sealed record LinksExport(
    string? Kind,
    int? Version,
    DateTime? Exported,
    LinkChecksForm? Checks,
    List<string>? Groups,
    List<LinkForm>? Links)
{
    public const string Is = "rabbidlab-links";
}

/// <summary>Skipped were here already, Refused had something wrong with them</summary>
public sealed record LinksImported(int Links, int Groups, int Skipped, int Refused, bool Checks);
