using RoleMember = RabbidLab.Server.Member;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    private sealed record AdName(string Dn, string? Username, string? Name, bool IsGroup);

    // our account's scope first, then the person's roles
    private static void CheckScope(AdSession ad, string dn)
    {
        if (!Ldap.Under(dn, ad.Scope))
        {
            throw new ToolProblem($"{Ldap.Name(dn)} is outside the service account's scope ({ad.ScopeName(ad.Scope)}) and cannot be changed.");
        }

        CheckReach(dn);
    }

    private static void CheckReach(string dn)
    {
        if (Caller.Current?.Reach() is { } reach && !reach.Any(ou => Ldap.Under(dn, ou)))
        {
            throw new ToolProblem($"{Ldap.Name(dn)} is outside the scope of your roles.", StatusCodes.Status403Forbidden);
        }
    }

    private static string CheckDomain(string dn, string baseDn)
    {
        var trimmed = dn?.Trim() ?? "";
        return Ldap.Under(trimmed, baseDn) ? trimmed : throw new ToolProblem("The object is not in this domain.");
    }

    // resetting an admin's password is the same as being one, so nobody above you
    private static async Task CheckRank(AdSession ad, AdName target)
    {
        if (Caller.Current?.Outranking() is not { Count: > 0 } above)
        {
            return;
        }

        var role = target.IsGroup
            ? above.FirstOrDefault(role => HasGroup(role, target.Name, target.Username))
            : above.FirstOrDefault(role => HasPerson(role, target.Username));
        role ??= await FindRoleThroughGroups(ad, target.Dn, above);
        if (role is null)
        {
            return;
        }

        throw new ToolProblem(
            target.IsGroup
                ? $"{target.Name ?? Ldap.Name(target.Dn)} grants the {role.Name} role. Only someone in a higher tier than {role.Name} can change this group."
                : $"{target.Username ?? Ldap.Name(target.Dn)} has the {role.Name} role. Only someone in a higher tier than {role.Name} can change this account.",
            StatusCodes.Status403Forbidden);
    }

    // when all we have is a DN, only users and groups can be in a role
    private static async Task CheckRank(AdSession ad, string dn)
    {
        if (Caller.Current?.Outranking() is not { Count: > 0 })
        {
            return;
        }

        var row = await ad.Read(dn, "objectClass", "sAMAccountName", "cn");
        if (row is null || KindOf(row) is not ("user" or "group"))
        {
            return;
        }

        await CheckRank(ad, new AdName(dn, row.Text("sAMAccountName"), row.Text("cn") ?? Ldap.Name(dn), KindOf(row) == "group"));
    }

    // tokenGroups has every group it's in, nested ones and the primary one too
    private static async Task<Role?> FindRoleThroughGroups(AdSession ad, string dn, IReadOnlyList<Role> roles)
    {
        var names = roles
            .SelectMany(role => role.Members)
            .Where(member => member.Kind == RoleMember.Group)
            .Select(member => member.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (names.Count == 0)
        {
            return null;
        }

        var sids = (await ad.Read(dn, "tokenGroups"))?.AllBytes("tokenGroups").ToList() ?? [];
        if (sids.Count == 0)
        {
            return null;
        }

        var groups = await ad.FindAll(ActiveDirectory.GroupsFilter(names), "objectSid", "cn", "sAMAccountName");
        return groups
            .Where(group => group.Bytes("objectSid") is { } sid && sids.Any(sid.SequenceEqual))
            .Select(group => roles.FirstOrDefault(role => HasGroup(role, group.Text("cn"), group.Text("sAMAccountName"))))
            .FirstOrDefault(role => role is not null);
    }

    private static bool HasGroup(Role role, string? name, string? username) =>
        role.Members.Any(member => member.Kind == RoleMember.Group && (IsSameName(member.Name, name) || IsSameName(member.Name, username)));

    private static bool HasPerson(Role role, string? username) =>
        role.Members.Any(member =>
            member.Kind == RoleMember.Everyone
            || (member.Kind == RoleMember.Person && IsSameName(member.Name, username)));

    private static bool IsSameName(string? name, string? other) =>
        name is { Length: > 0 } && string.Equals(name, other, StringComparison.OrdinalIgnoreCase);

    // a new account with a name some admin role has listed would walk right into that role, null checks people and groups
    private static void CheckNotInRole(string name, bool? isGroup)
    {
        if (Caller.Current?.Outranking() is not { Count: > 0 } above)
        {
            return;
        }

        var role = above.FirstOrDefault(role =>
            (isGroup != false && role.Members.Any(member => member.Kind == RoleMember.Group && IsSameName(member.Name, name)))
            || (isGroup != true && role.Members.Any(member => member.Kind == RoleMember.Person && IsSameName(member.Name, name))));
        if (role is not null)
        {
            throw new ToolProblem($"{name} is a member of the {role.Name} role. Only someone in a higher tier than {role.Name} can create an object with this name or rename one to it.", StatusCodes.Status403Forbidden);
        }
    }

    private static async Task<bool> IsTaken(AdSession ad, string username) =>
        await ad.FindFirst($"(sAMAccountName={ActiveDirectory.Escape(username)})", "sAMAccountName") is not null;

    private static async Task<LdapRow> FindUser(AdSession ad, string root, string username)
    {
        var filter = $"(&(objectCategory=person)(objectClass=user)(sAMAccountName={ActiveDirectory.Escape(username.Trim())}))";
        return (await ad.Connection.Find(root, filter, true, UserAttributes, 1, ad.Stop)).FirstOrDefault()
            ?? throw new ToolProblem($"The account {username} no longer exists.", StatusCodes.Status404NotFound);
    }

    private static async Task<LdapRow> FindChangeableUser(AdSession ad, string username)
    {
        var row = await FindUser(ad, ad.BaseDn, username);
        CheckScope(ad, row.Dn);
        await CheckRank(ad, new AdName(row.Dn, UsernameOf(row), null, IsGroup: false));
        return row;
    }

    // for password and sign-in changes, so our own account can't be locked out from here
    private static async Task<LdapRow> FindUserToSwitch(AdSession ad, string username)
    {
        var row = await FindChangeableUser(ad, username);
        return IsServiceAccount(ad, row)
            ? throw new ToolProblem($"This is the {Product.Title} service account. Its password and sign-in settings cannot be changed here.")
            : row;
    }

    // built-in ones too, AD says no by itself when it has to
    private static async Task<LdapRow> FindChangeableGroup(AdSession ad, string dn)
    {
        var rows = await ad.Connection.Find(CheckDomain(dn, ad.BaseDn), "(objectClass=group)", false, GroupAttributes, 1, ad.Stop);
        var row = rows.FirstOrDefault()
            ?? throw new ToolProblem("The group no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        CheckScope(ad, row.Dn);
        await CheckRank(ad, new AdName(row.Dn, row.Text("sAMAccountName"), CommonName(row), IsGroup: true));
        return row;
    }

    private static async Task<LdapRow> FindChangeableComputer(AdSession ad, string name)
    {
        var username = ActiveDirectory.Escape(name.Trim().TrimEnd('$')) + "$";
        var row = await ad.FindFirst($"(&(objectCategory=computer)(sAMAccountName={username}))", ComputerAttributes)
            ?? throw new ToolProblem($"The computer {name} no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        CheckScope(ad, row.Dn);
        return IsDomainController(row)
            ? throw new ToolProblem($"{name} is a domain controller. Manage domain controllers in Active Directory Users and Computers.")
            : row;
    }

    private static async Task<(LdapRow Row, string Kind)> FindChangeableObject(AdSession ad, string dn)
    {
        var row = await ad.Read(CheckDomain(dn, ad.BaseDn), ObjectAttributes)
            ?? throw new ToolProblem("The object no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        CheckScope(ad, row.Dn);

        var kind = KindOf(row);
        return kind switch
        {
            "group" => (await FindChangeableGroup(ad, row.Dn), kind),
            "user" => (await FindChangeableUser(ad, row.Text("sAMAccountName") ?? ""), kind),
            "computer" => (row, kind),
            _ => throw new ToolProblem("Only users, groups and computers can be changed here."),
        };
    }

    private sealed record AdQuery(string Top, string Filter, string[] Attributes, int Limit = Ldap.PageSize);

    // everything under top, or just the person's own OUs in it
    private static async Task<(List<LdapRow> Rows, bool More)> Search(AdSession ad, AdQuery query)
    {
        var rows = new List<LdapRow>();
        var isCut = false;
        foreach (var root in RootsUnder(query.Top))
        {
            var found = await ad.Connection.Find(root, query.Filter, true, query.Attributes, query.Limit, ad.Stop);
            isCut |= found.Count >= query.Limit;
            rows.AddRange(found);
        }

        return (rows, isCut);
    }

    private static List<string> RootsUnder(string top)
    {
        if (Caller.Current?.Reach() is not { } reach)
        {
            return [top];
        }

        // an OU above top still means all of top
        if (reach.Any(ou => Ldap.Under(top, ou)))
        {
            return [top];
        }

        return [.. reach.Where(ou => Ldap.Under(ou, top)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    // empty when nothing was typed
    private static string MatchFilter(string? search, params string[] attributes)
    {
        var text = ActiveDirectory.Escape(search?.Trim() ?? "");
        return text.Length == 0 ? "" : $"(|{string.Concat(attributes.Select(attribute => $"({attribute}=*{text}*)"))})";
    }

    private static IEnumerable<string> CleanNames(IEnumerable<string> names) =>
        names.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase);
}
