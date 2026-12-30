namespace RabbidLab.Server;

// levels in the groups of computers and for the device policies. 0 is No access everywhere
public sealed partial class Roles
{
    private const string WrongGroupLevel = "Select a level from No access to View, run, change and remove.";
    private const string WrongPolicyLevel = "Select a level from No access to View, edit and delete.";

    private static int Highest(IEnumerable<Role> roles, Func<Role, int> levelOf) => roles.Select(levelOf).DefaultIfEmpty(0).Max();

    /// <summary>chain is the group and the ones it's inside, nearest first. The nearest with a level counts</summary>
    public static int LevelIn(Role role, IReadOnlyList<string> chain)
    {
        if (role.Id == Admin)
        {
            return DeviceGroups.Remove;
        }

        foreach (var id in chain)
        {
            if (role.Levels.TryGetValue(id, out var level))
            {
                return level;
            }
        }
        return role.NewGroups;
    }

    /// <summary>what a group made later starts with</summary>
    public static int NewGroupLevel(Role role) => role.Id == Admin ? DeviceGroups.Remove : role.NewGroups;

    /// <summary>its own for the policy, or what new ones get</summary>
    public static int PolicyLevel(Role role, string policy) =>
        role.Id != Admin && role.Policies.TryGetValue(policy, out var level) ? level : NewPolicyLevel(role);

    /// <summary>what a policy made later starts with</summary>
    public static int NewPolicyLevel(Role role) => role.Id == Admin ? DevicePolicies.Delete : role.NewPolicies;

    /// <summary>one role has to have both the permission and the level, two halves of two roles don't count</summary>
    public bool Works(Who who, string permission, IReadOnlyList<string> chain, int needs) =>
        ReadMine(who, mine => HasAdmin(mine) || mine.Any(role => Grants(role, permission) && LevelIn(role, chain) >= needs));

    /// <summary>their highest level in a group. At None they don't get to know its computers</summary>
    public int Best(Who who, IReadOnlyList<string> chain) => ReadMine(who, mine => Highest(mine, role => LevelIn(role, chain)));

    /// <summary>their highest level for groups made later</summary>
    public int GroupNew(Who who) => ReadMine(who, mine => Highest(mine, NewGroupLevel));

    /// <summary>their highest level for a policy. At None they don't get to know of it</summary>
    public int PolicyBest(Who who, string policy) => ReadMine(who, mine => Highest(mine, role => PolicyLevel(role, policy)));

    /// <summary>their highest level for policies made later. From Edit up they make policies</summary>
    public int PolicyNew(Who who) => ReadMine(who, mine => Highest(mine, NewPolicyLevel));

    /// <summary>every role's level in every group. Own is false when it follows another group</summary>
    public IReadOnlyList<(Role Role, Dictionary<string, (int Level, bool Own)> Levels)> Levels(
        IReadOnlyList<DeviceGroup> groups,
        Func<string, IReadOnlyList<string>> chainOf)
    {
        return Read(file => file.Roles.ConvertAll(role => (
            role.Copy(),
            groups.ToDictionary(group => group.Id,
                group => (LevelIn(role, chainOf(group.Id)), role.Id == Admin || role.Levels.ContainsKey(group.Id))))));
    }

    /// <summary>true when the form gives the role a higher level anywhere, that wants Confirm it's you</summary>
    public bool Raises(string id, RoleForm form, LevelTargets targets) => Read(file =>
        file.Roles.Find(role => role.Id == id) is { } role
        && (RaisesGroups(role, form, targets) || RaisesPolicies(role, form, targets) || RaisesScripts(role, form, targets)));

    private static bool RaisesGroups(Role role, RoleForm form, LevelTargets targets)
    {
        var next = WithGroupLevels(role, form);
        return next.NewGroups > role.NewGroups
            || targets.Groups.Select(group => Chain(targets.Groups, group.Id)).Any(chain => LevelIn(next, chain) > LevelIn(role, chain));
    }

    private static bool RaisesPolicies(Role role, RoleForm form, LevelTargets targets)
    {
        var next = WithPolicyLevels(role, form);
        return next.NewPolicies > role.NewPolicies
            || targets.Policies.Any(policy => PolicyLevel(next, policy.Id) > PolicyLevel(role, policy.Id));
    }

    private static Role WithGroupLevels(Role role, RoleForm form) => new()
    {
        Id = role.Id,
        Levels = new(form.Levels ?? role.Levels),
        NewGroups = form.NewGroups ?? role.NewGroups,
    };

