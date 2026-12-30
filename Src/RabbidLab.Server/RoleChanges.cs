namespace RabbidLab.Server;

/// <summary>what changed about a role, in words for the activity log</summary>
public static class RoleChanges
{
    public static string? Words(Role before, Role after, LevelTargets targets)
    {
        List<string> words = [];
        Add(words, "Scripts", Scripts(before, after, targets));
        Add(words, "Device policies", Policies(before, after, targets));
        Add(words, "Device access", Groups(before, after, targets));

        if (before.Name != after.Name)
        {
            words.Add($"Renamed from {before.Name}.");
        }
        if (before.Tier != after.Tier)
        {
            words.Add($"Moved from tier {before.Tier} to tier {after.Tier}.");
        }

        AddPermissions(words, "Permissions added", after.Permissions.Except(before.Permissions));
        AddPermissions(words, "Permissions removed", before.Permissions.Except(after.Permissions));

        if (before.Scope.Count != after.Scope.Count || before.Scope.Except(after.Scope, StringComparer.OrdinalIgnoreCase).Any())
        {
            var scope = after.Scope.Count == 0 ? "all of Active Directory" : string.Join(", ", after.Scope.Select(RolesView.Place));
            words.Add($"Scope: {scope}.");
        }
        if (before.Color != after.Color || before.About != after.About)
        {
            words.Add("Colour or description changed.");
        }
        return words.Count > 0 ? string.Join(" ", words) : null;
    }

    private static void Add(List<string> words, string what, List<string> changes)
    {
        if (changes.Count > 0)
        {
            words.Add($"{what}: {string.Join("; ", changes)}.");
        }
    }

    private static void AddPermissions(List<string> words, string what, IEnumerable<string> keys)
    {
        var names = keys.Select(Permissions.NameOf).ToList();
        if (names.Count > 0)
        {
            words.Add($"{what}: {string.Join(", ", names)}.");
        }
    }

    // nothing when the level is the same
    private static IEnumerable<string> Moved(string name, int before, int after, IReadOnlyList<string> levels) =>
        before == after ? [] : [$"{name} from {levels[before]} to {levels[after]}"];

    private static List<string> Scripts(Role before, Role after, LevelTargets targets)
    {
        var levels = ScriptAccess.LevelNames;
        return
        [
            .. Moved("every category", before.ScriptDefault, after.ScriptDefault, levels),
            .. targets.Categories.SelectMany(category =>
                Moved(category, ScriptAccess.InCategory(before, category), ScriptAccess.InCategory(after, category), levels)),
            .. targets.Scripts.Where(script => script.Own).SelectMany(script =>
                Moved(script.Name, ScriptAccess.Of(before, script), ScriptAccess.Of(after, script), levels)),
        ];
    }

    private static List<string> Policies(Role before, Role after, LevelTargets targets) =>
    [
        .. targets.Policies.SelectMany(policy =>
            Moved(policy.Name, Roles.PolicyLevel(before, policy.Id), Roles.PolicyLevel(after, policy.Id), DevicePolicies.LevelNames)),
        .. Moved("new policies", before.NewPolicies, after.NewPolicies, DevicePolicies.LevelNames),
    ];

    private static List<string> Groups(Role before, Role after, LevelTargets targets) =>
    [
        .. targets.Groups.SelectMany(group =>
        {
            var chain = Roles.Chain(targets.Groups, group.Id);
            return Moved(group.Name, Roles.LevelIn(before, chain), Roles.LevelIn(after, chain), DeviceGroups.LevelNames);
        }),
        .. Moved("new groups", before.NewGroups, after.NewGroups, DeviceGroups.LevelNames),
    ];
}
