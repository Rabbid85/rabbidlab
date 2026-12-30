namespace RabbidLab.Server;

/// <summary>a new role, or what to change about one. What's left out stays as it is</summary>
public sealed record RoleForm
{
    public string? Name { get; init; }
    public string? About { get; init; }
    public string? Color { get; init; }

    /// <summary>the role a new one starts from</summary>
    public string? Copy { get; init; }
    public int? Tier { get; init; }
    public List<string>? Permissions { get; init; }
    public List<string>? Scope { get; init; }
    public Dictionary<string, int>? Levels { get; init; }
    public int? NewGroups { get; init; }
    public Dictionary<string, int>? Policies { get; init; }
    public int? NewPolicies { get; init; }
    public Dictionary<string, int>? ScriptCategories { get; init; }
    public int? ScriptDefault { get; init; }
    public Dictionary<string, int>? ScriptOwn { get; init; }

    public bool SetsGroups => Levels is not null || NewGroups is not null;
    public bool SetsPolicies => Policies is not null || NewPolicies is not null;
    public bool SetsScripts => ScriptCategories is not null || ScriptDefault is not null || ScriptOwn is not null;
}

/// <summary>who, and for giving or changing it: the OUs, until when and why</summary>
public sealed record MemberForm(
    string? Kind,
    string? Name,
    string? Display = null,
    List<string>? Scope = null,
    DateTime? Ends = null,
    string? Reason = null);

public sealed record AccountForm(string? Username, string? Password, List<string>? Roles);

public sealed record PasswordForm(string? Password);

/// <summary>everything a role can have a level for</summary>
public sealed record LevelTargets(
    IReadOnlyList<DeviceGroup> Groups,
    IReadOnlyList<DevicePolicy> Policies,
    IReadOnlyList<string> Categories,
    IReadOnlyList<DeviceScript> Scripts);
