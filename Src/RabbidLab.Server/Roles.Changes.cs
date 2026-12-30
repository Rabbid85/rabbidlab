using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

// making, changing and deleting roles. Nobody gives a role more than they have themselves
public sealed partial class Roles
{
    private const int MostRoles = 50;
    private const int MostPlaces = 20;
    private const string Gone = "The role no longer exists.";

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColorCode();

    // saved when there's no problem
    private string? Edit(string id, Func<RolesFile, Role, string?> change)
    {
        lock (store.Gate)
        {
            var file = Fresh();
            if (file.Roles.Find(role => role.Id == id) is not { } role)
            {
                return Gone;
            }

            var problem = change(file, role);
            if (problem is null)
            {
                Save(file);
            }
            return problem;
        }
    }

    // an administrator manages every role, anyone else only the tiers below their own
    private bool Manages(RolesFile file, Who by, Role role)
    {
        var mine = Mine(file, by);
        return HasAdmin(mine) || TierOf(mine) < role.Tier;
    }

    private string? OutOfReach(RolesFile file, Who by, Role role, string what) =>
        Manages(file, by, role) ? null : $"Only someone in a higher tier than {role.Name} can {what}.";

    /// <summary>the ids of the roles someone may change</summary>
    public IReadOnlySet<string> Managed(Who by) =>
        Read(file => file.Roles.Where(role => Manages(file, by, role)).Select(role => role.Id).ToHashSet());

    /// <summary>roles whose people someone may not touch in AD: a new password for one of them would hand over the role</summary>
    public IReadOnlyList<Role> Outranking(Who by) => Read<IReadOnlyList<Role>>(file =>
    {
        var mine = Mine(file, by);
        if (HasAdmin(mine))
        {
            return [];
        }

        var above = file.Roles.FindAll(role => role.Id != User && role.Tier <= TierOf(mine)).ConvertAll(role => role.Copy());
        above.ForEach(role => role.Members.RemoveAll(member => !IsActive(member)));
        return above;
    });

    /// <summary>a new role, empty or a copy of another. id is only for a company template, it keeps its own</summary>
    public (Role? Role, string? Problem) Create(RoleForm form, Who by, string? id = null) => Read<(Role?, string?)>(file =>
    {
        if (file.Roles.Count >= MostRoles)
        {
            return (null, $"The limit of {MostRoles} roles has been reached. Delete a role first.");
        }

        var maker = Mine(file, by);
        var makerTier = TierOf(maker);
        var tier = form.Tier ?? Math.Min(2, makerTier + 1);
        if (makerTier >= 2)
        {
            return (null, "Your roles do not allow you to create roles.");
        }
        if (tier is not (1 or 2) || tier <= makerTier)
        {
            return (null, makerTier == 0
                ? "A new role goes in tier 1 or tier 2. Administrator is the only tier 0 role."
                : "You can create roles only in a lower tier than your own.");
        }

        var role = new Role
        {
            Id = id ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant(),
            Color = "#6FA8FF",
            Tier = tier,
        };
        if (Describe(file, role, form) is { } problem)
        {
            return (null, problem);
        }
        if (form.Copy is not null && file.Roles.Find(r => r.Id == form.Copy) is { } from)
        {
            CopyLevels(from, role, maker);
            CopyPermissions(file, from, role, by);
        }

        file.Roles.Add(role);
        Arrange(file);
        Save(file);
        return (role, null);
    });

    // each level at most the maker's own there
    private static void CopyLevels(Role from, Role to, List<Role> maker)
    {
        static Dictionary<string, int> Capped(Dictionary<string, int> levels, Func<string, int> top) =>
            levels.ToDictionary(level => level.Key, level => Math.Min(level.Value, top(level.Key)));

        to.Levels = Capped(from.Levels, id => Highest(maker, role => LevelIn(role, [id])));
        to.NewGroups = Math.Min(from.NewGroups, Highest(maker, NewGroupLevel));
        to.Policies = Capped(from.Policies, id => Highest(maker, role => PolicyLevel(role, id)));
        to.NewPolicies = Math.Min(from.NewPolicies, Highest(maker, NewPolicyLevel));
        to.ScriptCategories = Capped(from.ScriptCategories, category => CategoryTop(maker, category));
        to.ScriptDefault = Math.Min(ScriptAccess.Default(from), CategoryTop(maker, null));
        to.ScriptOwn = Capped(from.ScriptOwn,
            id => Highest(maker, role => role.Id == Admin ? ScriptAccess.Delete : role.ScriptOwn.GetValueOrDefault(id)));
    }

    // what the maker can't do, or not in all of its OUs, stays out
    private void CopyPermissions(RolesFile file, Role from, Role to, Who by)
    {
        var allowed = Allowed(Mine(file, by));
        IEnumerable<string> permissions = from.Id == Admin ? Permissions.All : from.Permissions;

        to.Scope = from.Id == Admin ? [] : [.. from.Scope];
        to.Permissions = [.. permissions.Where(allowed.Contains)
            .Where(permission => !Permissions.Scoped.Contains(permission) || Covers(Reach(file, by, permission), to.Scope))
            .Order()];
    }

