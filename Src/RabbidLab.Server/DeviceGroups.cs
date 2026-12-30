namespace RabbidLab.Server;

/// <summary>every computer is in one, by itself or put there by hand. A role has a level in each</summary>
public sealed class DeviceGroup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>the group it's inside, one deep at most</summary>
    public string? Parent { get; set; }
    public string? By { get; set; }
    public DateTime? Made { get; set; }
}

public sealed class GroupsFile
{
    public List<DeviceGroup> Groups { get; set; } = [];
}

/// <summary>groups.json, and who may do what in each group. One role's permission never joins another role's level</summary>
public sealed class DeviceGroups(DataFolder folder, TimeProvider clock)
{
    public const string Servers = "servers";
    public const string Controllers = "dcs";
    public const string Workstations = "workstations";
    public const string Laptops = "laptops";

    /// <summary>tiers became groups, tier 1 computers went here</summary>
    public const string WasTierOne = "tier1";

    public const int None = 0;
    public const int View = 1;
    public const int Run = 2;
    public const int Change = 3;
    public const int Remove = 4;
    public const int MostGroups = 60;
    public const int MostName = 40;
    public const int MostReason = 120;

    public static readonly IReadOnlyList<string> LevelNames =
    [
        "No access",
        "View",
        "View and run",
        "View, run and change",
        "View, run, change and remove",
    ];

    // sorted once, not again for every computer in a list
    private sealed record Sorted(GroupsFile File, IReadOnlyList<DeviceGroup> Groups, Dictionary<string, IReadOnlyList<string>> Chains);

    private readonly JsonFile<GroupsFile> file = folder.Json<GroupsFile>("groups.json", JsonStyle.Indented);
    private Sorted? sorted;

    private static List<DeviceGroup> Starting() =>
    [
        new() { Id = Servers, Name = "Servers" },
        new() { Id = Controllers, Name = "Domain controllers", Parent = Servers },
        new() { Id = Workstations, Name = "Workstations" },
        new() { Id = Laptops, Name = "Laptops", Parent = Workstations },
    ];

    /// <summary>what puts a computer in it by itself, null when only people do</summary>
    public static string? Rule(string id) => id switch
    {
        Servers => "It runs Windows Server",
        Controllers => "It is a domain controller",
        Laptops => "It is a laptop or a tablet",
        Workstations => "It is any other computer",
        _ => null,
    };

    public static bool IsWindowsServer(Client client) => client.Os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>the group a computer gets by itself</summary>
    public static string Auto(Client client)
    {
        if (client.Dc)
        {
            return Controllers;
        }
        if (IsWindowsServer(client))
        {
            return Servers;
        }
        return client.Laptop ? Laptops : Workstations;
    }

    /// <summary>the level a permission needs in a computer's group</summary>
    public static int Needs(string permission) => permission switch
    {
        Permissions.SeatsRemove or Permissions.SeatsDecommission => Remove,
        Permissions.SeatsGroups or Permissions.SeatsFields or Permissions.SeatsFieldsSecret => Change,
        Permissions.SeatsView or Permissions.WindowsView => View,
        Permissions.SeatsNew or Permissions.SeatsApprove or Permissions.SeatsReject => View,
        _ => Run,
    };

    /// <summary>the permissions a group's level decides, the page greys out the ones that don't work there</summary>
    public static readonly IReadOnlyList<string> Working =
    [
        Permissions.SeatsView,
        Permissions.SeatsNew,
        Permissions.SeatsApprove,
        Permissions.SeatsReject,
        Permissions.WindowsView,
        Permissions.SeatsActions,
        Permissions.SeatsInstalls,
        Permissions.ScriptsRun,
        Permissions.ScriptsEdit,
        Permissions.Workflows,
        Permissions.SeatsWmi,
        Permissions.SeatsRemove,
        Permissions.SeatsDecommission,
        Permissions.SeatsFields,
        Permissions.SeatsFieldsSecret,
        Permissions.SeatsGroups,
        Permissions.WindowsCreate,
        Permissions.WindowsChange,
        Permissions.WindowsDelete,
        Permissions.Processes,
        Permissions.Services,
        Permissions.Shell,
        Permissions.Events,
        Permissions.Files,
        Permissions.Registry,
        Permissions.Drives,
        Permissions.Screen,
        Permissions.SeatsBlock,
    ];

    /// <summary>every group, each followed by the ones inside it. Don't change what you get, it's shared</summary>
    public IReadOnlyList<DeviceGroup> All() => Current().Groups;

    public DeviceGroup? Find(string? id) => id is null ? null : All().FirstOrDefault(g => g.Id == id);

