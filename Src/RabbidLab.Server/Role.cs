namespace RabbidLab.Server;

/// <summary>one assignment: a group, a person, a local account or everyone in AD</summary>
public sealed class Member
{
    public const string Group = "group";
    public const string Person = "user";
    public const string Local = "local";
    public const string Everyone = "everyone";

    public string Kind { get; set; } = "";

    /// <summary>group name or username, "ad" for everyone</summary>
    public string Name { get; set; } = "";

    /// <summary>a person's full name, when we know it</summary>
    public string? Display { get; set; }
    public DateTime Added { get; set; }
    public string? AddedBy { get; set; }

    /// <summary>the OUs it covers, by DN. None means the role's own, or everywhere</summary>
    public List<string> Scope { get; set; } = [];

    /// <summary>null is never</summary>
    public DateTime? Ends { get; set; }
    public string? Reason { get; set; }

    /// <summary>"the group Help Desk", or a person by name</summary>
    public static string Words(string? kind, string? name, string? display = null) => kind switch
    {
        Group => $"the group {name}",
        Local => $"the local account {name}",
        Everyone => "everyone in Active Directory",
        _ => display is { Length: > 0 } ? $"{display} ({name})" : name ?? "",
    };
}

/// <summary>tier 0 is Administrator alone, tier 1 manages the roles below it, tier 2 just uses the place</summary>
public sealed class Role
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string About { get; set; } = "";
    public string Color { get; set; } = "";
    public int Tier { get; set; } = 1;
    public List<string> Permissions { get; set; } = [];

    /// <summary>OUs for assignments with none of their own. Empty is everywhere the service account reaches</summary>
    public List<string> Scope { get; set; } = [];

    /// <summary>old setting, MFA is for everyone now. Kept so saved files stay whole</summary>
    public bool Mfa { get; set; }
    public List<Member> Members { get; set; } = [];

    /// <summary>level per group of computers. A group that isn't here follows its parent, or NewGroups</summary>
    public Dictionary<string, int> Levels { get; set; } = [];

    /// <summary>what a group made later starts with</summary>
    public int NewGroups { get; set; }

    /// <summary>level per device policy. One that isn't here has NewPolicies</summary>
    public Dictionary<string, int> Policies { get; set; } = [];

    /// <summary>what a policy made later starts with. From Edit up the role makes policies too</summary>
    public int NewPolicies { get; set; }

    /// <summary>level per script category, by name</summary>
    public Dictionary<string, int> ScriptCategories { get; set; } = [];

    /// <summary>level for every category that isn't in there</summary>
    public int ScriptDefault { get; set; }

    /// <summary>level per script that has its own (DeviceScript.Own). Not here is No access</summary>
    public Dictionary<string, int> ScriptOwn { get; set; } = [];

    /// <summary>its own lists, the same members</summary>
    public Role Copy() => new()
    {
        Id = Id,
        Name = Name,
        About = About,
        Color = Color,
        Tier = Tier,
        Permissions = [.. Permissions],
        Scope = [.. Scope],
        Mfa = Mfa,
        Members = [.. Members],
        Levels = new(Levels),
        NewGroups = NewGroups,
        Policies = new(Policies),
        NewPolicies = NewPolicies,
        ScriptCategories = new(ScriptCategories),
        ScriptDefault = ScriptDefault,
        ScriptOwn = new(ScriptOwn),
    };
}

/// <summary>someone who has signed in, and the groups they were in then</summary>
public sealed class Person
{
    public string Source { get; set; } = "";
    public string Username { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Domain { get; set; }
    public List<string> Groups { get; set; } = [];
    public DateTime LastSignIn { get; set; }
}

public sealed class RolesFile
{
    /// <summary>older files get what was split out since (Roles.Upgrade)</summary>
    public int Version { get; set; }
    public List<Role> Roles { get; set; } = [];
    public List<Person> People { get; set; } = [];
}