    private static Role WithPolicyLevels(Role role, RoleForm form) => new()
    {
        Id = role.Id,
        Policies = new(form.Policies ?? role.Policies),
        NewPolicies = form.NewPolicies ?? role.NewPolicies,
    };

    // giving or taking away, only up to what the maker has there
    private static string? SetGroupLevels(Role role, RoleForm form, List<Role> maker, IReadOnlyList<DeviceGroup> groups)
    {
        if (!form.SetsGroups)
        {
            return null;
        }
        var ids = groups.Select(group => group.Id).ToHashSet();
        if (FirstWrong(form.Levels, ids, DeviceGroups.Remove) is { } wrong)
        {
            return ids.Contains(wrong) ? WrongGroupLevel : "One of the groups no longer exists. Open the role again.";
        }
        if (form.NewGroups is < DeviceGroups.None or > DeviceGroups.Remove)
        {
            return WrongGroupLevel;
        }

        var next = WithGroupLevels(role, form);
        foreach (var group in groups)
        {
            var chain = Chain(groups, group.Id);
            var top = Highest(maker, r => LevelIn(r, chain));
            if (IsBeyond(top, LevelIn(role, chain), LevelIn(next, chain)))
            {
                return $"You can set a level in {group.Name} only up to your own roles' level there ({DeviceGroups.LevelNames[top]}).";
            }
        }
        if (IsBeyond(Highest(maker, NewGroupLevel), role.NewGroups, next.NewGroups))
        {
            return "You can set the level for new groups only up to your own roles' level for new groups.";
        }

        role.Levels = next.Levels;
        role.NewGroups = next.NewGroups;
        return null;
    }

    private static string? SetPolicyLevels(Role role, RoleForm form, List<Role> maker, IReadOnlyList<DevicePolicy> policies)
    {
        if (!form.SetsPolicies)
        {
            return null;
        }
        var ids = policies.Select(policy => policy.Id).ToHashSet();
        if (FirstWrong(form.Policies, ids, DevicePolicies.Delete) is { } wrong)
        {
            return ids.Contains(wrong) ? WrongPolicyLevel : "One of the device policies no longer exists. Open the role again.";
        }
        if (form.NewPolicies is < DevicePolicies.None or > DevicePolicies.Delete)
        {
            return WrongPolicyLevel;
        }

        var next = WithPolicyLevels(role, form);
        foreach (var policy in policies)
        {
            var top = Highest(maker, r => PolicyLevel(r, policy.Id));
            if (IsBeyond(top, PolicyLevel(role, policy.Id), PolicyLevel(next, policy.Id)))
            {
                return $"You can set a level for {policy.Name} only up to your own roles' level for it ({DevicePolicies.LevelNames[top]}).";
            }
        }
        if (IsBeyond(Highest(maker, NewPolicyLevel), role.NewPolicies, next.NewPolicies))
        {
            return "You can set the level for new policies only up to your own roles' level for new policies.";
        }

        role.Policies = next.Policies;
        role.NewPolicies = next.NewPolicies;
        return null;
    }

    private static bool IsBeyond(int top, int before, int after) => before != after && top < Math.Max(before, after);

    // the first id that is gone or has a level that isn't one
    private static string? FirstWrong(Dictionary<string, int>? levels, HashSet<string> ids, int highest) =>
        levels?.FirstOrDefault(level => !ids.Contains(level.Key) || level.Value < 0 || level.Value > highest).Key;

    // the group and the ones it's inside, nearest first
    internal static List<string> Chain(IReadOnlyList<DeviceGroup> groups, string id)
    {
        List<string> chain = [];
        var group = groups.FirstOrDefault(g => g.Id == id);
        while (group is not null && !chain.Contains(group.Id))
        {
            chain.Add(group.Id);
            group = groups.FirstOrDefault(g => g.Id == group.Parent);
        }
        return chain;
    }

    /// <summary>a deleted group leaves every role</summary>
    public void ForgetGroup(string id) => RemoveFromAll(role => role.Levels.Remove(id));

    /// <summary>a deleted policy leaves every role</summary>
    public void ForgetPolicy(string id) => RemoveFromAll(role => role.Policies.Remove(id));

    private void RemoveFromAll(Func<Role, bool> remove)
    {
        lock (store.Gate)
        {
            var file = Fresh();
            if (file.Roles.Count(remove) > 0)
            {
                Save(file);
            }
        }
    }
}