    /// <summary>the group a computer is in</summary>
    public string Of(Client client)
    {
        // the group someone put it in can be gone by now
        return client.Group is { } group && Current().Chains.ContainsKey(group) ? group : Auto(client);
    }

    /// <summary>a group and the one it's inside, nearest first</summary>
    public IReadOnlyList<string> Chain(string id) => Current().Chains.GetValueOrDefault(id) ?? [id];

    public IReadOnlyList<string> Chain(Client client) => Chain(Of(client));

    /// <summary>a group and every group inside it</summary>
    public IReadOnlyList<string> With(string id) => [.. All().Where(g => g.Id == id || g.Parent == id).Select(g => g.Id)];

    /// <summary>is the computer in this group, or in one inside it</summary>
    public bool Holds(string id, Client client) => Chain(client).Contains(id);

    /// <summary>add a group, or rename the one with this id</summary>
    public (DeviceGroup? Group, string? Problem) Save(string? id, string? name, string? parent, string by, string? make = null)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length is 0 or > MostName || trimmed.Any(char.IsControl))
        {
            return (null, $"Enter a group name of up to {MostName} characters.");
        }

        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Groups.Any(g => g.Id != id && string.Equals(g.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A group named {trimmed} already exists.");
            }

            return string.IsNullOrEmpty(id) ? Add(saved, make ?? Ids.New(), trimmed, parent, by) : Rename(saved, id, trimmed);
        }
    }

    private (DeviceGroup? Group, string? Problem) Rename(GroupsFile saved, string id, string name)
    {
        if (saved.Groups.FirstOrDefault(g => g.Id == id) is not { } group)
        {
            return (null, "That group no longer exists.");
        }

        group.Name = name;
        Store(saved);
        return (group, null);
    }

    private (DeviceGroup? Group, string? Problem) Add(GroupsFile saved, string id, string name, string? parent, string by)
    {
        if (saved.Groups.Count >= MostGroups)
        {
            return (null, $"You can have up to {MostGroups} groups.");
        }

        var inside = string.IsNullOrEmpty(parent) ? null : saved.Groups.FirstOrDefault(g => g.Id == parent);
        if (!string.IsNullOrEmpty(parent) && inside is null)
        {
            return (null, "The group to put it inside no longer exists.");
        }
        if (inside?.Parent is not null)
        {
            return (null, $"{inside.Name} is inside another group, so a group cannot go inside it.");
        }

        var group = new DeviceGroup
        {
            Id = id,
            Name = name,
            Parent = inside?.Id,
            By = by,
            Made = clock.GetUtcNow().UtcDateTime,
        };
        saved.Groups.Add(group);
        Store(saved);
        return (group, null);
    }

    /// <summary>delete an empty group. held is how many computers are in it now</summary>
    public (DeviceGroup? Group, string? Problem) Delete(string id, int held)
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Groups.FirstOrDefault(g => g.Id == id) is not { } group)
            {
                return (null, "That group no longer exists.");
            }
            if (Rule(id) is not null)
            {
                return (null, $"Computers go into {group.Name} by themselves, so it cannot be deleted. It can be renamed.");
            }
            if (saved.Groups.Any(g => g.Parent == id))
            {
                return (null, $"{group.Name} has groups inside it. Delete those first.");
            }
            if (held > 0)
            {
                return (null, held == 1
                    ? $"{group.Name} holds 1 computer. Move it to another group first."
                    : $"{group.Name} holds {held} computers. Move them to another group first.");
            }

            saved.Groups.Remove(group);
            Store(saved);
            return (group, null);
        }
    }

    /// <summary>makes the Tier 1 group, only when old tier 1 computers need it</summary>
    public void KeepTierOne()
    {
        lock (file.Gate)
        {
            var saved = Read();
            if (saved.Groups.Any(g => g.Id == WasTierOne))
            {
                return;
            }

            saved.Groups.Add(new DeviceGroup
            {
                Id = WasTierOne,
                Name = "Tier 1",
                By = "Rabbid Lab",
                Made = clock.GetUtcNow().UtcDateTime,
            });
            Store(saved);
        }
    }

    private GroupsFile Read()
    {
        var saved = file.Read();
        foreach (var group in Starting().Where(g => saved.Groups.All(x => x.Id != g.Id)))
        {
            saved.Groups.Add(group);
        }

        // someone edited the file: a parent that's gone, or two deep
        foreach (var group in saved.Groups.Where(g => g.Parent is not null))
        {
            var parent = saved.Groups.FirstOrDefault(g => g.Id == group.Parent);
            if (parent is null || parent.Parent is not null)
            {
                group.Parent = null;
            }
        }
        return saved;
    }

    private void Store(GroupsFile saved)
    {
        file.Save(saved);
        sorted = null;
    }

    private Sorted Current()
    {
        lock (file.Gate)
        {
            if (sorted is not null && sorted.File == file.Read())
            {
                return sorted;
            }

            var saved = Read();
            List<DeviceGroup> groups = [];
            Dictionary<string, IReadOnlyList<string>> chains = [];
            foreach (var group in saved.Groups.Where(g => g.Parent is null))
            {
                groups.Add(Copy(group));
                groups.AddRange(saved.Groups.Where(g => g.Parent == group.Id).Select(Copy));
            }

            foreach (var group in groups)
            {
                chains[group.Id] = group.Parent is null ? [group.Id] : [group.Id, group.Parent];
            }

            sorted = new Sorted(saved, groups, chains);
            return sorted;
        }
    }

    private static DeviceGroup Copy(DeviceGroup group) => new()
    {
        Id = group.Id,
        Name = group.Name,
        Parent = group.Parent,
        By = group.By,
        Made = group.Made,
    };

    // --- who may do what on a computer ---
    private static (DeviceGroups Groups, Roles Roles, Who Who) For(HttpContext context) =>
    (
        context.RequestServices.GetRequiredService<DeviceGroups>(),
        context.RequestServices.GetRequiredService<Roles>(),
        Who.Of(context.User)
    );

    /// <summary>one of their roles has the permission, and the level it needs in the computer's group</summary>
    public static bool Can(HttpContext context, string permission, Client c)
    {
        var (groups, roles, who) = For(context);
        return roles.Works(who, permission, groups.Chain(c), Needs(permission));
    }

    /// <summary>same, with the level given</summary>
    public static bool CanAt(HttpContext context, string permission, Client c, int level)
    {
        var (groups, roles, who) = For(context);
        return roles.Works(who, permission, groups.Chain(c), level);
    }

    /// <summary>no level at all in its group, and they don't get to know it's there</summary>
    public static bool Sees(HttpContext context, Client c)
    {
        var (groups, roles, who) = For(context);
        return roles.Best(who, groups.Chain(c)) > None;
    }

    /// <summary>null when they may do this on every one of them</summary>
    public static IResult? Refuse(HttpContext context, string permission, IEnumerable<Client> on)
    {
        var no = on.Where(c => !Can(context, permission, c)).ToList();
        if (no.Count == 0)
        {
            return null;
        }

        // don't let them find out a hidden one exists
        if (no.Any(c => !Sees(context, c)))
        {
            return Gone();
        }
        return Access.Forbidden(Why(context, no));
    }

    public static IResult Gone() => Results.NotFound(new { error = "That computer is no longer in Devices." });

    public static string Why(HttpContext context, IReadOnlyList<Client> no)
    {
        if (no.Count == 1)
        {
            var groups = context.RequestServices.GetRequiredService<DeviceGroups>();
            var group = groups.Find(groups.Of(no[0]))?.Name ?? "a group";
            return $"Your roles cannot do this on {no[0].Computer}. It is in {group}, where your roles' level does not reach this far.";
        }

        var names = string.Join(", ", no.Take(3).Select(c => c.Computer));
        var more = no.Count > 3 ? $" and {no.Count - 3} more" : "";
        return $"Your roles cannot do this on {names}{more}. Your roles' level in their groups does not reach this far.";
    }

    /// <summary>computers to leave out of every list for them, decommissioned ones too</summary>
    public static HashSet<string> HiddenIds(HttpContext context)
    {
        var clients = context.RequestServices.GetRequiredService<Clients>();
        return [.. clients.All().Concat(clients.Gone()).Where(c => !Sees(context, c)).Select(c => c.Id)];
    }

    /// <summary>moves everything set to a tier to its group. Runs at start, and after an old recovery file is restored</summary>
    public static void FromTiers(IServiceProvider services)
    {
        if (services.GetRequiredService<Clients>().TiersToGroups())
        {
            services.GetRequiredService<DeviceGroups>().KeepTierOne();
        }
        services.GetRequiredService<Workflows>().TiersToGroups();
        services.GetRequiredService<Watching>().TiersToGroups();
    }

    /// <summary>a request for a computer they can't see, whatever the route checks by itself</summary>
    public static bool Hidden(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true || ComputerIn(context.Request.Path.Value ?? "") is not { } id)
        {
            return false;
        }

        var clients = context.RequestServices.GetRequiredService<Clients>();
        var client = clients.Find(id) ?? clients.FindGone(id);
        return client is not null && !Sees(context, client);
    }

    private static string? ComputerIn(string path)
    {
        foreach (var start in new[] { "/api/clients/", "/api/windows/" })
        {
            if (path.StartsWith(start, StringComparison.OrdinalIgnoreCase))
            {
                return path[start.Length..].Split('/')[0];
            }
        }
        return null;
    }
}
