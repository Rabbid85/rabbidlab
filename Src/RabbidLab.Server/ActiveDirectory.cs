using System.Net.NetworkInformation;

namespace RabbidLab.Server;

/// <summary>Someone Active Directory signed in: their username, display name, which of the groups asked about they're in, and pwdLastSet.</summary>
public sealed record DirectoryUser(string Username, string Name, IReadOnlyList<string> Groups, long? PasswordSet = null);

/// <summary>An account as Active Directory has it now: whether it's there and enabled, its pwdLastSet, and which of the groups asked about it's in.</summary>
public sealed record DirectoryAccount(bool Found, bool Enabled, long? PasswordSet, IReadOnlyList<string> Groups);

/// <summary>A security group ("group") or a person ("user") found in the domain.</summary>
public sealed record DirectoryEntry(string Kind, string Name, string? Display, string? Description);

/// <summary>What a search found, and whether there was more than was sent.</summary>
public sealed record DirectoryList(List<DirectoryEntry> Entries, bool More);

/// <summary>A domain accounts may sign in from, and its short (NetBIOS) name, AMW for amw.com, when the domain says it.</summary>
public sealed record DomainName(string Name, string? Short);

/// <summary>Active Directory couldn't be used: unreachable, or refused the connection.</summary>
public sealed class DirectoryProblem(string message) : Exception(message);

public interface IDirectory
{
    /// <summary>
    /// The user, when the password is theirs; null when it isn't. DirectoryProblem when the domain can't be used. With it,
    /// which of these groups they're in, nested groups and the primary group counting. Groups that aren't there are skipped.
    /// </summary>
    Task<DirectoryUser?> SignIn(string domain, string host, IReadOnlyCollection<string> groups, string username, string password, CancellationToken stop);

    /// <summary>
    /// Security groups and people whose names match the search; without a search, just the groups. Read as this computer
    /// (Windows) or anonymously (elsewhere). Null when the domain won't say.
    /// </summary>
    Task<DirectoryList?> Search(string domain, string host, string? search, CancellationToken stop);

    /// <summary>
    /// The domains whose accounts may sign in: this one first, then the others in its forest and the domains it trusts.
    /// Read as this computer (Windows) or anonymously (elsewhere); when the domain won't say, just the domain itself.
    /// </summary>
    Task<IReadOnlyList<DomainName>> Domains(string domain, CancellationToken stop);

    /// <summary>
    /// A signed-in account as it is now, read as this computer (Windows) or anonymously (elsewhere), for sessions that
    /// last: whether it's there and enabled, when its password was set, and which of these groups it's in. Null when the
    /// domain won't say.
    /// </summary>
    Task<DirectoryAccount?> Recheck(string domain, string host, string username, IReadOnlyCollection<string> groups, CancellationToken stop);

    /// <summary>
    /// How many wrong passwords the domain allows before it locks an account itself (0: it never does), read as this
    /// computer (Windows) or anonymously (elsewhere). Null when the domain won't say.
    /// </summary>
    Task<int?> LockoutThreshold(string domain, CancellationToken stop);
}

/// <summary>
/// Active Directory for signing in, over the same connections as the user tools (Ldap.cs). On Windows that's Kerberos or
/// NTLM, signed and sealed, so the password never crosses the network and no certificate is needed. In Docker and on
/// Linux it's LDAPS, StartTLS, or plain LDAP when the domain has neither. Group membership comes from tokenGroups, so
/// nested groups and the primary group count.
/// </summary>
public sealed class ActiveDirectory : IDirectory
{
    private const int Limit = 500;

    // The other domains in the forest, and the Active Directory domains this one trusts (one way or both).
    private const string ForestFilter = "(&(objectClass=crossRef)(systemFlags:1.2.840.113556.1.4.803:=2))";
    private const string TrustFilter = "(&(objectClass=trustedDomain)(trustType=2)(trustDirection:1.2.840.113556.1.4.803:=2))";

