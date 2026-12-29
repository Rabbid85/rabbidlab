namespace RabbidLab.Server;

/// <summary>device policies, in policies.json. Every group uses one, or its parent's when it has none</summary>
public sealed class DevicePolicies(DataFolder folder, TimeProvider clock, DeviceGroups groups)
{
    public const string WatchEnd = "end";
    public const string WatchReport = "report";
    public const string WatchOff = "off";
    public static readonly string[] WatchModes = [WatchEnd, WatchReport, WatchOff];
    public static readonly int[] OfflineTimes = [0, 5, 15, 30, 60];

    // what a role may do with a policy
    public const int None = 0;
    public const int View = 1;
    public const int Edit = 2;
    public const int Delete = 3;
    public static readonly IReadOnlyList<string> LevelNames = ["No access", "View", "View and edit", "View, edit and delete"];

    public const int Most = 40;
    public const int MostName = 40;
    public const int MostUnlock = 3650;

    public const string Gone = "That policy no longer exists.";

    // the groups computers end up in by themselves
    private static readonly string[] AutoGroups =
        [DeviceGroups.Servers, DeviceGroups.Controllers, DeviceGroups.Workstations, DeviceGroups.Laptops];

    private readonly JsonFile<PoliciesFile> file = folder.Json<PoliciesFile>("policies.json", JsonStyle.Indented);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public IReadOnlyList<DevicePolicy> All()
    {
        lock (file.Gate)
        {
            return [.. Read().Policies.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Select(p => p.Copy())];
        }
    }

    public DevicePolicy? Find(string? id)
    {
        lock (file.Gate)
        {
            return Read().Policies.Find(p => p.Id == id)?.Copy();
        }
    }

    /// <summary>group id to the policy it was given</summary>
    public IReadOnlyDictionary<string, string> Uses()
    {
        lock (file.Gate)
        {
            return new Dictionary<string, string>(Read().Uses);
        }
    }

    /// <summary>its own or its parent's. null for a top group that was given none</summary>
    public DevicePolicy? Of(string group)
    {
        lock (file.Gate)
        {
            return Of(Read(), group)?.Copy();
        }
    }

    /// <summary>no policy on its group, then it's the one from the group it would be in by itself</summary>
    public DevicePolicy For(Client client)
    {
        var group = groups.Of(client);
        lock (file.Gate)
        {
            var saved = Read();
            var policy = Of(saved, group) ?? Of(saved, DeviceGroups.Auto(client)) ?? saved.Policies[0];
            return policy.Copy();
        }
    }

    /// <summary>every policy a computer in the group could have</summary>
    public IReadOnlyList<DevicePolicy> Among(string group)
    {
        lock (file.Gate)
        {
            return Among(Read(), group);
        }
    }

    /// <summary>what giving a group this policy would change, groups inside it too</summary>
    public IReadOnlyList<PolicyEffect> Would(string group, string? policy)
    {
        lock (file.Gate)
        {
            var saved = Read();
            var next = new PoliciesFile { Policies = saved.Policies, Uses = new(saved.Uses) };
            if (policy is null)
            {
                next.Uses.Remove(group);
            }
            else
            {
                next.Uses[group] = policy;
            }

            return [.. groups.With(group)
                .Where(id => id == group || !saved.Uses.ContainsKey(id))
                .Select(id => new PolicyEffect(id, Among(saved, id), Among(next, id)))];
        }
    }

