using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>Who is in a role: an Active Directory group or person, a local account, or everyone in Active Directory.</summary>
public sealed class Member
{
    public const string Group = "group";
    public const string Person = "user";
    public const string Local = "local";
    public const string Everyone = "everyone";

    public string Kind { get; set; } = "";

    /// <summary>The group's name, the person's username, the local account's username, or "ad" for everyone.</summary>
    public string Name { get; set; } = "";

    /// <summary>A person's full name, when it's known.</summary>
    public string? Display { get; set; }
    public DateTime Added { get; set; }
    public string? AddedBy { get; set; }

    /// <summary>The OUs this assignment's Active Directory tasks cover, by DN. None means the role's own, or everywhere.</summary>
    public List<string> Scope { get; set; } = [];

    /// <summary>When the assignment stops counting; null for never.</summary>
    public DateTime? Ends { get; set; }

    /// <summary>Why it was given, as the giver wrote it.</summary>
    public string? Reason { get; set; }
}

/// <summary>A role: name, colour, permissions and tier. Tier 0 is Administrator alone, tier 1 manages the roles below it and their members, tier 2 uses the lab. Only a higher tier can change or assign a role.</summary>
public sealed class Role
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string About { get; set; } = "";
    public string Color { get; set; } = "";
    public int Tier { get; set; } = 1;
    public List<string> Permissions { get; set; } = [];

    /// <summary>Default OUs (DNs) for its AD permissions, for assignments with no scope of their own. Empty = everywhere the service account reaches. Since 1.1.372 scope is set per assignment.</summary>
    public List<string> Scope { get; set; } = [];

    /// <summary>Everyone in it signs in with a code from an authenticator app as well as their password (Mfa.cs).</summary>
    public bool Mfa { get; set; }
    public List<Member> Members { get; set; } = [];

    /// <summary>Its level in a group of computers, by the group's id (DeviceGroups.cs): 0 No access to 4 View, run, change and remove. A group with none here follows the group it is inside, or NewGroups.</summary>
    public Dictionary<string, int> Levels { get; set; } = [];

    /// <summary>Its level in a group of its own that has none here: what a group made later starts with.</summary>
    public int NewGroups { get; set; }

    /// <summary>Its level for a device policy, by the policy's id (DevicePolicies.cs): 0 No access to 3 View, edit and delete. A policy with none here has NewPolicies.</summary>
    public Dictionary<string, int> Policies { get; set; } = [];

    /// <summary>Its level for a policy that has none here: what a policy made later starts with. At View and edit or more, the role also makes policies.</summary>
    public int NewPolicies { get; set; }

    /// <summary>Its level for the scripts in each category set apart from its default, by the category's name (ScriptAccess.cs): 0 No access to 4 View, run, edit and delete.</summary>
    public Dictionary<string, int> ScriptCategories { get; set; } = [];

    /// <summary>Its level for every other category, and for one made later.</summary>
    public int ScriptDefault { get; set; }

    /// <summary>Its level for each script with levels of its own (DeviceScript.Own), by the script's id. None here is No access.</summary>
    public Dictionary<string, int> ScriptOwn { get; set; } = [];
}

/// <summary>Someone who has signed in: who they are, and the groups in roles they were in then.</summary>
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
    /// <summary>Permission schema version the file was written with. Older files get the permissions split out since (Roles.Upgrade).</summary>
    public int Version { get; set; }
    public List<Role> Roles { get; set; } = [];
    public List<Person> People { get; set; } = [];
}

/// <summary>Who is asking, the way roles see them: how they signed in, their name, and the groups in roles they're in.</summary>
public sealed record Who(string Source, string Username, string? Domain, IReadOnlyCollection<string> Groups)
{
    /// <summary>Whose roles count instead of their own while an administrator previews the console (Previews.cs).</summary>
    public Seen? As { get; init; }

    public static Who Of(ClaimsPrincipal p) => Self(p) with { As = Previews.Of(p) };

    /// <summary>The person signed in, whoever they preview as.</summary>
    public static Who Self(ClaimsPrincipal p) =>
        new(p.FindFirstValue("source") ?? "", p.Identity?.Name ?? "", p.FindFirstValue("domain"), [.. p.FindAll("group").Select(c => c.Value)]);

    public static Who Of(Session s) => new(s.Source, s.Username, s.Domain, s.Groups);
}

/// <summary>Roles (roles.json), by tier. Administrator is the only tier 0 role; User is tier 2 and everyone has it. A person gets every permission of their roles, per assignment and OU. Only a higher tier can change or assign a role.</summary>
public sealed partial class Roles(DataFolder folder, Accounts accounts, TimeProvider clock)
{
    public const string Admin = "admin";
    public const string User = "user";
    private const int MostRoles = 50;
    private const int MostPeople = 2000;
    private const int MostPlaces = 20;
    // Schema history. 2: Change users, groups and computers split into four. 3: Group Policy. 4: Install apps. 5: Network. 6: tiers replace order, scope moves to assignments.
    // 7: View new, Reject new and Decommission computers. 8: fields on computers. 9: groups of computers replace computer tiers, with a level for each group in a role.
    // 10: device policies, with a level for each policy in a role. 11: nothing to do. 1.1.541 wrote files with this number. 12: Jobs. 13: panic mode removed.
    // 14: script categories, with a level for each category in a role; Run scripts comes from those levels.
    private const int Current = 14;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    // Watched: --add-admin writes it while the service runs.
    private readonly JsonFile<RolesFile> file = folder.Json<RolesFile>("roles.json", Json, watch: true);
    private RolesFile? seen; // the file as last read, already put in order

    private Lock gate => file.Gate;

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Colour();

    /// <summary>A copy of everything, to show.</summary>
    public RolesFile Snapshot()
    {
        lock (gate)
        {
            return JsonSerializer.Deserialize<RolesFile>(JsonSerializer.Serialize(Fresh(), Json), Json)!;
        }
    }

