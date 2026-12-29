using System.Buffers.Binary;
using System.Net.NetworkInformation;

namespace RabbidLab.Server;

/// <summary>AD sign-ins, and the lookups that work without the service account</summary>
public sealed class ActiveDirectory : IDirectory
{
    private const int Limit = 500;
    private const string SecurityGroups = "(objectCategory=group)(groupType:1.2.840.113556.1.4.803:=2147483648)";

    // domains in the forest, and AD domains this one trusts
    private const string ForestFilter = "(&(objectClass=crossRef)(systemFlags:1.2.840.113556.1.4.803:=2))";
    private const string TrustFilter = "(&(objectClass=trustedDomain)(trustType=2)(trustDirection:1.2.840.113556.1.4.803:=2))";

    /// <summary>null when this computer isn't in one</summary>
    public static string? ThisDomain()
    {
        try
        {
            var domain = IPGlobalProperties.GetIPGlobalProperties().DomainName;
            return domain.Contains('.') ? domain.ToLowerInvariant() : null;
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    public async Task<DirectoryUser?> SignIn(
        string domain,
        string host,
        IReadOnlyCollection<string> groups,
        string username,
        string password,
        CancellationToken stop)
    {
        // AD takes an empty password as anonymous and says yes, so it never gets that far
        var name = username.Trim();
        if (password.Length == 0 || name.Length == 0)
        {
            return null;
        }

        using var ldap = await Ldap.Open(domain, host, name, password, stop);
        if (ldap is null)
        {
            return null;
        }

        try
        {
            var user = await Ldap.Bound(ldap, name, ["sAMAccountName", "displayName", "pwdLastSet"], stop)
                ?? throw new DirectoryProblem($"{Ldap.Account(name)} signed in, but the account was not found in {domain}.");
            var account = user.Text("sAMAccountName") ?? Ldap.Account(name);
            var memberOf = await ReadOwnGroups(ldap, user.Dn, Clean(groups), stop);
            return new DirectoryUser(account, user.Text("displayName") ?? account, memberOf, user.Number("pwdLastSet"));
        }
        catch (LdapRefused e)
        {
            throw new DirectoryProblem($"Could not search {domain}: {e.Message}.");
        }
    }

    private static List<string> Clean(IEnumerable<string> groups) =>
        [
            .. groups
                .Where(group => !string.IsNullOrWhiteSpace(group))
                .Select(group => group.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];

    // tokenGroups has groups in groups and the primary one too, but people can only read their own
    private static async Task<List<string>> ReadOwnGroups(ILdap ldap, string dn, List<string> wanted, CancellationToken stop)
    {
        if (wanted.Count == 0)
        {
            return [];
        }

        var user = await ldap.Read(dn, ["tokenGroups"], stop);
        var sids = user?.AllBytes("tokenGroups").ToList() ?? [];
        var rows = await FindGroups(ldap, GroupsFilter(wanted), stop);
        return PickWanted(wanted, rows.Where(row => row.Bytes("objectSid") is { } sid && sids.Exists(sid.SequenceEqual)));
    }

    private static Task<List<LdapRow>> FindGroups(ILdap ldap, string filter, CancellationToken stop) =>
        ldap.Find(ldap.BaseDn, filter, true, ["objectSid", "cn", "sAMAccountName"], Ldap.PageSize, stop);

    // answers with the names as they were asked for, a role can have either of the two
    private static List<string> PickWanted(List<string> wanted, IEnumerable<LdapRow> rows)
    {
        var names = rows
            .SelectMany(row => new[] { row.Text("cn"), row.Text("sAMAccountName") })
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. wanted.Where(names.Contains)];
    }

    public async Task<DirectoryAccount?> Recheck(
        string domain,
        string host,
        string username,
        IReadOnlyCollection<string> groups,
        CancellationToken stop)
    {
        using var ldap = await Ldap.OpenAnonymous(domain, host, stop);
        if (ldap is null)
        {
            return null;
        }

        try
        {
            var user = await ldap.FindFirst(
                $"(&{DomainFilters.People}(sAMAccountName={Ldap.EscapeFilter(username)}))",
                ["userAccountControl", "pwdLastSet", "objectSid", "primaryGroupID"],
                stop);
            if (user is null)
            {
                return new DirectoryAccount(false, false, null, []);
            }

            var isEnabled = ((user.Number("userAccountControl") ?? 0) & AccountFlags.Disabled) == 0;
            var memberOf = await ReadGroupsOf(ldap, user, Clean(groups), stop);
            return new DirectoryAccount(true, isEnabled, user.Number("pwdLastSet"), memberOf);
        }
        catch (LdapRefused)
        {
            return null;
        }
    }

    // tokenGroups is off limits here, so ask the groups instead
    private static async Task<List<string>> ReadGroupsOf(ILdap ldap, LdapRow user, List<string> wanted, CancellationToken stop)
    {
        if (wanted.Count == 0)
        {
            return [];
        }

        var named = GroupsFilter(wanted);
        var rows = await FindGroups(ldap, $"(&{named}(member:1.2.840.113556.1.4.1941:={Ldap.EscapeFilter(user.Dn)}))", stop);

        // the primary group doesn't list its members
        if (PrimaryGroup(user.Bytes("objectSid"), user.Number("primaryGroupID")) is { } primary)
        {
            var all = await FindGroups(ldap, named, stop);
            rows.AddRange(all.Where(row => row.Bytes("objectSid")?.SequenceEqual(primary) == true));
        }

        return PickWanted(wanted, rows);
    }

    /// <summary>same SID as the account with only the last number swapped</summary>
    internal static byte[]? PrimaryGroup(byte[]? userSid, long? rid)
    {
        if (userSid is not { Length: >= 12 } || rid is null or < 0 or > uint.MaxValue)
        {
            return null;
        }

        var sid = userSid.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(sid.AsSpan(sid.Length - 4), (uint)rid);
        return sid;
    }

    public async Task<DirectoryUser?> Match(
        string domain,
        string host,
        string by,
        string value,
        IReadOnlyCollection<string> groups,
        CancellationToken stop)
    {
        if (ToMatchFilter(by, value.Trim()) is not { } filter)
        {
            return null;
        }

        // two people with the same email is nobody
        var found = await FindTwo(domain, host, filter, stop);
        if (found.Count != 1 || found[0].Text("sAMAccountName") is not { Length: > 0 } account)
        {
            return null;
        }

        var now = await Recheck(domain, host, account, groups, stop)
            ?? throw new DirectoryProblem($"{domain} did not answer.");
        return now.Found && now.Enabled
            ? new DirectoryUser(account, found[0].Text("displayName") ?? account, now.Groups, now.PasswordSet)
            : null;
    }

    private static string? ToMatchFilter(string by, string value)
    {
        var safe = Ldap.EscapeFilter(value);
        return by switch
        {
            "sid" when CompanySignIn.SidShape().IsMatch(value) => $"(objectSid={value})",
            "email" when value.Length is > 2 and < 256 && value.Contains('@') => $"(|(mail={safe})(userPrincipalName={safe}))",
            "account" when value.Length is > 0 and < 257 => $"(sAMAccountName={safe})",
            _ => null,
        };
    }

    private static async Task<List<LdapRow>> FindTwo(string domain, string host, string filter, CancellationToken stop)
    {
        using var ldap = await Ldap.OpenAnonymous(domain, host, stop)
            ?? throw new DirectoryProblem($"{domain} did not answer.");
        try
        {
            return await ldap.Find(ldap.BaseDn, $"(&{DomainFilters.People}{filter})", true, ["sAMAccountName", "displayName"], 2, stop);
        }
        catch (LdapRefused)
        {
            throw new DirectoryProblem($"This server may not read accounts in {domain}.");
        }
    }

    public async Task<DirectoryList?> Search(string domain, string host, string? search, CancellationToken stop)
    {
        using var ldap = await Ldap.OpenAnonymous(domain, host, stop);
        if (ldap is null)
        {
            return null;
        }

        try
        {
            var rows = await ldap.Find(
                ldap.BaseDn,
                ToSearchFilter(Ldap.EscapeFilter(search?.Trim() ?? "")),
                true,
                ["objectClass", "sAMAccountName", "cn", "displayName", "description"],
                Limit,
                stop);
            var entries = rows
                .Select(ToEntry)
                .Where(entry => entry.Name.Length > 0)
                .OrderBy(entry => entry.Kind, StringComparer.Ordinal)
                .ThenBy(entry => entry.Display ?? entry.Name, StringComparer.OrdinalIgnoreCase);
            return new DirectoryList([.. entries], rows.Count >= Limit);
        }
        catch (LdapRefused)
        {
            return null;
        }
    }

    private static string ToSearchFilter(string text)
    {
        if (text.Length == 0)
        {
            return $"(&{SecurityGroups})";
        }

        var groups = $"(&{SecurityGroups}(|(cn=*{text}*)(sAMAccountName=*{text}*)))";
        var people = $"(&{DomainFilters.People}{DomainFilters.Enabled}(|(cn=*{text}*)(sAMAccountName=*{text}*)(displayName=*{text}*)))";
        return $"(|{groups}{people})";
    }

    private static DirectoryEntry ToEntry(LdapRow row)
    {
        var name = row.Text("cn");
        var account = row.Text("sAMAccountName");
        var description = row.Text("description");

        // some groups have an account name like $751000-ABC, so go by cn for those
        return row.Texts("objectClass").Contains("group", StringComparer.OrdinalIgnoreCase)
            ? new DirectoryEntry("group", name ?? account ?? "", null, description)
            : new DirectoryEntry("user", account ?? "", row.Text("displayName") ?? name, description);
    }

    public async Task<IReadOnlyList<DomainName>> Domains(string domain, CancellationToken stop)
    {
        var found = new List<DomainName>();
        try
        {
            using var ldap = await Ldap.OpenAnonymous(domain, domain, stop);
            if (ldap is not null)
            {
                await AddForest(ldap, found, stop);
                await AddTrusted(ldap, found, stop);
            }
        }
        catch (Exception e) when (e is DirectoryProblem or LdapRefused)
        {
            // their own domain still works without the others
        }

        var own = found.Find(other => other.Name == domain) ?? new DomainName(domain, null);
        var others = found
            .Where(other => other.Name.Length > 0 && other.Name != domain)
            .DistinctBy(other => other.Name)
            .OrderBy(other => other.Name);
        return [own, .. others];
    }

    private static async Task AddForest(ILdap ldap, List<DomainName> found, CancellationToken stop)
    {
        if (await ldap.ReadConfigDn(stop) is { } config)
        {
            var rows = await ldap.Find($"CN=Partitions,{config}", ForestFilter, true, ["dnsRoot", "nETBIOSName"], Limit, stop);
            found.AddRange(rows.Select(row => ToDomain(row.Text("dnsRoot"), row.Text("nETBIOSName"))));
        }
    }

    private static async Task AddTrusted(ILdap ldap, List<DomainName> found, CancellationToken stop)
    {
        var rows = await ldap.Find($"CN=System,{ldap.BaseDn}", TrustFilter, true, ["trustPartner", "flatName"], Limit, stop);
        found.AddRange(rows.Select(row => ToDomain(row.Text("trustPartner"), row.Text("flatName"))));
    }

    private static DomainName ToDomain(string? name, string? shortName) =>
        new(name?.Trim().TrimEnd('.').ToLowerInvariant() ?? "", shortName?.Trim());

    public async Task<int?> LockoutThreshold(string domain, CancellationToken stop)
    {
        try
        {
            using var ldap = await Ldap.OpenAnonymous(domain, domain, stop);
            var root = ldap is null ? null : await ldap.Read(ldap.BaseDn, ["lockoutThreshold"], stop);
            return (int?)root?.Number("lockoutThreshold");
        }
        catch (Exception e) when (e is DirectoryProblem or LdapRefused)
        {
            return null;
        }
    }

    /// <summary>groups by either of their names</summary>
    internal static string GroupsFilter(IEnumerable<string> groups)
    {
        var names = groups.Select(Ldap.EscapeFilter).Select(name => $"(sAMAccountName={name})(cn={name})");
        return $"(&(objectClass=group)(|{string.Concat(names)}))";
    }
}