    /// <summary>null means it's saved</summary>
    public string? Change(string id, RoleForm form, LevelTargets targets, Who by) => Edit(id, (file, role) =>
    {
        if (role.Id == Admin)
        {
            return "The Administrator role always has every permission and cannot be changed. Only its members can be changed.";
        }
        if (OutOfReach(file, by, role, "change this role") is { } refused)
        {
            return refused;
        }
        if (role.Id == User && form.Name is not null && form.Name.Trim() != role.Name)
        {
            return "The User role cannot be renamed. It applies to everyone who signs in.";
        }
        if (TierProblem(file, role, form.Tier, by) is { } wrongTier)
        {
            return wrongTier;
        }

        // a copy, a refused change leaves the role as it was
        var next = role.Copy();
        var details = form with { Name = form.Name ?? role.Name, About = form.About ?? role.About, Color = form.Color ?? role.Color };
        if (Describe(file, next, details) is { } wrongDetails)
        {
            return wrongDetails;
        }

        var permissions = form.Permissions is null ? role.Permissions : Permissions.Complete(form.Permissions);
        if (form.Permissions is not null && PermissionProblem(file, role, permissions, by) is { } beyond)
        {
            return beyond;
        }

        var scope = form.Scope is null ? role.Scope : WithoutNested(form.Scope);
        if (form.Scope is not null && ScopeProblem(scope, "A role's scope can include") is { } wrongScope)
        {
            return wrongScope;
        }
        if (IsWider(file, role, permissions, scope, by))
        {
            return "This role's scope cannot go beyond the scope of your own roles in Active Directory.";
        }

        var maker = Mine(file, by);
        var problem = SetGroupLevels(next, form, maker, targets.Groups)
            ?? SetPolicyLevels(next, form, maker, targets.Policies)
            ?? SetScriptLevels(next, form, maker, targets);
        if (problem is not null)
        {
            return problem;
        }

        if (form.Permissions is not null)
        {
            next.Permissions = [.. permissions.Distinct().Order()];
        }
        next.Scope = scope;
        next.Tier = form.Tier ?? role.Tier;
        file.Roles[file.Roles.IndexOf(role)] = next;
        Arrange(file);
        return null;
    });

    private string? TierProblem(RolesFile file, Role role, int? tier, Who by)
    {
        if (tier is null || tier == role.Tier)
        {
            return null;
        }
        if (role.Id == User)
        {
            return "The User role is always tier 2.";
        }
        if (tier is not (1 or 2))
        {
            return "A role goes in tier 1 or tier 2. Administrator is the only tier 0 role.";
        }
        return tier <= TierOf(Mine(file, by)) ? "You can put a role only in a lower tier than your own." : null;
    }

    // nobody gives or takes away what they can't do themselves
    private string? PermissionProblem(RolesFile file, Role role, IReadOnlyList<string> permissions, Who by)
    {
        if (permissions.FirstOrDefault(permission => !Permissions.All.Contains(permission)) is { } unknown)
        {
            return $"The permission {unknown} does not exist.";
        }

        var allowed = Allowed(Mine(file, by));
        var changed = permissions.Except(role.Permissions).Concat(role.Permissions.Except(permissions));
        return changed.FirstOrDefault(permission => !allowed.Contains(permission)) is { } beyond
            ? $"You can only grant permissions your own roles have. Your roles do not allow you to {Permissions.NameOf(beyond).ToLowerInvariant()}."
            : null;
    }

    private static string? ScopeProblem(List<string> scope, string canInclude)
    {
        if (scope.Find(dn => !IsDn(dn)) is { } wrong)
        {
            return $"{wrong} is not an OU in Active Directory.";
        }
        return scope.Count > MostPlaces ? $"{canInclude} up to {MostPlaces} OUs." : null;
    }

    private static bool IsDn(string dn) =>
        dn.Length <= 1024
        && Ldap.Split(dn) is { Count: > 0 } parts
        && parts.All(part => part.IndexOf('=') > 0)
        && parts[^1].StartsWith("DC=", StringComparison.OrdinalIgnoreCase);

    // what they leave alone may reach further than they do, what they change may not
    private bool IsWider(RolesFile file, Role role, IReadOnlyList<string> permissions, List<string> scope, Who by)
    {
        var isMoved = scope.Count != role.Scope.Count || scope.Except(role.Scope, StringComparer.OrdinalIgnoreCase).Any();
        return permissions.Where(Permissions.Scoped.Contains)
            .Where(permission => isMoved || !role.Permissions.Contains(permission))
            .Any(permission => !Covers(Reach(file, by, permission), scope));
    }

    private static string? Describe(RolesFile file, Role role, RoleForm form)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > 40)
        {
            return "Enter a role name of up to 40 characters.";
        }
        if (file.Roles.Any(other => other.Id != role.Id && PlainText.IsSame(other.Name, name)))
        {
            return $"A role named {name} already exists.";
        }

        var about = form.About?.Trim() ?? "";
        if (about.Length > 160)
        {
            return "The description can be up to 160 characters.";
        }

        var color = form.Color?.Trim() ?? role.Color;
        if (!ColorCode().IsMatch(color))
        {
            return "Select one of the colours.";
        }

        role.Name = name;
        role.About = about;
        role.Color = color.ToUpperInvariant();
        return null;
    }

    /// <summary>null means it's gone</summary>
    public string? Delete(string id, Who by) => Edit(id, (file, role) =>
    {
        if (id is Admin or User)
        {
            return $"{role.Name} is a built-in role and cannot be deleted.";
        }
        if (OutOfReach(file, by, role, "delete this role") is { } refused)
        {
            return refused;
        }

        file.Roles.Remove(role);
        return null;
    });
}