    /// <summary>the two starting policies, set like the settings from before there were policies</summary>
    public void Seed(DevicePolicy like)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            if (!saved.Seeded)
            {
                AddStartingPolicies(saved, like);
            }
        }
    }

    /// <summary>a copy of another one. An import brings its own id</summary>
    public (DevicePolicy? Policy, string? Problem) Create(string? name, string? from, string by, string? id = null)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (WhyNotName(saved, null, name) is { } problem)
            {
                return (null, problem);
            }

            if (saved.Policies.Count >= Most)
            {
                return (null, $"You can have up to {Most} device policies.");
            }

            if (saved.Policies.Find(p => p.Id == from) is not { } source)
            {
                return (null, "The policy to copy no longer exists.");
            }

            var policy = source.Copy();
            policy.Id = id ?? Ids.New();
            policy.Name = name!.Trim();
            policy.By = by;
            policy.Changed = Now;
            saved.Policies.Add(policy);
            file.Save(saved);
            return (policy.Copy(), null);
        }
    }

    /// <summary>change gets a copy to work on, and says why not when it can't</summary>
    public (DevicePolicy? Policy, string? Problem) Change(string id, Func<DevicePolicy, string?> change, string by)
    {
        lock (file.Gate)
        {
            var saved = Read();
            var index = saved.Policies.FindIndex(p => p.Id == id);
            if (index < 0)
            {
                return (null, Gone);
            }

            var next = saved.Policies[index].Copy();
            if (change(next) is { } problem)
            {
                return (null, problem);
            }

            if (next.Name != saved.Policies[index].Name && WhyNotName(saved, id, next.Name) is { } badName)
            {
                return (null, badName);
            }

            next.Name = next.Name.Trim();
            next.By = by;
            next.Changed = Now;
            saved.Policies[index] = next;
            file.Save(saved);
            return (next.Copy(), null);
        }
    }

    /// <summary>only when no group uses it</summary>
    public (DevicePolicy? Policy, string? Problem) Remove(string id)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Policies.Find(p => p.Id == id) is not { } policy)
            {
                return (null, Gone);
            }

            var usedBy = groups.All()
                .Where(g => saved.Uses.GetValueOrDefault(g.Id) == id)
                .Select(g => g.Name)
                .ToList();
            if (usedBy.Count > 0)
            {
                var those = usedBy.Count == 1 ? "that group" : "those groups";
                return (null, $"{policy.Name} is used by {string.Join(", ", usedBy)}. Give {those} another policy first.");
            }

            saved.Policies.Remove(policy);
            file.Save(saved);
            return (policy, null);
        }
    }

    /// <summary>null takes the group's own policy away. The answer is why not</summary>
    public string? Use(string group, string? policy)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (groups.Find(group) is not { } found)
            {
                return "That group no longer exists.";
            }

            if (policy is not null && saved.Policies.All(p => p.Id != policy))
            {
                return Gone;
            }

            if (policy is null && group is DeviceGroups.Servers or DeviceGroups.Workstations)
            {
                return $"{found.Name} always has a policy: a computer in a group that has none gets the one of the group it would be in by itself.";
            }

            if (policy is null)
            {
                saved.Uses.Remove(group);
            }
            else
            {
                saved.Uses[group] = policy;
            }
            file.Save(saved);
            return null;
        }
    }

    /// <summary>longest uninstall lock in use, in days. 0 is forever and wins</summary>
    public int LongestLock()
    {
        lock (file.Gate)
        {
            var saved = Read();
            var locks = saved.Policies.Where(p => saved.Uses.ContainsValue(p.Id)).Select(p => p.Unlock).ToList();
            return locks.Contains(0) ? 0 : locks.Max();
        }
    }

    public void ForgetGroup(string id)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Uses.Remove(id))
            {
                file.Save(saved);
            }
        }
    }

    public void ForgetWorkflow(string id)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Policies.Count(p => p.NoWorkflows.Remove(id)) > 0)
            {
                file.Save(saved);
            }
        }
    }

    public static string WatchWords(string mode) => mode switch
    {
        WatchReport => "Look for them, and only report",
        WatchOff => "Do not look for them",
        _ => "Look for them, and block the ones set to block",
    };

    public static string OfflineWords(int minutes) => minutes switch
    {
        0 => "No alert",
        60 => "After 1 hour",
        _ => $"After {minutes} minutes",
    };

    public static string PictureWords(string mode) => mode switch
    {
        "ask" => "Only if they tick it",
        "never" => "Never",
        _ => "Every screen",
    };

    public static string UnlockWords(int days) => days == 0 ? "Never released" : $"Released after {days} days offline";

    /// <summary>best level any of their roles has for a policy</summary>
    public static int Level(HttpContext context, string policy) =>
        context.RequestServices.GetRequiredService<Roles>().PolicyBest(Who.Of(context.User), policy);

    /// <summary>runs at start. Old installs had these as settings for the whole lab</summary>
    public static void FromSettings(IServiceProvider services)
    {
        var help = services.GetRequiredService<HelpRequests>().Read();
        var policies = services.GetRequiredService<DevicePolicies>();
        var clients = services.GetRequiredService<Clients>();
        var offline = services.GetRequiredService<Alerts>().Rule("seat.offline").Limit;
        policies.Seed(new DevicePolicy
        {
            Unlock = clients.UnlockAfterDays,
            Help = help.On,
            Pictures = HelpRequests.PictureModes.Contains(help.Pictures) ? help.Pictures : "all",
            Offline = offline > 0 && OfflineTimes.Contains(offline) ? offline : 15,
        });
        clients.UnlockAfterDays = policies.LongestLock();
    }

    // servers and workstations always have one, everything else falls back on them
    private PoliciesFile Read()
    {
        var saved = file.Read();
        if (!saved.Seeded)
        {
            AddStartingPolicies(saved, new DevicePolicy());
        }

        foreach (var group in new[] { DeviceGroups.Servers, DeviceGroups.Workstations })
        {
            var policy = saved.Uses.GetValueOrDefault(group);
            if (saved.Policies.All(p => p.Id != policy))
            {
                saved.Uses[group] = saved.Policies[0].Id;
            }
        }
        return saved;
    }

    private void AddStartingPolicies(PoliciesFile saved, DevicePolicy like)
    {
        AddStartingPolicy(saved, like, DeviceGroups.Servers, "Servers");
        AddStartingPolicy(saved, like, DeviceGroups.Workstations, "Workstations");
        saved.Seeded = true;
        file.Save(saved);
    }

    private void AddStartingPolicy(PoliciesFile saved, DevicePolicy like, string group, string name)
    {
        var policy = like.Copy();
        policy.Id = group;
        policy.Name = name;
        policy.By = Product.Title;
        policy.Changed = Now;
        saved.Policies.Add(policy);
        saved.Uses[group] = group;
    }

    private DevicePolicy? Of(PoliciesFile saved, string group)
    {
        foreach (var id in groups.Chain(group))
        {
            var used = saved.Uses.GetValueOrDefault(id);
            if (used is not null && saved.Policies.Find(p => p.Id == used) is { } policy)
            {
                return policy;
            }
        }
        return null;
    }

    private List<DevicePolicy> Among(PoliciesFile saved, string group)
    {
        if (Of(saved, group) is { } policy)
        {
            return [policy.Copy()];
        }

        return [.. AutoGroups
            .Select(id => Of(saved, id))
            .OfType<DevicePolicy>()
            .DistinctBy(p => p.Id)
            .Select(p => p.Copy())];
    }

    private static string? WhyNotName(PoliciesFile saved, string? id, string? name)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length is 0 or > MostName || trimmed.Any(char.IsControl))
        {
            return $"Enter a policy name of up to {MostName} characters.";
        }

        var isTaken = saved.Policies.Any(p => p.Id != id && string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        return isTaken ? $"A policy named {trimmed} already exists." : null;
    }
}
