using System.DirectoryServices;
using System.DirectoryServices.ActiveDirectory;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using RabbidLab.Setup;

namespace RabbidLab.Server;

/// <summary>DNS on a domain controller over WMI, with the account somebody typed</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsConsoleDns : IConsoleDns
{
    private const int WrongPassword = unchecked((int) 0x8007052E);
    private const int AccessDenied = unchecked((int) 0x80070005);
    private const string AliasClass = "MicrosoftDNS_CNAMEType";

    private readonly Lazy<string?> domain = new(ReadDomain);

    public string? Domain => domain.Value;

    public string Target
    {
        get
        {
            var suffix = Addresses.ComputerDomain();
            var name = Environment.MachineName.ToLowerInvariant();
            return suffix.Length == 0 ? name : $"{name}.{suffix}";
        }
    }

    public (NameLeads Leads, string Where) Lookup(string name)
    {
        ForgetLookup(name);
        try
        {
            var entry = Dns.GetHostEntry(name);
            var ownIps = new HashSet<string>(ConsoleNames.Ips()) { "127.0.0.1", "::1" };
            if (string.Equals(entry.HostName, Target, StringComparison.OrdinalIgnoreCase)
                || entry.AddressList.Any(a => ownIps.Contains(a.ToString())))
            {
                return (NameLeads.Here, entry.HostName);
            }

            var ip = entry.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            return (NameLeads.Elsewhere, ip?.ToString() ?? entry.HostName);
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            return (NameLeads.Nowhere, "");
        }
    }

    public DnsFacts Read(string name, DnsLogin login) => InPlainWords(() => ReadFacts(DnsPlan.Clean(name), login));

    public void Add(DnsFacts facts, string zone, DnsLogin login) =>
        InPlainWords(() =>
        {
            AddAlias(facts, zone, login);
            return true;
        });

    public string Remove(DnsAlias alias, DnsLogin login) => InPlainWords(() => RemoveAlias(alias, login));

    /// <summary>why the account was turned down, null when it's something else</summary>
    public static string? Refused(Exception e)
    {
        if (e is COMException { HResult: WrongPassword })
        {
            return "The username or password is incorrect.";
        }

        var isDenied = e is UnauthorizedAccessException
            or ManagementException { ErrorCode: ManagementStatus.AccessDenied }
            or COMException { HResult: AccessDenied };
        return isDenied ? "Access denied. The account needs DNS admin rights, such as membership in Domain Admins or DnsAdmins." : null;
    }

    private static string? ReadDomain()
    {
        try
        {
            using var computerDomain = System.DirectoryServices.ActiveDirectory.Domain.GetComputerDomain();
            return computerDomain.Name.ToLowerInvariant();
        }
        catch (Exception e) when (e is ActiveDirectoryObjectNotFoundException or ActiveDirectoryOperationException or COMException)
        {
            return null;
        }
    }

    private static T InPlainWords<T>(Func<T> work)
    {
        try
        {
            return work();
        }
        catch (ActiveDirectoryObjectNotFoundException)
        {
            throw new DnsProblem("No domain controller responded.");
        }
        catch (Exception e) when (e is COMException or ManagementException or UnauthorizedAccessException or ActiveDirectoryOperationException)
        {
            throw new DnsProblem(Refused(e) ?? Unreachable(e));
        }
    }

    private static string Unreachable(Exception e) => $"The DNS server is unreachable: {e.Message.Trim().TrimEnd('.')}.";

    private DnsFacts ReadFacts(string name, DnsLogin login)
    {
        var skipped = new List<string>();
        foreach (var server in DnsServers())
        {
            var (scope, failure) = TryConnect(server, login);
            if (scope is not null)
            {
                return ReadFacts(scope, server, name, login);
            }

            var hasNoDns = failure is ManagementException { ErrorCode: ManagementStatus.InvalidNamespace };
            skipped.Add(hasNoDns ? $"{server} does not have the DNS Server role" : $"{server} is unreachable");
        }

        throw new DnsProblem(skipped.Count == 0
            ? "No domain controller responded."
            : $"No DNS server is available: {string.Join(", ", skipped)}.");
    }

    private DnsFacts ReadFacts(ManagementScope scope, string server, string name, DnsLogin login)
    {
        var target = DnsPlan.Clean(Target);
        var facts = new DnsFacts
        {
            Name = name,
            Server = server.ToLowerInvariant(),
            Target = target,
            MyAddresses = ConsoleNames.Ips(),
            Zones = Zones(scope),
        };
        if (DnsPlan.ZoneFor(name, facts.Zones) is { } zone)
        {
            facts.Records = Records(scope, DnsPlan.Clean(zone.Name), name);
        }

        if (DnsPlan.ZoneFor(target, facts.Zones) is { } targetZone)
        {
            var records = Records(scope, DnsPlan.Clean(targetZone.Name), target);
            facts.TargetAddresses = [.. records.Where(r => r.Type == "A").Select(r => r.Data.Trim())];
        }
        else
        {
            var addresses = Dns.GetHostAddresses(target).Where(a => a.AddressFamily == AddressFamily.InterNetwork);
            facts.TargetAddresses = [.. addresses.Select(a => a.ToString())];
        }

        facts.ClashingComputer = OtherComputerNamed(name, target, login);
        return facts;
    }

    private void AddAlias(DnsFacts facts, string zone, DnsLogin login)
    {
        var server = facts.Server;
        var name = facts.Name;
        var scope = Connect(server, login);
        using (var type = new ManagementClass(scope, new ManagementPath(AliasClass), null))
        {
            var record = type.GetMethodParameters("CreateInstanceFromPropertyData");
            record["DnsServerName"] = server;
            record["ContainerName"] = zone;
            record["OwnerName"] = name;
            record["PrimaryName"] = facts.Target + ".";
            type.InvokeMethod("CreateInstanceFromPropertyData", record, null);
        }

        if (!Records(scope, zone, name).Any(r => r.Type == "CNAME" && DnsPlan.Clean(r.Data) == facts.Target))
        {
            throw new DnsProblem($"{server} accepted the record for {name}, but it is not in the {zone} zone. Check the zone on {server}.");
        }

        ForgetLookup(name);
    }

    private string RemoveAlias(DnsAlias alias, DnsLogin login)
    {
        var name = DnsPlan.Clean(alias.Name);
        var target = DnsPlan.Clean(alias.Target);
        Exception? last = null;
        var others = DnsServers().Where(s => !string.Equals(s, alias.Server, StringComparison.OrdinalIgnoreCase));
        foreach (var server in others.Prepend(alias.Server))
        {
            var (scope, failure) = TryConnect(server, login);
            if (scope is null)
            {
                last = failure;
                continue;
            }

            var ours = RecordObjects(scope, alias.Zone, name).Where(r => PointsAt(r, target)).ToList();
            if (ours.Count == 0)
            {
                return Records(scope, alias.Zone, name).Count == 0
                    ? $"The DNS record for {name} was already removed."
                    : $"The DNS record for {name} now points to another target, so it was not changed.";
            }

            ours.ForEach(r => r.Delete());
            ForgetLookup(name);
            return $"Removed the alias {name} from DNS on {server}.";
        }

        throw new DnsProblem(last is null ? "No domain controller responded." : Unreachable(last));
    }

    // the nearest domain controller first
    private static List<string> DnsServers()
    {
        var servers = new List<string>();
        using var computerDomain = System.DirectoryServices.ActiveDirectory.Domain.GetComputerDomain();
        try
        {
            using var nearest = computerDomain.FindDomainController();
            servers.Add(nearest.Name);
        }
        catch (ActiveDirectoryObjectNotFoundException)
        {
            // none answered just now, all of them get a try below
        }

        foreach (DomainController controller in computerDomain.DomainControllers)
        {
            using (controller)
            {
                if (!servers.Contains(controller.Name, StringComparer.OrdinalIgnoreCase))
                {
                    servers.Add(controller.Name);
                }
            }
        }

        return servers;
    }

    // a server that can't be reached is skipped, a refused account is refused by all of them
    private (ManagementScope? Scope, Exception? Failure) TryConnect(string server, DnsLogin login)
    {
        try
        {
            return (Connect(server, login), null);
        }
        catch (Exception e) when (e is COMException or ManagementException && Refused(e) is null)
        {
            return (null, e);
        }
    }

    private ManagementScope Connect(string server, DnsLogin login)
    {
        var options = new ConnectionOptions
        {
            Impersonation = ImpersonationLevel.Impersonate,
            Authentication = AuthenticationLevel.PacketPrivacy,
            Timeout = TimeSpan.FromSeconds(30),
        };

        // WMI takes no login for the computer it's on, on a domain controller the service is an admin anyway
        var isHere = string.Equals(server, Target, StringComparison.OrdinalIgnoreCase)
            || string.Equals(server.Split('.')[0], Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        if (!isHere)
        {
            options.Username = login.Username;
            options.Password = login.Password;
        }

        var scope = new ManagementScope($@"\\{server}\root\MicrosoftDNS", options);
        scope.Connect();
        return scope;
    }

    private static List<DnsZoneInfo> Zones(ManagementScope scope)
    {
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Name, ZoneType, Reverse FROM MicrosoftDNS_Zone"));
        return [.. searcher.Get().Cast<ManagementObject>().Select(ZoneOf)];
    }

    private static DnsZoneInfo ZoneOf(ManagementObject zone) => new()
    {
        Name = (string?) zone["Name"] ?? "",
        Primary = Convert.ToUInt32(zone["ZoneType"] ?? 0u) == 1,
        Reverse = zone["Reverse"] is true,
    };

    private static List<DnsRecordInfo> Records(ManagementScope scope, string zone, string name) =>
        [.. RecordObjects(scope, zone, name).Select(RecordOf)];

    // MicrosoftDNS_CNAMEType is a CNAME
    private static DnsRecordInfo RecordOf(ManagementObject record) => new()
    {
        Type = ((string?) record["__CLASS"] ?? "").Replace("MicrosoftDNS_", "").Replace("Type", "").ToUpperInvariant(),
        Data = (string?) record["RecordData"] ?? "",
    };

    private static List<ManagementObject> RecordObjects(ManagementScope scope, string zone, string name)
    {
        // both go into the query, so nothing but a DNS name gets through
        if (!ConsoleNames.IsDnsName(zone) || !ConsoleNames.IsDnsName(name))
        {
            throw new DnsProblem($"{name} is not a valid DNS name.");
        }

        var query = $"SELECT * FROM MicrosoftDNS_ResourceRecord WHERE ContainerName = '{zone}' AND OwnerName = '{name}'";
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(query));
        return [.. searcher.Get().Cast<ManagementObject>()];
    }

    private static bool PointsAt(ManagementObject record, string target) =>
        (string?) record["__CLASS"] == AliasClass && DnsPlan.Clean((string?) record["RecordData"]) == target;

    // a computer in AD with this name would register over the alias
    private string? OtherComputerNamed(string name, string target, DnsLogin login)
    {
        var label = name.Split('.')[0];
        var isInDomain = name == $"{label}.{Domain}";
        var byAccount = isInDomain ? $"(sAMAccountName={label}$)" : "";
        var filter = $"(&(objectCategory=computer)(|(dNSHostName={name}){byAccount}))";
        try
        {
            using var root = new System.DirectoryServices.DirectoryEntry($"LDAP://{Domain}", login.Username, login.Password);
            using var searcher = new DirectorySearcher(root, filter, ["dNSHostName", "name"]) { SizeLimit = 5 };
            using var found = searcher.FindAll();
            foreach (SearchResult computer in found)
            {
                if (DnsPlan.Clean(FirstValue(computer, "dNSHostName")) != target)
                {
                    return FirstValue(computer, "name") ?? name;
                }
            }
        }
        catch (COMException)
        {
            // can't search the domain, DNS still shows a record that's there
        }

        return null;
    }

    private static string? FirstValue(SearchResult found, string attribute)
    {
        var values = found.Properties[attribute];
        return values.Count > 0 ? values[0] as string : null;
    }

    // Windows would answer the next lookup from memory
    private static void ForgetLookup(string name)
    {
        try
        {
            DnsFlushResolverCacheEntry(name);
        }
        catch (EntryPointNotFoundException)
        {
            // old Windows, it runs out by itself
        }
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCacheEntry_W", CharSet = CharSet.Unicode)]
    private static extern bool DnsFlushResolverCacheEntry(string name);
}
