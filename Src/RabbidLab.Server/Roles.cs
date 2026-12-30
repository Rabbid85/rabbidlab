using System.Security.Claims;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>who may do what, in roles.json. Someone gets everything their roles allow, each in the OUs it was given for</summary>
public sealed partial class Roles(DataFolder folder, Accounts accounts, TimeProvider clock)
{
    public const string Admin = "admin";
    public const string User = "user";

    // --add-admin writes it while the service runs
    private readonly JsonFile<RolesFile> store = folder.Json<RolesFile>("roles.json", JsonStyle.Indented, watch: true);
    private RolesFile? lastRead;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private T Read<T>(Func<RolesFile, T> read)
    {
        lock (store.Gate)
        {
            return read(Fresh());
        }
    }

    private T ReadMine<T>(Who who, Func<List<Role>, T> read) => Read(file => read(Mine(file, who)));

    private void Save(RolesFile file)
    {
        store.Save(file);
        lastRead = file;
        accounts.NoteRoles();
    }

    /// <summary>a copy of the whole file</summary>
    public RolesFile Snapshot() =>
        Read(file => JsonSerializer.Deserialize<RolesFile>(JsonSerializer.Serialize(file, JsonStyle.Indented), JsonStyle.Indented)!);

    /// <summary>the roles made here, for a company template</summary>
    public IReadOnlyList<Role> Made() => [.. InOrder(Snapshot().Roles)];

    /// <summary>someone's roles, highest first. Everyone signed in has User, a Windows administrator has Administrator</summary>
    public IReadOnlyList<Role> Of(Who who) => ReadMine(who, mine => mine);

    /// <summary>every permission someone has</summary>
    public IReadOnlySet<string> Allowed(Who who) => ReadMine(who, Allowed);

    public bool Can(ClaimsPrincipal user, string permission) =>
        user.Identity?.IsAuthenticated == true && Allowed(Who.Of(user)).Contains(permission);

    public bool IsAdmin(Who who) => ReadMine(who, HasAdmin);

    /// <summary>their roles and the assignments behind each, none for User or for a Windows administrator</summary>
    public IReadOnlyList<(Role Role, IReadOnlyList<Member> Through)> Held(Who who) =>
        ReadMine(who, mine => mine.ConvertAll(role => (role.Copy(), (IReadOnlyList<Member>) [.. Through(role, who)])));

    /// <summary>a copy of one role</summary>
    public Role? Find(string id) => Read(file => file.Roles.Find(role => role.Id == id)?.Copy());

    /// <summary>the OUs a permission covers for someone, null is everywhere</summary>
    public IReadOnlyList<string>? Reach(Who who, string permission) => Read(file => Reach(file, who, permission));

    private static bool HasAdmin(IEnumerable<Role> roles) => roles.Any(role => role.Id == Admin);

    // 2 when they only have User
    private static int TierOf(IEnumerable<Role> roles) => roles.Select(role => role.Tier).DefaultIfEmpty(2).Min();

    private List<Role> Mine(RolesFile file, Who who)
    {
        if (who.As?.Person is { } person)
        {
            return Mine(file, person);
        }
        if (who.As is { } preview)
        {
            return file.Roles.FindAll(role => role.Id == User || role.Id == preview.Role);
        }
        if (who.Source.Length == 0)
        {
            return [];
        }

        return file.Roles.FindAll(role =>
            role.Id == User
            || (role.Id == Admin && who.Source == SignIn.Windows)
            || role.Members.Any(member => IsActive(member) && Matches(member, who)));
    }

    // a previewed role counts every assignment it has
    private IEnumerable<Member> Through(Role role, Who who)
    {
        var isRolePreview = who.As is { Role: not null };
        var person = who.As?.Person ?? who;
        return role.Members.Where(member => IsActive(member) && (isRolePreview || Matches(member, person)));
    }

    private static IReadOnlySet<string> Allowed(List<Role> mine)
    {
        var allowed = HasAdmin(mine) ? Permissions.All.ToHashSet() : mine.SelectMany(role => role.Permissions).ToHashSet();
        if (mine.Any(ScriptAccess.RunsAny))
        {
            allowed.Add(Permissions.ScriptsRun);
        }
        return allowed;
    }

    // running scripts comes from the script levels, it's never in the list
    private static bool Grants(Role role, string permission) =>
        role.Permissions.Contains(permission) || (permission == Permissions.ScriptsRun && ScriptAccess.RunsAny(role));

    // one assignment that covers everywhere is enough for everywhere
    private IReadOnlyList<string>? Reach(RolesFile file, Who who, string permission)
    {
        var mine = Mine(file, who);
        if (HasAdmin(mine))
        {
            return null;
        }

        var scopes = mine.Where(role => role.Permissions.Contains(permission)).SelectMany(role => ScopesOf(role, who)).ToList();
        return scopes.Any(scope => scope.Count == 0) ? null : WithoutNested(scopes.SelectMany(scope => scope));
    }

    private IEnumerable<List<string>> ScopesOf(Role role, Who who)
    {
        if (role.Id == User)
        {
            return [role.Scope];
        }
        return Through(role, who)
            .Select(member => member.Scope.Count > 0 ? member.Scope : role.Scope)
            .DefaultIfEmpty(role.Scope);
    }

    // no reach is everywhere, and so is no scope
    private static bool Covers(IReadOnlyList<string>? reach, IReadOnlyCollection<string> scope) =>
        reach is null || (scope.Count > 0 && scope.All(place => reach.Any(ou => Ldap.Under(place, ou))));

    // an OU inside another one on the list adds nothing
    private static List<string> WithoutNested(IEnumerable<string> dns)
    {
        var places = dns.Select(dn => dn?.Trim() ?? "").Where(dn => dn.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return places.FindAll(place => !places.Any(other => !Same(other, place) && Ldap.Under(place, other)));
    }

    private bool IsActive(Member member) => member.Ends is not { } ends || ends > Now;

    private static bool Matches(Member member, Who who) => member.Kind switch
    {
        Member.Everyone => who.Source == SignIn.Directory,
        Member.Group => who.Source == SignIn.Directory && who.Groups.Any(group => Same(group, member.Name)),
        Member.Person => who.Source == SignIn.Directory && Same(member.Name, who.Username),
        Member.Local => who.Source == SignIn.Local && Same(member.Name, who.Username),
        _ => false,
    };

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