    /// <summary>The domain this computer is in, or null when it isn't in one.</summary>
    public static string? ThisDomain()
    {
        try
        {
            var domain = IPGlobalProperties.GetIPGlobalProperties().DomainName;
            return string.IsNullOrWhiteSpace(domain) || !domain.Contains('.') ? null : domain.ToLowerInvariant();
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    public async Task<DirectoryUser?> SignIn(string domain, string host, IReadOnlyCollection<string> groups, string username, string password, CancellationToken stop)
    {
        var name = username.Trim();
        // An empty password is an anonymous sign-in to most directories, so it never gets that far.
        if (password.Length == 0 || name.Length == 0)
        {
            return null;
        }
        var wanted = groups.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        using var ldap = await Ldap.Open(domain, host, name, password, stop);
        if (ldap is null)
        {
            return null;
        }
        try
        {
            var user = await Ldap.Bound(ldap, name, ["sAMAccountName", "displayName", "pwdLastSet"], stop)
                ?? throw new DirectoryProblem($"{Ldap.Account(name)} signed in, but the account was not found in {domain}.");
            var sam = user.Text("sAMAccountName") ?? Ldap.Account(name);
            List<string> member = [];
            if (wanted.Count > 0)
            {
                // tokenGroups is worked out on request, so it's read from the user's own entry: nested groups and the primary group count.
                var tokens = (await ldap.Find(user.Dn, "(objectClass=*)", false, ["tokenGroups"], 1, stop)).FirstOrDefault()?.AllBytes("tokenGroups").ToList() ?? [];
                foreach (var g in await ldap.Find(ldap.BaseDn, GroupsFilter(wanted), true, ["objectSid", "cn", "sAMAccountName"], 1000, stop))
                {
                    if (g.Bytes("objectSid") is { } sid && tokens.Any(t => t.AsSpan().SequenceEqual(sid)))
                    {
                        member.AddRange(Named(wanted, g.Text("cn"), g.Text("sAMAccountName")));
                    }
                }
            }
            return new DirectoryUser(sam, user.Text("displayName") ?? sam, [.. member.Distinct(StringComparer.OrdinalIgnoreCase)], user.Number("pwdLastSet"));
        }
        catch (LdapRefused e)
        {
            throw new DirectoryProblem($"Could not search {domain}: {e.Message}.");
        }
    }

    public async Task<DirectoryAccount?> Recheck(string domain, string host, string username, IReadOnlyCollection<string> groups, CancellationToken stop)
    {
        var wanted = groups.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        using var ldap = await Ldap.OpenAnonymous(domain, host, stop);
        if (ldap is null)
        {
            return null;
        }
        try
        {
            var user = (await ldap.Find(ldap.BaseDn, $"(&(objectCategory=person)(objectClass=user)(sAMAccountName={Escape(username)}))", true,
                ["userAccountControl", "pwdLastSet", "objectSid", "primaryGroupID"], 1, stop)).FirstOrDefault();
            if (user is null)
            {
                return new DirectoryAccount(false, false, null, []);
            }
            List<string> member = [];
            if (wanted.Count > 0)
            {
                // Nested groups by the in-chain match on member (anyone signed in may read it; tokenGroups of another
                // account often isn't), and the primary group, which isn't in member, by its SID.
                var inChain = $"(member:1.2.840.113556.1.4.1941:={Escape(user.Dn)})";
                var named = GroupsFilter(wanted);
                foreach (var g in await ldap.Find(ldap.BaseDn, $"(&{named}{inChain})", true, ["cn", "sAMAccountName"], 1000, stop))
                {
                    member.AddRange(Named(wanted, g.Text("cn"), g.Text("sAMAccountName")));
                }
                if (PrimaryGroup(user.Bytes("objectSid"), user.Number("primaryGroupID")) is { } primary)
                {
                    foreach (var g in await ldap.Find(ldap.BaseDn, named, true, ["objectSid", "cn", "sAMAccountName"], 1000, stop))
                    {
                        if (g.Bytes("objectSid") is { } sid && sid.AsSpan().SequenceEqual(primary))
                        {
                            member.AddRange(Named(wanted, g.Text("cn"), g.Text("sAMAccountName")));
                        }
                    }
                }
            }
            // Bit 2 of userAccountControl is a disabled account.
            var enabled = ((user.Number("userAccountControl") ?? 0) & 2) == 0;
            return new DirectoryAccount(true, enabled, user.Number("pwdLastSet"), [.. member.Distinct(StringComparer.OrdinalIgnoreCase)]);
        }
        catch (LdapRefused)
        {
            return null; // this computer, or an anonymous connection, isn't allowed to read it
        }
    }

    /// <summary>The primary group's SID: the account's own SID with its last part (the RID) replaced by primaryGroupID.</summary>
    internal static byte[]? PrimaryGroup(byte[]? userSid, long? rid)
    {
        if (userSid is not { Length: >= 12 } || rid is not { } r || r is < 0 or > uint.MaxValue)
        {
            return null;
        }
        var sid = userSid.ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(sid.AsSpan(sid.Length - 4), (uint) r);
        return sid;
    }

    public async Task<DirectoryList?> Search(string domain, string host, string? search, CancellationToken stop)
    {
        const string groups = "(objectCategory=group)(groupType:1.2.840.113556.1.4.803:=2147483648)";
        var s = Escape(search?.Trim() ?? "");
        // Enabled people only: bit 2 of userAccountControl is a disabled account.
        var filter = s.Length == 0 ? $"(&{groups})"
            : $"(|(&{groups}(|(cn=*{s}*)(sAMAccountName=*{s}*)))"
              + $"(&(objectCategory=person)(objectClass=user)(!(userAccountControl:1.2.840.113556.1.4.803:=2))(|(cn=*{s}*)(sAMAccountName=*{s}*)(displayName=*{s}*))))";
        using var ldap = await Ldap.OpenAnonymous(domain, host, stop);
        if (ldap is null)
        {
            return null;
        }
        List<LdapRow> rows;
        try
        {
            rows = await ldap.Find(ldap.BaseDn, filter, true, ["objectClass", "sAMAccountName", "cn", "displayName", "description"], Limit, stop);
        }
        catch (LdapRefused)
        {
            return null; // signed in as this computer or anonymously, but not allowed to read the directory (AD's default for anonymous)
        }
        var entries = rows.Select(r =>
        {
            var sam = r.Text("sAMAccountName");
            // A group goes by its readable name (some sAMAccountNames are generated, like $751000-...); a person by their username.
            return r.Texts("objectClass").Contains("group", StringComparer.OrdinalIgnoreCase)
                ? new DirectoryEntry("group", r.Text("cn") ?? sam ?? "", null, r.Text("description"))
                : new DirectoryEntry("user", sam ?? "", r.Text("displayName") ?? r.Text("cn"), r.Text("description"));
        }).Where(e => e.Name.Length > 0).ToList();
        entries.Sort((a, b) => a.Kind != b.Kind ? (a.Kind == "group" ? -1 : 1) : string.Compare(a.Display ?? a.Name, b.Display ?? b.Name, StringComparison.OrdinalIgnoreCase));
        return new DirectoryList(entries, rows.Count >= Limit);
    }

    public async Task<IReadOnlyList<DomainName>> Domains(string domain, CancellationToken stop)
    {
        var found = new List<DomainName>();
        void Add(IEnumerable<LdapRow> rows, string name, string shortName) =>
            found.AddRange(rows.Select(r => new DomainName(r.Text(name)?.Trim().TrimEnd('.').ToLowerInvariant() ?? "", r.Text(shortName)?.Trim())));
        try
        {
            using var ldap = await Ldap.OpenAnonymous(domain, domain, stop);
            if (ldap is not null)
            {
                var config = (await ldap.Find("", "(objectClass=*)", false, ["configurationNamingContext"], 1, stop)).FirstOrDefault()?.Text("configurationNamingContext");
                if (config is not null)
                {
                    Add(await ldap.Find($"CN=Partitions,{config}", ForestFilter, true, ["dnsRoot", "nETBIOSName"], Limit, stop), "dnsRoot", "nETBIOSName");
                }
                Add(await ldap.Find($"CN=System,{ldap.BaseDn}", TrustFilter, true, ["trustPartner", "flatName"], Limit, stop), "trustPartner", "flatName");
            }
        }
        catch (Exception e) when (e is DirectoryProblem or LdapRefused)
        {
            // Unreachable now, or not allowed to read them (AD's default for anonymous): the domain set up still signs in.
        }
        var others = found.Where(d => d.Name.Length > 0 && d.Name != domain).DistinctBy(d => d.Name).OrderBy(d => d.Name);
        return [found.FirstOrDefault(d => d.Name == domain) ?? new DomainName(domain, null), .. others];
    }

    public async Task<int?> LockoutThreshold(string domain, CancellationToken stop)
    {
        try
        {
            using var ldap = await Ldap.OpenAnonymous(domain, domain, stop);
            var head = ldap is null ? null : (await ldap.Find(ldap.BaseDn, "(objectClass=*)", false, ["lockoutThreshold"], 1, stop)).FirstOrDefault();
            return (int?) head?.Number("lockoutThreshold");
        }
        catch (Exception e) when (e is DirectoryProblem or LdapRefused)
        {
            return null; // unreachable now, or not allowed to read it: Rabbid Lab's own number stands
        }
    }

    /// <summary>The groups with these names, by sAMAccountName or cn.</summary>
    internal static string GroupsFilter(IEnumerable<string> groups) =>
        "(&(objectClass=group)(|" + string.Concat(groups.Select(g => $"(sAMAccountName={Escape(g)})(cn={Escape(g)})")) + "))";

    /// <summary>Which of the groups asked about are these found groups, by either of their names.</summary>
    private static IEnumerable<string> Named(IEnumerable<string> wanted, params string?[] names) =>
        wanted.Where(g => names.Any(n => string.Equals(n, g, StringComparison.OrdinalIgnoreCase)));

    /// <summary>A value as an LDAP filter takes it (RFC 4515), so a username can't change the filter.</summary>
    public static string Escape(string value) => string.Concat(value.Select(c => c switch
    {
        '\\' => @"\5c",
        '*' => @"\2a",
        '(' => @"\28",
        ')' => @"\29",
        '\0' => @"\00",
        _ => c.ToString(),
    }));
}
