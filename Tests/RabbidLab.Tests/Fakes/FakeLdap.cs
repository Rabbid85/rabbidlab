using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeLdap : ILdap
{
    private const string Domain = "DC=contoso,DC=com";
    private const string Lab = "OU=Lab," + Domain;
    private const string Other = "OU=Other," + Domain;

    public sealed record Item(string Dn, Dictionary<string, object[]> Values);

    public List<Item> Rows { get; } = [];

    public List<Item> Deleted { get; } = [];

    public List<string> Log { get; } = [];

    public string? Who { get; set; } = @"u:CONTOSO\svc-existing";

    public Func<string, Exception?>? Fail { get; set; }

    public int Opens { get; private set; }

    public string BaseDn => Domain;

    public bool Encrypted => true;

    public FakeLdap()
    {
        byte[] Sid(int rid) => [1, 5, 0, 0, 0, 0, 0, 5, 21, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, .. BitConverter.GetBytes(rid)];
        Add("", ("configurationNamingContext", "CN=Configuration," + Domain), ("defaultNamingContext", Domain));
        Add("CN=CONTOSO,CN=Partitions,CN=Configuration," + Domain,
            ("objectClass", "crossRef"),
            ("nCName", Domain),
            ("nETBIOSName", "CONTOSO"));
        Add(Domain, ("objectClass", "domainDNS"));
        Add(Lab, ("objectClass", "organizationalUnit"), ("ou", "Lab"), ("allowedChildClassesEffective", "user"));
        Add("OU=People," + Lab, ("objectClass", "organizationalUnit"), ("ou", "People"));
        Add(Other, ("objectClass", "organizationalUnit"), ("ou", "Other"));
        void Person(string sam, string name, string ou, params (string, object)[] more) => Add($"CN={name},{ou}",
        [
            ("objectClass", "user"),
            ("objectCategory", "person"),
            ("sAMAccountName", sam),
            ("displayName", name),
            ("userAccountControl", "512"),
            .. more,
        ]);
        Person("jreyes", "Jordan Reyes", Lab);
        Person("pat", "Pat Primary", Lab, ("primaryGroupID", "1105"));
        Person("boss", "Boss", Lab, ("adminCount", "1"));
        Person("krbtgt", "krbtgt", Lab, ("isCriticalSystemObject", "TRUE"));
        Person("svc-existing", "svc-existing", Lab);
        Person("outsider", "Out Sider", Other);
        Person("acole", "Avery Cole", Lab);
        Person("john.smith", "John Smith", Lab, ("userPrincipalName", "jsmith@contoso.com"));
        Person("jsmith", "Jane Smith", Lab, ("userPrincipalName", "jane.smith@contoso.com"));
        void Group(string name, string ou, int rid, params (string, object)[] more) => Add($"CN={name},{ou}",
        [
            ("objectClass", "group"),
            ("objectCategory", "group"),
            ("cn", name),
            ("sAMAccountName", name),
            ("groupType", "-2147483646"),
            ("objectSid", Sid(rid)),
            .. more,
        ]);
        Group("Lab Staff", Lab, 1105);
        Group("Lab Operators", Lab, 1106, ("isCriticalSystemObject", "TRUE"));
        Group("Elsewhere", Other, 1107);
        void Computer(string name, string ou, int flags) => Add($"CN={name},{ou}",
            ("objectClass", "computer"),
            ("objectCategory", "computer"),
            ("cn", name),
            ("sAMAccountName", name + "$"),
            ("userAccountControl", flags.ToString()));
        Computer("PC1", Lab, 0x1000);
        Computer("PC2", Other, 0x1000);
        Computer("DC9", Lab, 0x2000);
    }

    public Func<string, string, bool>? Refuse { get; set; }

    public bool AnyPassword { get; set; }

    public bool ChainIsMemberOf { get; set; }

    public Task<ILdap?> Open(string domain, string host, string username, string password, CancellationToken stop)
    {
        if ((password != "right" && !(AnyPassword && password.Length > 0)) || Refuse?.Invoke(username, password) == true)
        {
            return Task.FromResult<ILdap?>(null);
        }

        Opens++;
        return Task.FromResult<ILdap?>(this);
    }

    public static Item Entry(string dn, params (string Name, object Value)[] attributes) => new(
        dn,
        attributes.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(
            g => g.Key, g => g.Select(a => a.Value).ToArray(), StringComparer.OrdinalIgnoreCase));

    /// <summary>when and where an attribute was last changed, as a domain controller says it</summary>
    public static string Meta(string attribute, DateTime at, string dc) =>
        $"<DS_REPL_ATTR_META_DATA><pszAttributeName>{attribute}</pszAttributeName><dwVersion>2</dwVersion>"
            + $"<ftimeLastOriginatingChange>{at:yyyy-MM-ddTHH:mm:ssZ}</ftimeLastOriginatingChange>"
            + $"<pszLastOriginatingDsaDN>CN=NTDS Settings,CN={dc},CN=Servers,CN=HQ,CN=Sites,"
            + $"CN=Configuration,{Domain}</pszLastOriginatingDsaDN>"
            + "</DS_REPL_ATTR_META_DATA>";

    public void Add(string dn, params (string Name, object Value)[] attributes) => Rows.Add(Entry(dn, attributes));

    public Task<List<LdapRow>> Find(string root, string filter, bool subtree, string[] attributes, int limit, CancellationToken stop) =>
        Do($"find {root} {filter}", () => Search(Rows, root, filter, subtree, limit));

    public Task<List<LdapRow>> FindDeleted(
        string root,
        string filter,
        bool subtree,
        string[] attributes,
        int limit,
        CancellationToken stop) =>
        Do($"find-deleted {root} {filter}", () => Search(Deleted, root, filter, subtree, limit));

    public Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop) => Do(
        $"children {dn}",
        () => Rows.Where(r => r.Dn.Length > 0 && Same(Ldap.Parent(r.Dn), dn)).Take(limit).Select(RowOf).ToList());

    public Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop) => Do($"add {dn}", () =>
    {
        var values = new Dictionary<string, object[]>(attributes, StringComparer.OrdinalIgnoreCase);
        if (values.TryGetValue("objectClass", out var c) && c.Contains("user"))
        {
            values["objectCategory"] = ["person"];
        }

        Rows.Add(new Item(dn, values));
        return true;
    });

    public List<(string Dn, LdapMod Mod)> Mods { get; } = [];

    public async Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop)
    {
        foreach (var mod in changes)
        {
            await Do($"modify {dn} {mod.Attribute}", () => true);
            Mods.Add((dn, mod));
        }
    }

    public Task Delete(string dn, CancellationToken stop) => Do($"delete {dn}", () => Rows.RemoveAll(r => Same(r.Dn, dn)));

    public Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop) => Do($"dacl {dn}", () => true);

    public Task Rename(string dn, string rdn, string parent, CancellationToken stop) => Do($"rename {dn} -> {rdn},{parent}", () =>
    {
        var at = Rows.FindIndex(r => Same(r.Dn, dn));
        if (at >= 0)
        {
            Rows[at] = Rows[at] with { Dn = $"{rdn},{parent}" };
        }

        return true;
    });

    public Task Restore(string dn, string newDn, CancellationToken stop) => Do($"restore {dn} -> {newDn}", () => true);

    // like a "*" read, the constructed allowed* attributes only come when they are asked for
    public Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop) =>
        Task.FromResult(Rows.FirstOrDefault(r => Same(r.Dn, dn))?.Values
            .Where(pair => !pair.Key.StartsWith("allowed", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value.Select(BytesOf).ToArray(), StringComparer.OrdinalIgnoreCase));

    public Task<string?> WhoAmI(CancellationToken stop) => Task.FromResult(Who);

    public void Dispose()
    {
        // the one connection is handed out again
    }

    private Task<T> Do<T>(string what, Func<T> work)
    {
        if (!what.StartsWith("find", StringComparison.Ordinal) && !what.StartsWith("children", StringComparison.Ordinal))
        {
            Log.Add(what);
        }

        return Fail?.Invoke(what) is { } problem ? Task.FromException<T>(problem) : Task.FromResult(work());
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static LdapRow RowOf(Item item) => new(item.Dn, item.Values);

    private static byte[] BytesOf(object value) =>
        value as byte[] ?? Encoding.UTF8.GetBytes(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");

    private static string SidText(byte[] bytes)
    {
        var parts = Enumerable.Range(0, bytes[1]).Select(i => BitConverter.ToUInt32(bytes, 8 + (4 * i)));
        return $"S-{bytes[0]}-{bytes[7]}-{string.Join('-', parts)}";
    }

    private List<LdapRow> Search(List<Item> rows, string root, string filter, bool subtree, int limit) => [.. rows.Where(
        r => (subtree ? r.Dn.Length > 0 && Ldap.Under(r.Dn, root) : Same(r.Dn, root)) && Matches(filter, r))
        .Take(limit)
        .Select(RowOf)];

    private bool Matches(string filter, Item item)
    {
        var at = 0;
        return Part(filter, ref at, item);
    }

    // one (…) of a filter, it is an and, an or, a not or a single test
    private bool Part(string filter, ref int at, Item item)
    {
        at++; // (
        bool result;
        if (filter[at] is '&' or '|')
        {
            var and = filter[at++] == '&';
            result = and;
            while (filter[at] == '(')
            {
                var one = Part(filter, ref at, item);
                result = and ? result && one : result || one;
            }
        }
        else if (filter[at] == '!')
        {
            at++;
            result = !Part(filter, ref at, item);
        }
        else
        {
            var end = filter.IndexOf(')', at);
            result = Test(filter[at..end], item);
            at = end;
        }

        at++; // )
        return result;
    }

    private bool Test(string test, Item item)
    {
        var equals = test.IndexOf('=');
        var name = test[..equals];
        if (ChainIsMemberOf && name.StartsWith("memberOf:", StringComparison.OrdinalIgnoreCase))
        {
            name = "memberOf";
        }
        else if (name.Equals("userAccountControl:1.2.840.113556.1.4.803:", StringComparison.OrdinalIgnoreCase))
        {
            var bits = long.Parse(test[(equals + 1)..]);
            return item.Values.TryGetValue("userAccountControl", out var flags) && (long.Parse((string) flags[0]) & bits) == bits;
        }
        else if (name.EndsWith('>') || name.EndsWith('<') || name.Contains(':'))
        {
            // ranges and other bit tests, every row passes
            return true;
        }

        // AD takes a SID as text in a filter
        var isSid = name.Equals("objectSid", StringComparison.OrdinalIgnoreCase);
        var values = item.Values.GetValueOrDefault(name, [])
            .Select(value => isSid && value is byte[] sid ? SidText(sid) : value as string)
            .OfType<string>()
            .ToList();
        var wanted = test[(equals + 1)..];
        if (name.Equals("objectClass", StringComparison.OrdinalIgnoreCase) && wanted == "*")
        {
            return true;
        }

        var parts = wanted.Split('*').Select(part => Regex.Escape(Unescape(part)));
        var pattern = $"^{string.Join(".*", parts)}$";
        return values.Any(x => Regex.IsMatch(x, pattern, RegexOptions.IgnoreCase));
    }

    // \2a and the like
    private static string Unescape(string text) =>
        Regex.Replace(text, @"\\([0-9a-fA-F]{2})", match => ((char) Convert.ToInt32(match.Groups[1].Value, 16)).ToString());
}
