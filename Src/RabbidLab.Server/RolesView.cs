namespace RabbidLab.Server;

/// <summary>what Roles and people reads, and what someone reads about their own roles</summary>
public sealed class RolesView(
    Roles roles,
    Accounts accounts,
    Mfa mfa,
    CompanySignIn company,
    DeviceGroups groups,
    DevicePolicies policies,
    DeviceScripts scripts)
{
    public object Page(Who who)
    {
        var file = roles.Snapshot();
        var mine = roles.Of(who);
        var managed = roles.Managed(who);

        // only accounts of our own domain can sign in with the company
        var live = accounts.Directory is null ? null : company.Live;
        var withCompany = company.People();

        return new
        {
            catalog = Permissions.Shown(),
            scoped = Permissions.Scoped,
            roles = file.Roles.Select(role => RoleRow(role, managed.Contains(role.Id))),
            people = file.People.OrderByDescending(person => person.LastSignIn)
                .Select(person => PersonRow(person, live is not null, withCompany)),
            company = live is null ? null : new
            {
                kind = live.Kind,
                name = CompanySignIn.Name(live.Kind),
                word = CompanySignIn.Word(live.Kind),
                change = mine.Any(role => role.Id == Roles.Admin),
            },
            local = accounts.List().Select(account => new { username = account.Username, created = account.Created }),
            domain = accounts.Directory?.Domain,
            machine = Environment.MachineName,
            windowsAdmins = OperatingSystem.IsWindows(),
            me = new
            {
                username = who.Username,
                source = who.Source,
                roles = mine.Select(role => role.Id),
                tier = mine.Select(role => role.Tier).DefaultIfEmpty(2).Min(),
                can = roles.Allowed(who).Order(),
                newGroups = roles.GroupNew(who), // the most they may set for new ones
                newPolicies = roles.PolicyNew(who),
            },
        };
    }

    private static object RoleRow(Role role, bool canManage) => new
    {
        id = role.Id,
        name = role.Name,
        about = role.About,
        color = role.Color,
        tier = role.Tier,
        levels = role.Levels,
        newGroups = Roles.NewGroupLevel(role),
        policies = role.Policies,
        newPolicies = Roles.NewPolicyLevel(role),
        scriptCategories = role.ScriptCategories,
        scriptDefault = ScriptAccess.Default(role),
        scriptOwn = role.ScriptOwn,
        permissions = PermissionsOf(role),
        scope = Places(role.Scope),
        mfa = role.Mfa,
        members = role.Members.Select(member => new
        {
            kind = member.Kind,
            name = member.Name,
            display = member.Display,
            added = member.Added,
            addedBy = member.AddedBy,
            scope = Places(member.Scope),
            ends = member.Ends,
            reason = member.Reason,
        }),
        builtIn = role.Id is Roles.Admin or Roles.User,
        manage = canManage,
    };

    private object PersonRow(Person person, bool isCompanyOn, IReadOnlySet<string> withCompany)
    {
        var isInDomain = isCompanyOn && person.Source == SignIn.Directory;
        return new
        {
            source = person.Source,
            username = person.Username,
            name = person.Name,
            domain = person.Domain,
            groups = person.Groups,
            lastSignIn = person.LastSignIn,
            mfa = mfa.Since(person.Source, person.Username),
            mfaReset = MfaReset(person),
            // user@other.domain is someone from a trusted domain
            signIn = isInDomain && !person.Username.Contains('@') ? SignsInWith(person, withCompany) : null,
            companyLast = isInDomain ? company.LastUsed(person.Username) : null,
        };
    }

    private static string SignsInWith(Person person, IReadOnlySet<string> withCompany) =>
        withCompany.Contains(person.Username.ToLowerInvariant()) ? "company" : "password";

    // reset and not set up again yet
    private string? MfaReset(Person person)
    {
        if (mfa.ResetExpired(person.Source, person.Username))
        {
            return "expired";
        }
        return mfa.ResetWaiting(person.Source, person.Username) ? "waiting" : null;
    }

    private static IEnumerable<string> PermissionsOf(Role role) => role.Id == Roles.Admin ? Permissions.All : role.Permissions;

    private static IEnumerable<object> Places(IEnumerable<string> scope) => scope.Select(dn => new { dn, path = Place(dn) });

    /// <summary>an OU as people read it, Lab / People. The domain itself by its name</summary>
    public static string Place(string dn)
    {
        var domain = Ldap.Split(dn).Where(part => part.StartsWith("DC=", StringComparison.OrdinalIgnoreCase)).ToList();
        var path = Ldap.Path(dn, string.Join(',', domain));
        return path.Length > 0 ? path : string.Join('.', domain.Select(part => part[3..]));
    }

    public object Mine(Who who) => new
    {
        levels = DeviceGroups.LevelNames,
        policyLevels = DevicePolicies.LevelNames,
        scriptLevels = ScriptAccess.LevelNames,
        catalog = Permissions.Shown(),
        scoped = Permissions.Scoped,
        roles = roles.Held(who).Select(held => OwnRow(held.Role, held.Through)),
    };

    // an administrator has every computer, policy and script, null says so
    private object OwnRow(Role role, IReadOnlyList<Member> through)
    {
        var isAdmin = role.Id == Roles.Admin;
        return new
        {
            id = role.Id,
            name = role.Name,
            about = role.About,
            color = role.Color,
            tier = role.Tier,
            permissions = PermissionsOf(role),
            computers = isAdmin ? null : groups.All()
                .Select(group => new { name = group.Name, inside = group.Parent is not null,
                    level = Roles.LevelIn(role, groups.Chain(group.Id)) })
                .Where(row => row.level > DeviceGroups.None),
            policies = isAdmin ? null : policies.All()
                .Select(policy => new { name = policy.Name, level = Roles.PolicyLevel(role, policy.Id) })
                .Where(row => row.level > DevicePolicies.None),
            scripts = isAdmin ? null : scripts.Categories()
                .Select(category => new { name = category, level = ScriptAccess.InCategory(role, category) })
                .Where(row => row.level > ScriptAccess.None),
            scope = Places(role.Scope),
            // why it was given is for whoever manages roles
            through = through.Select(member => new { kind = member.Kind, name = member.Name,
                scope = Places(member.Scope), ends = member.Ends }),
        };
    }
}
