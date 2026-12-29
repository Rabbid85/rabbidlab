namespace RabbidLab.Server;

/// <summary>what the computers in a group get: workflows, watched programs, help requests, the uninstall lock</summary>
public sealed class DevicePolicy
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>the unticked ones, so a new workflow runs until someone unticks it</summary>
    public List<string> NoWorkflows { get; set; } = [];

    /// <summary>end, report or off</summary>
    public string Watch { get; set; } = DevicePolicies.WatchEnd;

    /// <summary>minutes without a check-in before the alert, 0 is no alert</summary>
    public int Offline { get; set; } = 15;

    /// <summary>Ask IT for help shows in the client</summary>
    public bool Help { get; set; } = true;

    /// <summary>all, ask or never</summary>
    public string Pictures { get; set; } = "all";

    /// <summary>days offline before the uninstall lock lets go, 0 is never</summary>
    public int Unlock { get; set; } = 30;
    public string? By { get; set; }
    public DateTime? Changed { get; set; }

    public DevicePolicy Copy() => new()
    {
        Id = Id,
        Name = Name,
        NoWorkflows = [.. NoWorkflows],
        Watch = Watch,
        Offline = Offline,
        Help = Help,
        Pictures = Pictures,
        Unlock = Unlock,
        By = By,
        Changed = Changed,
    };
}

public sealed class PoliciesFile
{
    public List<DevicePolicy> Policies { get; set; } = [];

    /// <summary>group id to policy id. A group that isn't here uses its parent's</summary>
    public Dictionary<string, string> Uses { get; set; } = [];

    /// <summary>the two starting policies were made</summary>
    public bool Seeded { get; set; }
}

/// <summary>a group whose policy would change, with what its computers can have now and after</summary>
public sealed record PolicyEffect(string Group, IReadOnlyList<DevicePolicy> Before, IReadOnlyList<DevicePolicy> After);
