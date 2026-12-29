using System.Collections.Concurrent;

namespace RabbidLab.Server;

public static partial class Ldap
{
    /// <summary>the most AD sends in one answer, anything over it is read in pages</summary>
    public const int PageSize = 1000;

    /// <summary>for when half a list is worse than a slow one</summary>
    public const int WholeDomain = 100_000;

    internal const string WhoAmIOid = "1.3.6.1.4.1.4203.1.11.3";

    // these come back as bytes, the rest as text
    private static readonly HashSet<string> Binary = new(StringComparer.OrdinalIgnoreCase)
    {
        "objectSid",
        "objectGUID",
        "nTSecurityDescriptor",
        "tokenGroups",
        "dNSProperty",
    };

    // a domain never changes its NetBIOS name, so once is enough
    private static readonly ConcurrentDictionary<string, string> NetBiosNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>null means a wrong password, a domain nobody can reach throws DirectoryProblem</summary>
    public static async Task<ILdap?> Open(string domain, string host, string username, string password, CancellationToken stop)
    {
        var name = username.Trim();
        if (name.Length == 0 || password.Length == 0)
        {
            return null;
        }

        if (OperatingSystem.IsWindows())
        {
            return await Task.Run(() => WindowsLdap.Open(domain, host, name, password), stop);
        }

        var hasDomain = name.Contains('\\') || name.Contains('@');
        return await ManagedLdap.Open(domain, host, hasDomain ? name : $"{name}@{domain}", password, stop);
    }

    /// <summary>as this computer on Windows, with no account at all anywhere else</summary>
    public static async Task<ILdap?> OpenAnonymous(string domain, string host, CancellationToken stop) =>
        OperatingSystem.IsWindows()
            ? await Task.Run(() => WindowsLdap.Open(domain, host, "", null), stop)
            : await ManagedLdap.Open(domain, host, null, null, stop);

    /// <summary>one object by its DN, null when it's gone</summary>
    public static async Task<LdapRow?> Read(this ILdap ldap, string dn, string[] attributes, CancellationToken stop) =>
        (await ldap.Find(dn, "(objectClass=*)", false, attributes, 1, stop)).FirstOrDefault();

    /// <summary>the first match in the whole domain</summary>
    public static async Task<LdapRow?> FindFirst(this ILdap ldap, string filter, string[] attributes, CancellationToken stop) =>
        (await ldap.Find(ldap.BaseDn, filter, true, attributes, 1, stop)).FirstOrDefault();

    /// <summary>null when nobody will say</summary>
    public static async Task<string?> ReadConfigDn(this ILdap ldap, CancellationToken stop) =>
        (await ldap.Read("", ["configurationNamingContext"], stop))?.Text("configurationNamingContext");

    /// <summary>null when this account isn't allowed to read it</summary>
    public static async Task<byte[]?> ReadDacl(this ILdap ldap, string dn, CancellationToken stop) =>
        (await ldap.Read(dn, ["nTSecurityDescriptor"], stop))?.Bytes("nTSecurityDescriptor");

    /// <summary>goes by who the server says signed in, OTHER\bob isn't this domain's bob</summary>
    public static async Task<LdapRow?> Bound(ILdap ldap, string typed, string[] attributes, CancellationToken stop)
    {
        async Task<LdapRow?> FindUser(string attribute, string value)
        {
            var filter = $"(&(objectCategory=person)(objectClass=user)({attribute}={ActiveDirectory.Escape(value)}))";
            return await ldap.FindFirst(filter, attributes, stop);
        }

        if (Who(await ldap.WhoAmI(stop)) is { } who && await ReadNetBiosName(ldap, stop) is { } ours)
        {
            if (!string.Equals(who.Domain, ours, StringComparison.OrdinalIgnoreCase))
            {
                throw new DirectoryProblem($"{who.Domain}\\{who.Name} is an account in another domain.");
            }

            return await FindUser("sAMAccountName", who.Name);
        }

        // server didn't say, so go by what was typed, whole UPN first
        var name = typed.Trim();
        if (name.Contains('@') && !name.Contains('\\') && await FindUser("userPrincipalName", name) is { } user)
        {
            return user;
        }

        return await FindUser("sAMAccountName", Account(name));
    }

    /// <summary>splits the u:DOMAIN\name from WhoAmI, null for anything else</summary>
    public static (string Domain, string Name)? Who(string? authzId)
    {
        var id = authzId?.Trim() ?? "";
        if (id.StartsWith("u:", StringComparison.OrdinalIgnoreCase))
        {
            id = id[2..];
        }

        var slash = id.IndexOf('\\');
        return slash > 0 && slash < id.Length - 1 ? (id[..slash], id[(slash + 1)..]) : null;
    }

    internal static bool IsBinary(string attribute) => Binary.Contains(attribute);

    internal static string CleanMessage(string message) => message.Trim().TrimEnd('\0', '.');

    private static async Task<string?> ReadNetBiosName(ILdap ldap, CancellationToken stop)
    {
        if (NetBiosNames.TryGetValue(ldap.BaseDn, out var known))
        {
            return known;
        }

        try
        {
            if (await ldap.ReadConfigDn(stop) is not { } config)
            {
                return null;
            }

            var filter = $"(&(objectClass=crossRef)(nCName={ActiveDirectory.Escape(ldap.BaseDn)}))";
            var domains = await ldap.Find($"CN=Partitions,{config}", filter, true, ["nETBIOSName"], 1, stop);
            var name = domains.FirstOrDefault()?.Text("nETBIOSName");
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            NetBiosNames[ldap.BaseDn] = name;
            return name;
        }
        catch (LdapRefused)
        {
            // not allowed to read it, Bound goes by the typed name then
            return null;
        }
    }
}
