namespace RabbidLab.Server;

/// <summary>never change one that's in the list, other requests are reading it. Change a Copy</summary>
public sealed class Link
{
    /// <summary>for Icon, shows no icon at all. Without one it's the first letter</summary>
    public const string NoIcon = "none";

    /// <summary>for IconFrom</summary>
    public const string Uploaded = "own";

    /// <summary>for IconFrom, the site didn't answer so we still don't know</summary>
    public const string Unknown = "kept";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Description { get; set; }

    /// <summary>IP or host name, only for show</summary>
    public string? Address { get; set; }

    public string? Group { get; set; }

    /// <summary>a data: URL, the CSP allows nothing from other sites</summary>
    public string? Icon { get; set; }

    /// <summary>the path on the site it came from. Null in old files</summary>
    public string? IconFrom { get; set; }

    /// <summary>where someone dragged it in its group. The rest comes after, by name</summary>
    public int? Place { get; set; }

    public DateTime Added { get; set; }
    public string? AddedBy { get; set; }

    /// <summary>id of the sensor that watches it</summary>
    public string? Sensor { get; set; }

    /// <summary>up or down, made with Developer tools and gone after Expires</summary>
    public string? Test { get; set; }

    public DateTime? Expires { get; set; }

    /// <summary>role ids that see it, null for everyone</summary>
    public List<string>? Roles { get; set; }

    /// <summary>the only person who sees it, see UserKeys.PersonOf</summary>
    public string? Owner { get; set; }

    /// <summary>key of the admin portal it was added from</summary>
    public string? Catalog { get; set; }

    public Link Copy()
    {
        var copy = (Link) MemberwiseClone();
        copy.Roles = Roles is null ? null : [.. Roles];
        return copy;
    }
}

public sealed class LinksFile
{
    public List<Link> Links { get; set; } = [];

    /// <summary>in the order on the page, empty ones too</summary>
    public List<string> Groups { get; set; } = [];

    /// <summary>seconds</summary>
    public int CheckEvery { get; set; } = 60;

    /// <summary>seconds without an answer before it's down, 0 is the first failed check</summary>
    public int DownAfter { get; set; } = 30;

    /// <summary>write a description for products we know, see KnownSites</summary>
    public bool Describe { get; set; } = true;

    /// <summary>the links that were already here have theirs</summary>
    public bool Described { get; set; }

    /// <summary>link ids each person hid from their own page</summary>
    public Dictionary<string, List<string>> Hidden { get; set; } = [];
}

/// <summary>Week is the percentage it was up in 7 days, Alert is empty when its sensor sends none</summary>
public sealed record LinkState(
    bool Up,
    bool Down,
    int? Ms,
    int? Code,
    DateTime? Since,
    DateTime? At,
    string? Why = null,
    double? Week = null,
    LinkCert? Cert = null,
    string? Alert = null);

/// <summary>Next is the seconds until the page should ask again. Revision goes up when the links themselves changed</summary>
public sealed record LinkStates(
    Dictionary<string, LinkState> States,
    int Next,
    int Revision,
    DateTime? Checked = null,
    int Took = 0,
    DateTime? Due = null);

/// <summary>Changed has icon, description and IP in it. Problem is only there when nothing changed</summary>
public sealed record LinkRefreshed(Link Link, List<string> Changed, string? Problem);
