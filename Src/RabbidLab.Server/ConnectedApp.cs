namespace RabbidLab.Server;

/// <summary>an account in a connected app, as last read</summary>
public sealed class AppAccount
{
    /// <summary>the Pick of an account that's nobody, like a service account</summary>
    public const string NotAPerson = "-";

    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Login { get; set; } = "";
    public bool Active { get; set; } = true;
    public DateTime? LastSignIn { get; set; }

    /// <summary>the AD user someone matched it to by hand, null when it's matched by itself</summary>
    public string? Pick { get; set; }
}

/// <summary>a group or role in a connected app, Members are account ids</summary>
public sealed class AppGroup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "Group";
    public List<string> Members { get; set; } = [];
}

public sealed class AppLogLine
{
    public DateTime At { get; set; }
    public string By { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>done or failed</summary>
    public string Result { get; set; } = "done";
}

/// <summary>a connected app: how to reach it, how its accounts match AD users, and what was last read</summary>
public sealed class ConnectedApp
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public Dictionary<string, string> Settings { get; set; } = [];

    /// <summary>encrypted, and never sent to a browser</summary>
    public string? Secret { get; set; }

    /// <summary>email, username or hand</summary>
    public string Match { get; set; } = "email";

    /// <summary>whether we may make accounts there</summary>
    public bool Create { get; set; } = true;
    public bool Paused { get; set; }
    public DateTime? LastSync { get; set; }

    /// <summary>why the last sync failed, null when it worked</summary>
    public string? Problem { get; set; }
    public List<AppAccount> Accounts { get; set; } = [];
    public List<AppGroup> Groups { get; set; } = [];
    public List<AppLogLine> Log { get; set; } = [];
    public string By { get; set; } = "";
    public DateTime Made { get; set; }
}

public sealed class AccessTarget
{
    public string App { get; set; } = "";
    public string Group { get; set; } = "";
}

/// <summary>members of an AD group get these groups and roles in the apps</summary>
public sealed class AccessRule
{
    public const string Automatic = "auto";
    public const string AfterApproval = "hand";

    public string Id { get; set; } = "";

    /// <summary>the DN of the AD group</summary>
    public string Ad { get; set; } = "";
    public string AdName { get; set; } = "";
    public List<AccessTarget> To { get; set; } = [];
    public string Mode { get; set; } = Automatic;

    /// <summary>what was given by hand and may stay, as app|group|account</summary>
    public List<string> Keep { get; set; } = [];
    public string By { get; set; } = "";
    public DateTime Made { get; set; }

    public bool Gives(string app, string group) => To.Exists(target => target.App == app && target.Group == group);
}

/// <summary>connected-apps.json</summary>
public sealed class ConnectedAppsFile
{
    public List<ConnectedApp> Apps { get; set; } = [];
    public List<AccessRule> Rules { get; set; } = [];
}