    /// <summary>Copies of the roles made here, without Administrator and User, for a company template.</summary>
    public IReadOnlyList<Role> Made() => [.. Snapshot().Roles.Where(r => r.Id is not (Admin or User)).OrderBy(r => r.Tier).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The roles someone has, highest first. Everyone signed in has User; Windows administrators are administrators.</summary>
    public IReadOnlyList<Role> Of(Who who)
    {
        lock (gate)
        {
            return Mine(Fresh(), who);
        }
    }

    /// <summary>Everything someone may do.</summary>
    public IReadOnlySet<string> Allowed(Who who)
    {
        lock (gate)
        {
            return Allowed(Fresh(), who);
        }
    }

    public bool Can(ClaimsPrincipal user, string permission) => user.Identity?.IsAuthenticated == true && Allowed(Who.Of(user)).Contains(permission);

    /// <summary>Someone's roles with the assignments that gave each one, highest first: what a person is shown about their own access. User and a Windows administrator's Administrator come with none.</summary>
    public IReadOnlyList<(Role Role, IReadOnlyList<Member> Through)> Held(Who who)
    {
        lock (gate)
        {
            return [.. Mine(Fresh(), who).Select(r => (new Role { Id = r.Id, Name = r.Name, About = r.About, Color = r.Color, Tier = r.Tier, Permissions = [.. r.Permissions], Scope = [.. r.Scope], Levels = new(r.Levels), NewGroups = r.NewGroups, Policies = new(r.Policies), NewPolicies = r.NewPolicies,
                ScriptCategories = new(r.ScriptCategories), ScriptDefault = r.ScriptDefault, ScriptOwn = new(r.ScriptOwn) },
                (IReadOnlyList<Member>) [.. Through(r, who)]))];
        }
    }

    /// <summary>A copy of one role, or null.</summary>
    public Role? Find(string id)
    {
        lock (gate)
        {
            return Fresh().Roles.FirstOrDefault(x => x.Id == id) is { } r
                ? new Role { Id = r.Id, Name = r.Name, About = r.About, Color = r.Color, Tier = r.Tier, Permissions = [.. r.Permissions], Scope = [.. r.Scope], Mfa = r.Mfa, Members = [.. r.Members], Levels = new(r.Levels), NewGroups = r.NewGroups, Policies = new(r.Policies), NewPolicies = r.NewPolicies,
                ScriptCategories = new(r.ScriptCategories), ScriptDefault = r.ScriptDefault, ScriptOwn = new(r.ScriptOwn) }
                : null;
        }
    }

    /// <summary>Where in AD a permission applies for someone: null = everywhere, else the OUs of their roles that allow it. One unscoped role that allows it is enough for everywhere.</summary>
    public IReadOnlyList<string>? Reach(Who who, string permission)
    {
        lock (gate)
        {
            return Reach(Fresh(), who, permission);
        }
    }

    /// <summary>A role's level in a group, given the group and the groups it is inside, nearest first: its own level for the nearest one that has one, else what it has for new groups. Administrator has all of it everywhere.</summary>
    public static int LevelIn(Role r, IReadOnlyList<string> chain)
    {
        if (r.Id == Admin)
        {
            return DeviceGroups.Remove;
        }
        foreach (var id in chain)
        {
            if (r.Levels.TryGetValue(id, out var level))
            {
                return level;
            }
        }
        return r.NewGroups;
    }

    /// <summary>Whether one role of someone's both allows a permission and has at least this level in the group. One role's permission never joins another role's level.</summary>
    public bool Works(Who who, string permission, IReadOnlyList<string> chain, int needs)
    {
        lock (gate)
        {
            var mine = Mine(Fresh(), who);
            return mine.Any(r => r.Id == Admin) || mine.Any(r => Grants(r, permission) && LevelIn(r, chain) >= needs);
        }
    }

    /// <summary>Whether one of someone's roles both runs this script and has Run or more in the group. One role's script level never joins another role's group.</summary>
    public bool RunsScript(Who who, DeviceScript s, IReadOnlyList<string> chain)
    {
        lock (gate)
        {
            return Mine(Fresh(), who).Any(r => ScriptAccess.Of(r, s) >= ScriptAccess.Run && LevelIn(r, chain) >= DeviceGroups.Run);
        }
    }

    /// <summary>The highest level any of someone's roles has for a script. None means it is not theirs to know of.</summary>
    public int ScriptBest(Who who, DeviceScript s)
    {
        lock (gate)
        {
            return ScriptBest(Mine(Fresh(), who), s);
        }
    }

    private static int ScriptBest(IReadOnlyList<Role> mine, DeviceScript s) => mine.Select(r => ScriptAccess.Of(r, s)).DefaultIfEmpty(ScriptAccess.None).Max();

    /// <summary>The highest level any of someone's roles has for a category, or with null for every category (the default).</summary>
    public int CategoryBest(Who who, string? category)
    {
        lock (gate)
        {
            return CategoryBest(Mine(Fresh(), who), category);
        }
    }

    private static int CategoryBest(IReadOnlyList<Role> mine, string? category) =>
        mine.Select(r => category is null ? ScriptAccess.Default(r) : ScriptAccess.InCategory(r, category)).DefaultIfEmpty(ScriptAccess.None).Max();

    /// <summary>The highest level any of someone's roles has in a group. None means its computers are not theirs to know of.</summary>
    public int Best(Who who, IReadOnlyList<string> chain)
    {
        lock (gate)
        {
            return Best(Mine(Fresh(), who), chain);
        }
    }

    private static int Best(IReadOnlyList<Role> mine, IReadOnlyList<string> chain) => mine.Select(r => LevelIn(r, chain)).DefaultIfEmpty(DeviceGroups.None).Max();

    /// <summary>Whether someone is an administrator.</summary>
    public bool IsAdmin(Who who)
    {
        lock (gate)
        {
            return Mine(Fresh(), who).Any(r => r.Id == Admin);
        }
    }

    /// <summary>Every role's level in every group, and whether that level is the role's own for the group or one it follows.</summary>
    public IReadOnlyList<(Role Role, Dictionary<string, (int Level, bool Own)> Levels)> Levels(IReadOnlyList<DeviceGroup> groups, Func<string, IReadOnlyList<string>> chain)
    {
        lock (gate)
        {
            return [.. Fresh().Roles.Select(r => (new Role { Id = r.Id, Name = r.Name, Color = r.Color, Tier = r.Tier }, groups.ToDictionary(g => g.Id, g => (LevelIn(r, chain(g.Id)), r.Id == Admin || r.Levels.ContainsKey(g.Id)))))];
        }
    }

    /// <summary>Whether new levels would give a role more than it has in any group, or for new groups: that needs Confirm it's you.</summary>
    public bool Raises(string id, IReadOnlyDictionary<string, int>? levels, int? newGroups, IReadOnlyList<DeviceGroup> groups)
    {
        lock (gate)
        {
            if (Fresh().Roles.FirstOrDefault(r => r.Id == id) is not { } role || (levels is null && newGroups is null))
            {
                return false;
            }
            var next = new Role { Id = role.Id, Levels = levels is null ? role.Levels : new(levels), NewGroups = newGroups ?? role.NewGroups };
            return next.NewGroups > role.NewGroups || groups.Any(g => LevelIn(next, Chain(groups, g.Id)) > LevelIn(role, Chain(groups, g.Id)));
        }
    }

    /// <summary>A deleted group leaves every role.</summary>
    public void ForgetGroup(string id)
    {
        lock (gate)
        {
            var f = Fresh();
            if (f.Roles.Count(r => r.Levels.Remove(id)) > 0)
            {
                Save(f);
            }
        }
    }

    /// <summary>A role's level for a device policy: its own for it, else what it has for policies made later. Administrator has all of it.</summary>
    public static int PolicyLevel(Role r, string policy) => r.Id == Admin ? DevicePolicies.Delete : r.Policies.TryGetValue(policy, out var level) ? level : r.NewPolicies;

    /// <summary>The highest level any of someone's roles has for a device policy. None means it is not theirs to know of.</summary>
    public int PolicyBest(Who who, string policy)
    {
        lock (gate)
        {
            return PolicyBest(Mine(Fresh(), who), policy);
        }
    }

    private static int PolicyBest(IReadOnlyList<Role> mine, string policy) => mine.Select(r => PolicyLevel(r, policy)).DefaultIfEmpty(DevicePolicies.None).Max();

    /// <summary>The highest level any of someone's roles has for policies made later. At View and edit, they make policies.</summary>
    public int PolicyNew(Who who)
    {
        lock (gate)
        {
            return PolicyNew(Mine(Fresh(), who));
        }
    }

    private static int PolicyNew(IReadOnlyList<Role> mine) => mine.Select(r => r.Id == Admin ? DevicePolicies.Delete : r.NewPolicies).DefaultIfEmpty(DevicePolicies.None).Max();

    /// <summary>Whether new levels would give a role more than it has for any policy, or for new ones: that needs Confirm it's you.</summary>
    public bool RaisesPolicies(string id, IReadOnlyDictionary<string, int>? policies, int? newPolicies, IReadOnlyList<DevicePolicy> all)
    {
        lock (gate)
        {
            if (Fresh().Roles.FirstOrDefault(r => r.Id == id) is not { } role || (policies is null && newPolicies is null))
            {
                return false;
            }
            var next = new Role { Id = role.Id, Policies = policies is null ? role.Policies : new(policies), NewPolicies = newPolicies ?? role.NewPolicies };
            return next.NewPolicies > role.NewPolicies || all.Any(p => PolicyLevel(next, p.Id) > PolicyLevel(role, p.Id));
        }
    }

    /// <summary>A deleted policy leaves every role.</summary>
    public void ForgetPolicy(string id)
    {
        lock (gate)
        {
            var f = Fresh();
            if (f.Roles.Count(r => r.Policies.Remove(id)) > 0)
            {
                Save(f);
            }
        }
    }

    // --- Scripts: a level for each category, a default, and a level for each script of its own (ScriptAccess.cs) ---

    /// <summary>Whether new levels would give a role more than it has for any category, for every category, or for a script of its own: that needs Confirm it's you.</summary>
    public bool RaisesScripts(string id, IReadOnlyDictionary<string, int>? categories, int? scriptDefault, IReadOnlyDictionary<string, int>? own, IReadOnlyList<string> all, IReadOnlyList<DeviceScript> scripts)
    {
        lock (gate)
        {
            if (Fresh().Roles.FirstOrDefault(r => r.Id == id) is not { } role || (categories is null && scriptDefault is null && own is null))
            {
                return false;
            }
            var next = Next(role, categories, scriptDefault, own, scripts);
            return next.ScriptDefault > role.ScriptDefault || all.Any(c => ScriptAccess.InCategory(next, c) > ScriptAccess.InCategory(role, c))
                || scripts.Any(s => ScriptAccess.Of(next, s) > ScriptAccess.Of(role, s));
        }
    }

    // A role with these script levels: own only for the scripts that have levels of their own, each kept as it was when it isn't sent.
    private static Role Next(Role role, IReadOnlyDictionary<string, int>? categories, int? scriptDefault, IReadOnlyDictionary<string, int>? own, IReadOnlyList<DeviceScript> scripts) => new()
    {
        Id = role.Id,
        ScriptCategories = categories is null ? new(role.ScriptCategories) : new(categories),
        ScriptDefault = scriptDefault ?? role.ScriptDefault,
        ScriptOwn = own is null ? new(role.ScriptOwn)
            : scripts.Where(s => s.Own).ToDictionary(s => s.Id, s => own.TryGetValue(s.Id, out var level) ? level : role.ScriptOwn.GetValueOrDefault(s.Id)),
    };

    // Why someone can't give a role these script levels, or null: each level they change stays within their own for that category or script.
    private static string? ScriptProblem(List<Role> makers, Role role, Role next, IReadOnlyList<string> all, IReadOnlyList<DeviceScript> scripts)
    {
        if (next.ScriptCategories.FirstOrDefault(l => !all.Contains(l.Key)) is { Key: not null })
        {
            return "One of the script categories no longer exists. Open the role again.";
        }
        if (next.ScriptCategories.Values.Append(next.ScriptDefault).Concat(next.ScriptOwn.Values).Any(l => l is < ScriptAccess.None or > ScriptAccess.Delete))
        {
            return "Select a level from No access to View, run, edit and delete.";
        }
        if (next.ScriptDefault != role.ScriptDefault && CategoryBest(makers, null) < Math.Max(next.ScriptDefault, role.ScriptDefault))
        {
            return $"You can set the level for every category only up to your own roles' level for every category ({ScriptAccess.LevelNames[CategoryBest(makers, null)]}).";
        }
        foreach (var c in all)
        {
            var (was, now) = (ScriptAccess.InCategory(role, c), ScriptAccess.InCategory(next, c));
            if (was != now && CategoryBest(makers, c) < Math.Max(was, now))
            {
                return $"You can set a level for {c} only up to your own roles' level for it ({ScriptAccess.LevelNames[CategoryBest(makers, c)]}).";
            }
        }
        foreach (var s in scripts.Where(s => s.Own))
        {
            var (was, now) = (ScriptAccess.Of(role, s), ScriptAccess.Of(next, s));
            if (was != now && ScriptBest(makers, s) < Math.Max(was, now))
            {
                return $"You can set a level for {s.Name} only up to your own roles' level for it ({ScriptAccess.LevelNames[ScriptBest(makers, s)]}).";
            }
        }
        return null;
    }

    /// <summary>A script gets levels of its own: every role starts with what its categories give it, so nobody gains or loses it.</summary>
    public void GiveOwn(DeviceScript s)
    {
        lock (gate)
        {
            var f = Fresh();
            foreach (var r in f.Roles.Where(r => r.Id != Admin))
            {
                r.ScriptOwn[s.Id] = ScriptAccess.InCategories(r, s.Categories);
            }
            Save(f);
        }
    }

    /// <summary>Why someone can't put a script back to its categories, or null: every role it changes must be one they manage, with no level above their own for the script.
    /// raises: whether it gives any role more than it has now, which needs Confirm it's you.</summary>
    public (string? Problem, bool Raises) Back(DeviceScript s, Who by)
    {
        lock (gate)
        {
            var f = Fresh();
            var makers = Mine(f, by);
            var top = ScriptBest(makers, s);
            var raises = false;
            for (var i = 0; i < f.Roles.Count; i++)
            {
                var r = f.Roles[i];
                var (was, now) = (ScriptAccess.Of(r, s), ScriptAccess.InCategories(r, s.Categories));
                if (r.Id == Admin || was == now)
                {
                    continue;
                }
                if (!Manages(f, by, i) || top < Math.Max(was, now))
                {
                    return ($"Going back to its categories changes {r.Name}'s level for {s.Name}, which your roles cannot change.", false);
                }
                raises |= now > was;
            }
            return (null, raises);
        }
    }

    /// <summary>A script follows its categories again, or was deleted: its own levels leave every role.</summary>
    public void ForgetScript(string id)
    {
        lock (gate)
        {
            var f = Fresh();
            if (f.Roles.Count(r => r.ScriptOwn.Remove(id)) > 0)
            {
                Save(f);
            }
        }
    }

    /// <summary>Sets one role's level for a script of its own, from the script's panel: a role they manage, and only up to their own level for the script. Null when it is set.</summary>
    public string? SetOwn(string id, DeviceScript s, int level, Who by)
    {
        lock (gate)
        {
            var f = Fresh();
            var index = f.Roles.FindIndex(r => r.Id == id);
            if (index < 0)
            {
                return "The role no longer exists.";
            }
            var role = f.Roles[index];
            if (role.Id == Admin)
            {
                return "The Administrator role always views, runs, edits and deletes every script.";
            }
            if (!s.Own)
            {
                return $"{s.Name} follows its categories. Give it levels of its own first.";
            }
            if (!Manages(f, by, index))
            {
                return $"Only someone in a higher tier than {role.Name} can change this role.";
            }
            if (level is < ScriptAccess.None or > ScriptAccess.Delete)
            {
                return "Select a level from No access to View, run, edit and delete.";
            }
            var top = ScriptBest(Mine(f, by), s);
            if (top < Math.Max(level, ScriptAccess.Of(role, s)))
            {
                return $"You can set a level for {s.Name} only up to your own roles' level for it ({ScriptAccess.LevelNames[top]}).";
            }
            role.ScriptOwn[s.Id] = level;
            Save(f);
            return null;
        }
    }

    // A group and the groups it is inside, nearest first, from the list of them.
    private static List<string> Chain(IReadOnlyList<DeviceGroup> groups, string id)
    {
        List<string> chain = [];
        for (var g = groups.FirstOrDefault(x => x.Id == id); g is not null && !chain.Contains(g.Id); g = groups.FirstOrDefault(x => x.Id == g.Parent))
        {
            chain.Add(g.Id);
        }
        return chain;
    }

    /// <summary>Roles whose members someone may not change in AD: every role at or above their tier, their own included. Resetting such a password or joining such a group would hand over the role. User never counts. Only current assignments.</summary>
    public IReadOnlyList<Role> Outranking(Who by)
    {
        lock (gate)
        {
            var f = Fresh();
            var mine = Mine(f, by);
            if (mine.Any(r => r.Id == Admin))
            {
                return [];
            }
            var tier = TierOf(mine);
            return [.. f.Roles.Where(r => r.Id != User && r.Tier <= tier).Select(r => new Role { Id = r.Id, Name = r.Name, Tier = r.Tier, Members = [.. r.Members.Where(Active)] })];
        }
    }

    /// <summary>MFA is required for everyone (since 1.1.296, like Datto RMM and NinjaOne): every sign-in takes a code.</summary>
    public bool NeedsMfa(Who who) => true;

    /// <summary>Roles as the page lists them beside a person: id, name and colour.</summary>
    public static IEnumerable<object> Brief(IEnumerable<Role> roles) => roles.Select(r => new { id = r.Id, name = r.Name, color = r.Color });

    /// <summary>True if someone may sign in: AD accounts must be in a role (User counts). Local accounts and local admins always may.</summary>
    public bool CanSignIn(Who who)
    {
        if (who.Source != SignIn.Directory)
        {
            return true;
        }
        lock (gate)
        {
            return Fresh().Roles.Any(r => r.Members.Any(m => Active(m) && Matches(m, who)));
        }
    }

    /// <summary>The groups in roles: the ones a sign-in checks the person against.</summary>
    public IReadOnlyList<string> Groups()
    {
        lock (gate)
        {
            return [.. Fresh().Roles.SelectMany(r => r.Members).Where(m => m.Kind == Member.Group && Active(m)).Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <summary>The roles someone may change: every role for an administrator, otherwise those in a lower tier than their own.</summary>
    public IReadOnlySet<string> Managed(Who by)
    {
        lock (gate)
        {
            var f = Fresh();
            return f.Roles.Where((_, i) => Manages(f, by, i)).Select(r => r.Id).ToHashSet();
        }
    }

    /// <summary>Why someone can't change this local account (it's in a role they don't manage), or null.</summary>
    public string? Refuses(string username, Who by)
    {
        lock (gate)
        {
            return Above(Fresh(), username, by) is { } role ? $"{username} has the {role.Name} role. Only someone in a higher tier than {role.Name} can change this account." : null;
        }
    }

    /// <summary>A sign-in, so the people list knows who they are and which groups they were in.</summary>
    public void Seen(Who who, string name)
    {
        lock (gate)
        {
            var f = Fresh();
            var p = f.People.FirstOrDefault(x => x.Source == who.Source && Same(x.Username, who.Username));
            if (p is null)
            {
                p = new Person { Source = who.Source, Username = who.Username };
                f.People.Add(p);
            }
            p.Name = name;
            p.Domain = who.Domain;
            p.Groups = [.. who.Groups];
            p.LastSignIn = DateTime.UtcNow;
            if (f.People.Count > MostPeople)
            {
                f.People = [.. f.People.OrderByDescending(x => x.LastSignIn).Take(MostPeople)];
            }
            Save(f);
        }
    }

    /// <summary>Who a preview is of, from its id ("role:hr", "person:ad:jlee"), or null when there is no such role or person.</summary>
    public Seen? Seen(string id)
    {
        lock (gate)
        {
            var f = Fresh();
            return id.Split(':', 3) switch
            {
                ["role", var role] => f.Roles.Any(r => r.Id == role) ? new(role, null) : null,
                ["person", var source, var username] when f.People.FirstOrDefault(p => p.Source == source && Same(p.Username, username)) is { } p => new(null, new(p.Source, p.Username, p.Domain, p.Groups)),
                ["person", SignIn.Local, var username] when accounts.Find(username) is { } a => new(null, new(SignIn.Local, a.Username, null, [])),
                _ => null,
            };
        }
    }

    /// <summary>What a preview is called: the role's name, or the person's with their highest role.</summary>
    public (string Name, string? Role) NameOf(Seen seen)
    {
        lock (gate)
        {
            var f = Fresh();
            return seen.Person is not { } p ? (f.Roles.First(r => r.Id == seen.Role).Name, null)
                : (f.People.FirstOrDefault(x => x.Source == p.Source && Same(x.Username, p.Username))?.Name is { Length: > 0 } name ? name : p.Username, Mine(f, p)[0].Name);
        }
    }

    /// <summary>Everyone a preview can be of, but the asker: the roles, then the people who signed in and the local accounts, by name.</summary>
    public object Seeable(IEnumerable<string> local, Who me)
    {
        lock (gate)
        {
            var f = Fresh();
            var people = f.People.Select(p => (Who: new Who(p.Source, p.Username, p.Domain, p.Groups), p.Name)).ToList();
            people.AddRange(local.Where(u => !f.People.Any(p => p.Source == SignIn.Local && Same(p.Username, u))).Select(u => (new Who(SignIn.Local, u, null, []), u)));
            return new
            {
                roles = f.Roles.Select(r => new { id = $"role:{r.Id}", name = r.Name }).ToList(),
                people = people.Where(p => p.Who.Source != me.Source || !Same(p.Who.Username, me.Username)).Select(p => new
                {
                    id = $"person:{p.Who.Source}:{p.Who.Username}", name = p.Name.Length > 0 ? p.Name : p.Who.Username, username = p.Who.Username, roles = Mine(f, p.Who).Select(r => $"role:{r.Id}").ToList(),
                }).OrderBy(p => p.name, StringComparer.OrdinalIgnoreCase).ToList(),
            };
        }
    }

    /// <summary>The people kept here, by key (UserKeys.PersonOf).</summary>
    public IReadOnlySet<string> Known()
    {
        lock (gate)
        {
            return Fresh().People.Select(p => UserKeys.PersonOf(new(p.Source, p.Username, null, []))).ToHashSet();
        }
    }

    /// <summary>First-run setup: whoever set it up is Administrator, and User is everyone in AD when AD sign-in is used.</summary>
    public void SetUp(Member admin, Member? everyone)
    {
        lock (gate)
        {
            var f = Defaults();
            admin.Added = DateTime.UtcNow;
            admin.AddedBy = "Setup";
            f.Roles[0].Members.Add(admin);
            if (everyone is not null)
            {
                everyone.Added = DateTime.UtcNow;
                everyone.AddedBy = "Setup";
                f.Roles[^1].Members.Add(everyone);
            }
            Save(f);
        }
    }

    /// <summary>Adds someone to a role on Rabbid Lab's own authority (e.g. --add-admin): no checks, no-op if already in it.</summary>
    public void Grant(string id, Member member)
    {
        lock (gate)
        {
            var f = Fresh();
            if (f.Roles.FirstOrDefault(r => r.Id == id) is not { } role || role.Members.Any(m => m.Kind == member.Kind && Same(m.Name, member.Name)))
            {
                return;
            }
            member.Added = DateTime.UtcNow;
            member.AddedBy ??= Product.Title;
            role.Members.Add(member);
            Save(f);
        }
    }

    /// <summary>Creates a role in a tier below its creator's (tier 1 by default for an administrator), copying another role's permissions (only what the creator may grant) or none.</summary>
    public (Role? Role, string? Problem) Create(string? name, string? about, string? color, string? copy, Who by, int? tier = null, string? make = null)
    {
        lock (gate)
        {
            var f = Fresh();
            if (f.Roles.Count >= MostRoles)
            {
                return (null, $"The limit of {MostRoles} roles has been reached. Delete a role first.");
            }
            var mine = TierOf(Mine(f, by));
            var t = tier ?? Math.Min(2, mine + 1);
            if (mine >= 2)
            {
                return (null, "Your roles do not allow you to create roles.");
            }
            if (t is not (1 or 2) || t <= mine)
            {
                return (null, mine == 0 ? "A new role goes in tier 1 or tier 2. Administrator is the only tier 0 role." : "You can create roles only in a lower tier than your own.");
            }
            var role = new Role { Id = make ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant(), Color = "#6FA8FF", Tier = t };
            if (Describe(f, role, name, about, color) is { } problem)
            {
                return (null, problem);
            }
            if (copy is not null && f.Roles.FirstOrDefault(r => r.Id == copy) is { } from)
            {
                var can = Allowed(f, by);
                // Its levels in the groups come along, each no higher than the maker's own there.
                var makers = Mine(f, by);
                role.Levels = from.Levels.ToDictionary(l => l.Key, l => Math.Min(l.Value, Best(makers, [l.Key])));
                role.NewGroups = Math.Min(from.NewGroups, makers.Any(r => r.Id == Admin) ? DeviceGroups.Remove : makers.Select(r => r.NewGroups).DefaultIfEmpty(DeviceGroups.None).Max());
                // And its levels for the device policies, the same way.
                role.Policies = from.Policies.ToDictionary(l => l.Key, l => Math.Min(l.Value, PolicyBest(makers, l.Key)));
                role.NewPolicies = Math.Min(from.NewPolicies, PolicyNew(makers));
                // And its levels for scripts: each category, every category, and each script of its own.
                role.ScriptCategories = from.ScriptCategories.ToDictionary(l => l.Key, l => Math.Min(l.Value, CategoryBest(makers, l.Key)));
                role.ScriptDefault = Math.Min(ScriptAccess.Default(from), CategoryBest(makers, null));
                role.ScriptOwn = from.ScriptOwn.ToDictionary(l => l.Key, l => Math.Min(l.Value, makers.Select(r => r.Id == Admin ? ScriptAccess.Delete : r.ScriptOwn.GetValueOrDefault(l.Key)).DefaultIfEmpty(ScriptAccess.None).Max()));
                // Its scope comes along, and what the maker's own roles don't cover there is left out.
                role.Scope = from.Id == Admin ? [] : [.. from.Scope];
                role.Permissions = [.. (from.Id == Admin ? Permissions.All : (IEnumerable<string>) from.Permissions).Where(can.Contains)
                    .Where(p => !Permissions.Scoped.Contains(p) || Covers(Reach(f, by, p), role.Scope)).Order()];
            }
            f.Roles.Add(role);
            Arrange(f);
            Save(f);
            return (role, null);
        }
    }

    /// <summary>Changes a role's name, description, colour, permissions, default AD scope, tier, its levels in the groups of computers (levels: every level of its own; groups: the groups there are)
    /// and its levels for the device policies (policies: every level of its own; allPolicies: the policies there are) and for scripts (scriptCategories: the categories set apart; scriptOwn: its level for each script of its own).
    /// Administrator can't be changed, nor User's name or tier. A tier can only be set below the changer's own, and a level only up to the changer's own in that group or for that policy.</summary>
    public string? Change(string id, string? name, string? about, string? color, IReadOnlyCollection<string>? permissions, Who by, IReadOnlyCollection<string>? scope = null, int? tier = null,
        IReadOnlyDictionary<string, int>? levels = null, int? newGroups = null, IReadOnlyList<DeviceGroup>? groups = null,
        IReadOnlyDictionary<string, int>? policies = null, int? newPolicies = null, IReadOnlyList<DevicePolicy>? allPolicies = null,
        IReadOnlyDictionary<string, int>? scriptCategories = null, int? scriptDefault = null, IReadOnlyDictionary<string, int>? scriptOwn = null, IReadOnlyList<string>? categories = null,
        IReadOnlyList<DeviceScript>? scripts = null)
    {
        lock (gate)
        {
            var f = Fresh();
            var index = f.Roles.FindIndex(r => r.Id == id);
            if (index < 0)
            {
                return "The role no longer exists.";
            }
            var role = f.Roles[index];
            if (role.Id == Admin)
            {
                return "The Administrator role always has every permission and cannot be changed. Only its members can be changed.";
            }
            if (!Manages(f, by, index))
            {
                return $"Only someone in a higher tier than {role.Name} can change this role.";
            }
            if (role.Id == User && name is not null && name.Trim() != role.Name)
            {
                return "The User role cannot be renamed. It applies to everyone who signs in.";
            }
            if (tier is { } t && t != role.Tier)
            {
                if (role.Id == User)
                {
                    return "The User role is always tier 2.";
                }
                if (t is not (1 or 2))
                {
                    return "A role goes in tier 1 or tier 2. Administrator is the only tier 0 role.";
                }
                if (t <= TierOf(Mine(f, by)))
                {
                    return "You can put a role only in a lower tier than your own.";
                }
            }
            var copy = new Role { Id = role.Id, Name = role.Name, About = role.About, Color = role.Color };
            if (Describe(f, copy, name ?? role.Name, about ?? role.About, color ?? role.Color) is { } problem)
            {
                return problem;
            }
            var allows = role.Permissions;
            if (permissions is not null)
            {
                permissions = Permissions.Complete(permissions); // Approve new computers brings View new computers with it
                if (permissions.FirstOrDefault(p => !Permissions.All.Contains(p)) is { } unknown)
                {
                    return $"The permission {unknown} does not exist.";
                }
                // Nobody gives or takes away what they can't do themselves.
                var mine = Allowed(f, by);
                var changed = permissions.Except(role.Permissions).Concat(role.Permissions.Except(permissions));
                if (changed.FirstOrDefault(p => !mine.Contains(p)) is { } beyond)
                {
                    return $"You can only grant permissions your own roles have. Your roles do not allow you to {PermissionName(beyond).ToLowerInvariant()}.";
                }
                allows = [.. permissions.Distinct().Order()];
            }
            var places = role.Scope;
            if (scope is not null)
            {
                places = Tidy(scope);
                if (places.FirstOrDefault(d => !IsDn(d)) is { } not)
                {
                    return $"{not} is not an OU in Active Directory.";
                }
                if (places.Count > MostPlaces)
                {
                    return $"A role's scope can include up to {MostPlaces} OUs.";
                }
            }
            // Nor a wider scope: what the role does in Active Directory stays inside what their own roles cover.
            var moved = places.Count != role.Scope.Count || places.Except(role.Scope, StringComparer.OrdinalIgnoreCase).Any();
            if (allows.Where(Permissions.Scoped.Contains).Any(p => (moved || !role.Permissions.Contains(p)) && !Covers(Reach(f, by, p), places)))
            {
                return "This role's scope cannot go beyond the scope of your own roles in Active Directory.";
            }
            // Nor a level in a group above their own there, given or taken away.
            if (levels is not null || newGroups is not null)
            {
                var all = groups ?? [];
                if (levels?.FirstOrDefault(l => all.All(g => g.Id != l.Key) || l.Value is < DeviceGroups.None or > DeviceGroups.Remove) is { Key: not null } bad)
                {
                    return all.Any(g => g.Id == bad.Key) ? "Select a level from No access to View, run, change and remove." : "One of the groups no longer exists. Open the role again.";
                }
                if (newGroups is < DeviceGroups.None or > DeviceGroups.Remove)
                {
                    return "Select a level from No access to View, run, change and remove.";
                }
                var next = new Role { Id = role.Id, Levels = levels is null ? new(role.Levels) : new(levels), NewGroups = newGroups ?? role.NewGroups };
                var makers = Mine(f, by);
                var admin = makers.Any(r => r.Id == Admin);
                foreach (var g in all)
                {
                    var chain = Chain(all, g.Id);
                    var (was, now) = (LevelIn(role, chain), LevelIn(next, chain));
                    if (was != now && Best(makers, chain) < Math.Max(was, now))
                    {
                        return $"You can set a level in {g.Name} only up to your own roles' level there ({DeviceGroups.LevelNames[Best(makers, chain)]}).";
                    }
                }
                if (next.NewGroups != role.NewGroups && !admin && makers.Select(r => r.NewGroups).DefaultIfEmpty(DeviceGroups.None).Max() < Math.Max(next.NewGroups, role.NewGroups))
                {
                    return "You can set the level for new groups only up to your own roles' level for new groups.";
                }
                (role.Levels, role.NewGroups) = (next.Levels, next.NewGroups);
            }
            // Nor a level for a device policy above their own for it.
            if (policies is not null || newPolicies is not null)
            {
                var all = allPolicies ?? [];
                if (policies?.FirstOrDefault(l => all.All(p => p.Id != l.Key) || l.Value is < DevicePolicies.None or > DevicePolicies.Delete) is { Key: not null } bad)
                {
                    return all.Any(p => p.Id == bad.Key) ? "Select a level from No access to View, edit and delete." : "One of the device policies no longer exists. Open the role again.";
                }
                if (newPolicies is < DevicePolicies.None or > DevicePolicies.Delete)
                {
                    return "Select a level from No access to View, edit and delete.";
                }
                var next = new Role { Id = role.Id, Policies = policies is null ? new(role.Policies) : new(policies), NewPolicies = newPolicies ?? role.NewPolicies };
                var makers = Mine(f, by);
                foreach (var p in all)
                {
                    var (was, now) = (PolicyLevel(role, p.Id), PolicyLevel(next, p.Id));
                    if (was != now && PolicyBest(makers, p.Id) < Math.Max(was, now))
                    {
                        return $"You can set a level for {p.Name} only up to your own roles' level for it ({DevicePolicies.LevelNames[PolicyBest(makers, p.Id)]}).";
                    }
                }
                if (next.NewPolicies != role.NewPolicies && PolicyNew(makers) < Math.Max(next.NewPolicies, role.NewPolicies))
                {
                    return "You can set the level for new policies only up to your own roles' level for new policies.";
                }
                (role.Policies, role.NewPolicies) = (next.Policies, next.NewPolicies);
            }
            // Nor a level for scripts above their own for that category or script.
            if (scriptCategories is not null || scriptDefault is not null || scriptOwn is not null)
            {
                var next = Next(role, scriptCategories, scriptDefault, scriptOwn, scripts ?? []);
                if (ScriptProblem(Mine(f, by), role, next, categories ?? [], scripts ?? []) is { } beyondScripts)
                {
                    return beyondScripts;
                }
                (role.ScriptCategories, role.ScriptDefault, role.ScriptOwn) = (next.ScriptCategories, next.ScriptDefault, next.ScriptOwn);
            }
            role.Permissions = allows;
            role.Scope = places;
            role.Name = copy.Name;
            role.About = copy.About;
            role.Color = copy.Color;
            role.Tier = tier ?? role.Tier;
            Arrange(f);
            Save(f);
            return null;
        }
    }

    public string? Delete(string id, Who by)
    {
        lock (gate)
        {
            var f = Fresh();
            var index = f.Roles.FindIndex(r => r.Id == id);
            if (index < 0)
            {
                return "The role no longer exists.";
            }
            if (id is Admin or User)
            {
                return $"{f.Roles[index].Name} is a built-in role and cannot be deleted.";
            }
            if (!Manages(f, by, index))
            {
                return $"Only someone in a higher tier than {f.Roles[index].Name} can delete this role.";
            }
            f.Roles.RemoveAt(index);
            Save(f);
            return null;
        }
    }

    /// <summary>Assigns a role to an AD group or user, a local account, or everyone in AD, with where its AD tasks apply (OUs, or none for everywhere), until when (null = never) and why. Scope can't exceed the assigner's own.</summary>
    public string? AddMember(string id, string? kind, string? name, string? display, Who by, IReadOnlyCollection<string>? scope = null, DateTime? ends = null, string? reason = null)
    {
        lock (gate)
        {
            var f = Fresh();
            var index = f.Roles.FindIndex(r => r.Id == id);
            if (index < 0)
            {
                return "The role no longer exists.";
            }
            var role = f.Roles[index];
            if (!Manages(f, by, index))
            {
                return $"Only someone in a higher tier than {role.Name} can give this role.";
            }
            var n = kind == Member.Everyone ? "ad" : name?.Trim() ?? "";
            if (kind is not (Member.Group or Member.Person or Member.Local or Member.Everyone) || n.Length is 0 or > 256)
            {
                return "Select a group, user or local account to add.";
            }
            if (kind == Member.Local && accounts.Find(n) is null)
            {
                return $"The local account {n} does not exist.";
            }
            if (role.Members.Any(m => m.Kind == kind && Same(m.Name, n)))
            {
                var words = Words(kind, n);
                return $"{(kind == Member.Person ? words : char.ToUpperInvariant(words[0]) + words[1..])} is already a member of {role.Name}.";
            }
            var m = new Member { Kind = kind, Name = n, Display = display?.Trim() is { Length: > 0 } d ? d : null, Added = Now, AddedBy = by.Username };
            if (Assign(f, role, m, by, scope ?? [], ends, reason) is { } problem)
            {
                return problem;
            }
            role.Members.Add(m);
            Save(f);
            return null;
        }
    }

    /// <summary>Changes where an assignment works, when it ends and why; the same checks as giving it.</summary>
    public string? EditMember(string id, string? kind, string? name, Who by, IReadOnlyCollection<string>? scope, DateTime? ends, string? reason)
    {
        lock (gate)
        {
            var f = Fresh();
            var index = f.Roles.FindIndex(r => r.Id == id);
            if (index < 0)
            {
                return "The role no longer exists.";
            }
            var role = f.Roles[index];
            if (!Manages(f, by, index))
            {
                return $"Only someone in a higher tier than {role.Name} can change who has this role.";
            }
            if (role.Members.FirstOrDefault(x => x.Kind == kind && Same(x.Name, name)) is not { } m)
            {
                return "This assignment no longer exists.";
            }
            var copy = new Member { Kind = m.Kind, Name = m.Name };
            if (Assign(f, role, copy, by, scope ?? [], ends, reason) is { } problem)
            {
                return problem;
            }
            if (role.Id == Admin && copy.Ends is not null && role.Members.Count(x => x != m && Active(x) && x.Ends is null) == 0)
            {
                return "The Administrator role must keep someone without an end date.";
            }
            (m.Scope, m.Ends, m.Reason) = (copy.Scope, copy.Ends, copy.Reason);
            Save(f);
            return null;
        }
    }

    // Validates and sets an assignment's scope, end and reason: OUs only, within the assigner's own reach (a scoped assigner must name OUs), end within 5 years. Returns why not, or null.
    private string? Assign(RolesFile f, Role role, Member m, Who by, IReadOnlyCollection<string> scope, DateTime? ends, string? reason)
    {
        var places = Tidy(scope);
        if (places.FirstOrDefault(d => !IsDn(d)) is { } not)
        {
            return $"{not} is not an OU in Active Directory.";
        }
        if (places.Count > MostPlaces)
        {
            return $"An assignment can cover up to {MostPlaces} OUs.";
        }
        var effective = places.Count > 0 ? places : role.Scope;
        if (role.Id != Admin && role.Permissions.Where(Permissions.Scoped.Contains).Any(p => !Covers(Reach(f, by, p), effective)))
        {
            return "This assignment can't reach further in Active Directory than your own roles do. Select OUs inside your own.";
        }
        if (ends is { } e)
        {
            var when = DateTime.SpecifyKind(e, DateTimeKind.Utc);
            if (when <= Now || when > Now.AddYears(5))
            {
                return "Select an end date in the next five years.";
            }
            ends = when;
        }
        var why = reason?.Trim() ?? "";
        if (why.Length > 300)
        {
            return "The reason can be up to 300 characters.";
        }
        (m.Scope, m.Ends, m.Reason) = (places, ends, why.Length > 0 ? why : null);
        return null;
    }

    public string? RemoveMember(string id, string? kind, string? name, Who by)
    {
        lock (gate)
        {
            var f = Fresh();
            var index = f.Roles.FindIndex(r => r.Id == id);
            if (index < 0)
            {
                return "The role no longer exists.";
            }
            var role = f.Roles[index];
            if (!Manages(f, by, index))
            {
                return $"Only someone in a higher tier than {role.Name} can take this role away.";
            }
            var member = role.Members.FirstOrDefault(m => m.Kind == kind && Same(m.Name, name));
            if (member is null)
            {
                return "This member is no longer in the role.";
            }
            if (role.Id == Admin && role.Members.Count == 1)
            {
                return "The Administrator role must have at least one member. Add another member first.";
            }
            role.Members.Remove(member);
            Save(f);
            return null;
        }
    }

    /// <summary>Removes a local account (via remove, which may refuse) unless it is the only administrator, and drops it from every role.</summary>
    public string? Forget(string username, Who by, Func<string?> remove)
    {
        lock (gate)
        {
            var f = Fresh();
            if (Above(f, username, by) is { } above)
            {
                return $"{username} has the {above.Name} role. Only someone in a higher tier than {above.Name} can remove this account.";
            }
            var admins = f.Roles[0].Members;
            if (admins.Count == 1 && admins[0].Kind == Member.Local && Same(admins[0].Name, username))
            {
                return $"{username} is the only member of the Administrator role. Add another member first.";
            }
            if (remove() is { } problem)
            {
                return problem;
            }
            foreach (var r in f.Roles)
            {
                r.Members.RemoveAll(m => m.Kind == Member.Local && Same(m.Name, username));
            }
            f.People.RemoveAll(p => p.Source == SignIn.Local && Same(p.Username, username));
            Save(f);
            return null;
        }
    }

    /// <summary>The words for a member, such as "the group Help Desk"; a person by name.</summary>
    public static string Words(string? kind, string? name, string? display = null) => kind switch
    {
        Member.Group => $"the group {name}",
        Member.Local => $"the local account {name}",
        Member.Everyone => "everyone in Active Directory",
        _ => display is { Length: > 0 } ? $"{display} ({name})" : name ?? "",
    };

    /// <summary>A permission's name as the page shows it, or its key.</summary>
    public static string PermissionName(string key) => Permissions.Shown().SelectMany(p => p.Actions).FirstOrDefault(a => a.Key == key)?.Name ?? key;

    /// <summary>The first role this local account is in that someone doesn't manage, or null.</summary>
    private Role? Above(RolesFile f, string username, Who by) =>
        f.Roles.Where((r, i) => r.Members.Any(m => m.Kind == Member.Local && Same(m.Name, username) && Active(m)) && !Manages(f, by, i)).FirstOrDefault();

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Whether an assignment still counts: it has no end, or its end hasn't come.</summary>
    private bool Active(Member m) => m.Ends is not { } e || e > Now;

    /// <summary>The highest tier among roles (the lowest number); 2 with none but User.</summary>
    private static int TierOf(IEnumerable<Role> roles) => roles.Select(r => r.Tier).DefaultIfEmpty(2).Min();

    private List<Role> Mine(RolesFile f, Who who)
    {
        if (who.As is { } seen)
        {
            return seen.Person is { } person ? Mine(f, person) : [.. f.Roles.Where(r => r.Id == User || r.Id == seen.Role)];
        }
        if (who.Source.Length == 0)
        {
            return [];
        }
        return [.. f.Roles.Where(r => r.Id == User || (r.Id == Admin && who.Source == SignIn.Windows) || r.Members.Any(m => Active(m) && Matches(m, who)))];
    }

    // The assignments that give someone a role. For a role that is previewed, every one of them.
    private IEnumerable<Member> Through(Role r, Who who) => r.Members.Where(m => Active(m) && (who.As is { Role: not null } || Matches(m, who.As?.Person ?? who)));

    private IReadOnlySet<string> Allowed(RolesFile f, Who who)
    {
        var mine = Mine(f, who);
        var can = mine.Any(r => r.Id == Admin) ? Permissions.All.ToHashSet() : mine.SelectMany(r => r.Permissions).ToHashSet();
        if (mine.Any(ScriptAccess.RunsAny))
        {
            can.Add(Permissions.ScriptsRun);
        }
        return can;
    }

    /// <summary>Whether a role allows a permission. Run scripts comes from its levels for scripts, not from the list.</summary>
    private static bool Grants(Role r, string permission) => r.Permissions.Contains(permission) || (permission == Permissions.ScriptsRun && ScriptAccess.RunsAny(r));

    // Each assignment of a role that allows it covers its own OUs (or the role's default). One that covers everywhere makes it everywhere. User covers what its role says.
    private IReadOnlyList<string>? Reach(RolesFile f, Who who, string permission)
    {
        var mine = Mine(f, who);
        if (mine.Any(r => r.Id == Admin))
        {
            return null;
        }
        var scopes = mine.Where(r => r.Permissions.Contains(permission))
            .SelectMany(r => r.Id == User ? [r.Scope] : Through(r, who).Select(m => m.Scope.Count > 0 ? m.Scope : r.Scope).DefaultIfEmpty(r.Scope)).ToList();
        return scopes.Any(s => s.Count == 0) ? null : Tidy(scopes.SelectMany(s => s));
    }

    /// <summary>Whether a reach (null is everywhere) takes in every OU of a scope (none is everywhere).</summary>
    private static bool Covers(IReadOnlyList<string>? reach, IReadOnlyCollection<string> scope) =>
        reach is null || (scope.Count > 0 && scope.All(s => reach.Any(r => Ldap.Under(s, r))));

    /// <summary>OUs without repeats, and without the ones inside another on the list.</summary>
    private static List<string> Tidy(IEnumerable<string> dns)
    {
        var all = dns.Select(d => d?.Trim() ?? "").Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return [.. all.Where(d => !all.Any(o => !Same(o, d) && Ldap.Under(d, o)))];
    }

    private static bool IsDn(string dn) =>
        dn.Length <= 1024 && Ldap.Split(dn) is { Count: > 0 } parts && parts.All(p => p.IndexOf('=') > 0) && parts[^1].StartsWith("DC=", StringComparison.OrdinalIgnoreCase);

    // An administrator manages every role; anyone else only roles in a lower tier than their own highest.
    private bool Manages(RolesFile f, Who by, int index)
    {
        var mine = Mine(f, by);
        return mine.Any(r => r.Id == Admin) || TierOf(mine) < f.Roles[index].Tier;
    }

    // Administrator first, then the roles by tier and name, User last.
    private static void Arrange(RolesFile f)
    {
        var admin = f.Roles.First(r => r.Id == Admin);
        var user = f.Roles.First(r => r.Id == User);
        f.Roles = [admin, .. f.Roles.Where(r => r.Id is not (Admin or User)).OrderBy(r => r.Tier).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase), user];
    }

    private static bool Matches(Member m, Who who) => m.Kind switch
    {
        Member.Everyone => who.Source == SignIn.Directory,
        Member.Group => who.Source == SignIn.Directory && who.Groups.Any(g => Same(g, m.Name)),
        Member.Person => who.Source == SignIn.Directory && Same(m.Name, who.Username),
        Member.Local => who.Source == SignIn.Local && Same(m.Name, who.Username),
        _ => false,
    };

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks and sets a role's name, what it's for and its colour. Why not, or null.</summary>
    private static string? Describe(RolesFile f, Role role, string? name, string? about, string? color)
    {
        var n = name?.Trim() ?? "";
        if (n.Length is 0 or > 40)
        {
            return "Enter a role name of up to 40 characters.";
        }
        if (f.Roles.Any(r => r.Id != role.Id && Same(r.Name, n)))
        {
            return $"A role named {n} already exists.";
        }
        var a = about?.Trim() ?? "";
        if (a.Length > 160)
        {
            return "The description can be up to 160 characters.";
        }
        var c = color?.Trim() ?? role.Color;
        if (!Colour().IsMatch(c))
        {
            return "Select one of the colours.";
        }
        role.Name = n;
        role.About = a;
        role.Color = c.ToUpperInvariant();
        return null;
    }

    private static RolesFile Defaults() => new()
    {
        Version = Current,
        Roles =
        [
            new Role { Id = Admin, Name = "Administrator", About = "All permissions, including access management. The only tier 0 role.", Color = "#FF6A45", Tier = 0 },
            new Role { Id = User, Name = "User", About = "Assigned to everyone who signs in. Always tier 2.", Color = "#8A8FA8", Tier = 2, Permissions = [.. Permissions.Basic] },
        ],
    };

    /// <summary>Builds roles from the accounts: local admins and the admins group go in Administrator, the users group (or everyone) in User. Only a pre-roles install (legacy) treats no admins group as everyone is an administrator.</summary>
    private RolesFile Rebuild(bool legacy)
    {
        var f = Defaults();
        var now = DateTime.UtcNow;
        Member Add(Role r, string kind, string name)
        {
            var m = new Member { Kind = kind, Name = name, Added = now, AddedBy = Product.Title };
            r.Members.Add(m);
            return m;
        }
        foreach (var a in accounts.List().Where(a => a.Role != User))
        {
            Add(f.Roles[0], Member.Local, a.Username);
        }
        if (accounts.Directory is { } d)
        {
            if (d.AdminGroup.Trim().Length > 0)
            {
                Add(f.Roles[0], Member.Group, d.AdminGroup.Trim());
            }
            else if (legacy)
            {
                Add(f.Roles[0], Member.Everyone, "ad");
            }
            if (d.Group.Trim().Length > 0)
            {
                Add(f.Roles[^1], Member.Group, d.Group.Trim());
            }
            else
            {
                Add(f.Roles[^1], Member.Everyone, "ad");
            }
        }
        return f;
    }

    /// <summary>The roles as they are now. A file with no roles in it is made again from the accounts.</summary>
    private RolesFile Fresh()
    {
        var f = file.Read();
        if (f.Roles.Count == 0)
        {
            // Only an install that never had roles migrates from its old settings. A lost roles.json makes nobody an administrator.
            var legacy = !accounts.HasRoles && !file.Exists;
            f.Roles = Rebuild(legacy).Roles;
            f.Version = Current;
            if (accounts.SetUp)
            {
                if (!legacy)
                {
                    folder.Log.LogWarning("roles.json was missing or unreadable, so the built-in roles were made again from the accounts. Check who is in each role; add an administrator with --add-admin if nobody is");
                }
                Save(f);
            }
        }
        else if (!ReferenceEquals(f, seen))
        {
            Repair(f);
            if (Upgrade(f) && accounts.SetUp)
            {
                file.Save(f);
            }
            if (accounts.SetUp)
            {
                accounts.NoteRoles();
            }
        }
        seen = f;
        return f;
    }

    /// <summary>Enforces Administrator first in tier 0, User last in tier 2, and every other role in tier 1 or 2, whatever the file says.</summary>
    private static void Repair(RolesFile f)
    {
        var defaults = Defaults();
        var admin = f.Roles.FirstOrDefault(r => r.Id == Admin) ?? defaults.Roles[0];
        var user = f.Roles.FirstOrDefault(r => r.Id == User) ?? defaults.Roles[1];
        (admin.Tier, user.Tier) = (0, 2);
        f.Roles = [admin, .. f.Roles.Where(r => r.Id is not (Admin or User)), user];
        foreach (var r in f.Roles.Where(r => r.Id is not (Admin or User) && r.Tier is not (1 or 2)))
        {
            r.Tier = 1;
        }
        Arrange(f);
    }

    /// <summary>Upgrades a file from before a permission was split so nobody loses access. Returns whether anything changed.</summary>
    private static bool Upgrade(RolesFile f)
    {
        if (f.Version >= Current)
        {
            return false;
        }
        foreach (var r in f.Roles.Where(r => r.Permissions.Contains(Permissions.AdChange)))
        {
            r.Permissions = [.. r.Permissions.Union(Permissions.WasChange).Order()];
        }
        // v3: Group Policy is domain-wide. Full access for roles that set up the AD account, view for roles that see all of AD.
        foreach (var r in f.Roles.Where(_ => f.Version < 3))
        {
            var add = r.Permissions.Contains(Permissions.AdConnect) ? Permissions.Gpo
                : r.Permissions.Contains(Permissions.AdView) && r.Scope.Count == 0 ? [Permissions.GpoView] : [];
            r.Permissions = [.. r.Permissions.Union(add).Order()];
        }
        // Install apps came after: roles that run scripts on computers could install an app that way already.
        foreach (var r in f.Roles.Where(r => f.Version < 4 && (r.Permissions.Contains(Permissions.ScriptsRun) || r.Permissions.Contains(Permissions.ScriptsEdit))))
        {
            r.Permissions = [.. r.Permissions.Union([Permissions.SeatsInstalls]).Order()];
        }
        // v5: Network. Roles that see computers can view it; roles that change Devices settings can scan and configure it.
        foreach (var r in f.Roles.Where(_ => f.Version < 5))
        {
            var add = new List<string>();
            if (r.Permissions.Contains(Permissions.SeatsView))
            {
                add.Add(Permissions.NetworkView);
            }
            if (r.Permissions.Contains(Permissions.SeatsSettings))
            {
                add.AddRange([Permissions.NetworkView, Permissions.NetworkScan, Permissions.NetworkSettings]);
            }
            r.Permissions = [.. r.Permissions.Union(add).Order()];
        }
        // v6: tiers. Every role between Administrator and User becomes tier 1 (Repair), and a role's scope moves onto each of its assignments.
        foreach (var r in f.Roles.Where(r => f.Version < 6 && r.Id is not (Admin or User) && r.Scope.Count > 0))
        {
            foreach (var m in r.Members.Where(m => m.Scope.Count == 0))
            {
                m.Scope = [.. r.Scope];
            }
            r.Scope = [];
        }
        // v7: new computers. Roles that saw computers saw the pending ones too, and still do. Roles that could remove a computer can reject and decommission one, which each do less.
        foreach (var r in f.Roles.Where(_ => f.Version < 7))
        {
            var add = new List<string>();
            if (r.Permissions.Contains(Permissions.SeatsView) || r.Permissions.Contains(Permissions.SeatsApprove))
            {
                add.Add(Permissions.SeatsNew);
            }
            if (r.Permissions.Contains(Permissions.SeatsRemove))
            {
                add.AddRange([Permissions.SeatsNew, Permissions.SeatsReject, Permissions.SeatsDecommission]);
            }
            r.Permissions = [.. r.Permissions.Union(add).Order()];
        }
        // v8: fields. Roles that change the Devices settings make the fields and fill them in. Nobody sees a secret one until a role is let to.
        foreach (var r in f.Roles.Where(r => f.Version < 8 && r.Permissions.Contains(Permissions.SeatsSettings)))
        {
            r.Permissions = [.. r.Permissions.Union([Permissions.SeatsFields, Permissions.SeatsFieldsManage]).Order()];
        }
        // v9: groups replace computer tiers. A role keeps what it did: everything its permissions allow where its tier worked (tier 2 is Workstations; computers someone put in tier 1 are in a group of their own),
        // and View where it only saw computers (tier 0 is Servers). A group made later starts with nobody in it but Administrator.
        foreach (var r in f.Roles.Where(_ => f.Version < 9))
        {
            if (r.Permissions.Remove("seats.tiers"))
            {
                r.Permissions = [.. r.Permissions.Append(Permissions.SeatsGroups).Order()];
            }
            if (r.Id != Admin)
            {
                r.Levels = new() { [DeviceGroups.Servers] = DeviceGroups.View, [DeviceGroups.WasTierOne] = r.Tier <= 1 ? DeviceGroups.Remove : DeviceGroups.View, [DeviceGroups.Workstations] = DeviceGroups.Remove };
                r.NewGroups = DeviceGroups.None;
            }
        }
        // v10: device policies. What a policy holds was in the Devices settings, so the roles that change those view and edit every policy, and the ones made later. Deleting one is given by hand.
        foreach (var r in f.Roles.Where(r => f.Version < 10 && r.Id != Admin && r.Permissions.Contains(Permissions.SeatsSettings)))
        {
            r.NewPolicies = DevicePolicies.Edit;
        }
        // v12: Jobs. Roles that manage device workflows could already put steps on a schedule, so they manage jobs too.
        foreach (var r in f.Roles.Where(r => f.Version < 12 && r.Permissions.Contains(Permissions.Workflows)))
        {
            r.Permissions = [.. r.Permissions.Union([Permissions.JobsView, Permissions.JobsManage]).Order()];
        }
        // v13: panic mode was taken out, and its permission with it.
        foreach (var r in f.Roles.Where(_ => f.Version < 13))
        {
            r.Permissions.Remove("access.panic");
        }
        // v14: script categories. A role that ran scripts runs every one (Run, its level for every category); one that managed them views, runs, edits and deletes every one.
        // Run scripts is no longer a permission: a role has it when a level of its own lets it run a script.
        foreach (var r in f.Roles.Where(_ => f.Version < 14))
        {
            if (r.Id != Admin)
            {
                r.ScriptDefault = r.Permissions.Contains(Permissions.ScriptsEdit) ? ScriptAccess.Delete : r.Permissions.Contains(Permissions.ScriptsRun) ? ScriptAccess.Run : r.ScriptDefault;
            }
            r.Permissions.Remove(Permissions.ScriptsRun);
        }
        f.Version = Current;
        return true;
    }

    private void Save(RolesFile f)
    {
        file.Save(f);
        seen = f;
        accounts.NoteRoles();
    }
}
