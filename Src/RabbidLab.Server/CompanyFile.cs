namespace RabbidLab.Server;

/// <summary>company.json</summary>
public sealed class CompanyFile
{
    /// <summary>signs people in, null while it's off</summary>
    public CompanySetup? Live { get; set; }

    /// <summary>being set up, Turn on makes it the live one</summary>
    public CompanySetup? Draft { get; set; }

    public CompanyTry? Tried { get; set; }

    /// <summary>Google's own id for an account, and who that is in AD</summary>
    public Dictionary<string, CompanyLink> Links { get; set; } = [];

    /// <summary>when everybody last signed in with it</summary>
    public Dictionary<string, DateTime> Used { get; set; } = [];

    /// <summary>who signs in with it, in lower case</summary>
    public HashSet<string> People { get; set; } = [];
}

/// <summary>an app in one Entra tenant, or an internal one for one Google Workspace domain</summary>
public sealed class CompanySetup
{
    public string Kind { get; set; } = "";
    public string? Tenant { get; set; }
    public string? Domain { get; set; }
    public string ClientId { get; set; } = "";

    /// <summary>encrypted</summary>
    public string Secret { get; set; } = "";

    /// <summary>where the company sends people back to</summary>
    public string Back { get; set; } = "";

    public DateTime At { get; set; }
    public string By { get; set; } = "";

    /// <summary>new with every save, so Try it only counts for what it tried</summary>
    public string Stamp { get; set; } = "";
}

/// <summary>how Try it went</summary>
public sealed class CompanyTry
{
    public string Stamp { get; set; } = "";
    public DateTime At { get; set; }
    public string By { get; set; } = "";
    public bool Ok { get; set; }
    public string? Email { get; set; }
    public string? Account { get; set; }

    /// <summary>done, skipped or unsaid, see CompanyClaims</summary>
    public string? Step { get; set; }

    public string? Problem { get; set; }
}

/// <summary>the AD account a Google account signs in as</summary>
public sealed class CompanyLink
{
    public string Username { get; set; } = "";
    public string? Email { get; set; }
}
