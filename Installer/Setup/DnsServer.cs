using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.DirectoryServices.ActiveDirectory;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace RabbidLab.Setup;

/// <summary>the DNS server on a domain controller, over WMI</summary>
internal sealed class DnsServer
{
    private const string AliasClass = "MicrosoftDNS_CNAMEType";

    private readonly ManagementScope scope;

    public string Address { get; }

    public DnsServer(string address)
    {
        Address = address;
        scope = new ManagementScope($@"\\{address}\root\MicrosoftDNS", new ConnectionOptions
        {
            Impersonation = ImpersonationLevel.Impersonate,
            Authentication = AuthenticationLevel.PacketPrivacy,
            Timeout = TimeSpan.FromSeconds(30),
        });
        scope.Connect();
    }

    /// <summary>null when it doesn't answer or has no DNS; throws when the account has no rights there</summary>
    public static DnsServer TryConnect(string address, out Exception problem)
    {
        problem = null;
        try
        {
            return new DnsServer(address);
        }
        catch (Exception e) when (!IsNoRights(e) && (e is COMException || e is ManagementException))
        {
            problem = e;
            return null;
        }
    }

    /// <summary>this domain's domain controllers, the nearest first</summary>
    public static IEnumerable<string> Nearest()
    {
        using var domain = Domain.GetComputerDomain();
        var nearest = NearestIn(domain);
        if (nearest != null)
        {
            yield return nearest;
        }

        foreach (DomainController controller in domain.DomainControllers)
        {
            using (controller)
            {
                if (!string.Equals(controller.Name, nearest, StringComparison.OrdinalIgnoreCase))
                {
                    yield return controller.Name;
                }
            }
        }
    }

    /// <summary>asks the nearest domain controller with DNS; throws a DnsProblem when there is none</summary>
    public static DnsFacts ReadFacts(string name)
    {
        var skipped = new List<string>();
        foreach (var address in Nearest())
        {
            var server = TryConnect(address, out var problem);
            if (server != null)
            {
                return server.FactsAbout(DnsPlan.Clean(name));
            }

            var hasNoDns = problem is ManagementException e && e.ErrorCode == ManagementStatus.InvalidNamespace;
            skipped.Add(hasNoDns ? $"{address} does not have the DNS Server role installed" : $"{address} did not respond");
        }

        throw new DnsProblem(skipped.Count == 0 ? "no domain controller responded" : string.Join(", ", skipped));
    }

    public static bool IsNoRights(Exception e) =>
        e is UnauthorizedAccessException || (e is ManagementException denied && denied.ErrorCode == ManagementStatus.AccessDenied);

    public List<DnsRecordInfo> Records(string zone, string name)
    {
        return RecordObjects(zone, name)
            .Select(record => new DnsRecordInfo
            {
                Type = ((string) record["__CLASS"] ?? "").Replace("MicrosoftDNS_", "").Replace("Type", "").ToUpperInvariant(),
                Data = (string) record["RecordData"] ?? "",
            })
            .ToList();
    }

    public bool HasAlias(string zone, string name, string target) => Aliases(zone, name, target).Any();

    public void CreateAlias(string zone, string name, string target)
    {
        using var alias = new ManagementClass(scope, new ManagementPath(AliasClass), null);
        var values = alias.GetMethodParameters("CreateInstanceFromPropertyData");
        values["DnsServerName"] = Address;
        values["ContainerName"] = zone;
        values["OwnerName"] = name;
        values["PrimaryName"] = target + ".";
        alias.InvokeMethod("CreateInstanceFromPropertyData", values, null);
    }

    /// <summary>false when there was none that points to the target</summary>
    public bool DeleteAlias(string zone, string name, string target)
    {
        var aliases = Aliases(zone, name, target).ToList();
        foreach (var alias in aliases)
        {
            alias.Delete();
        }

        return aliases.Count > 0;
    }

    private static string NearestIn(Domain domain)
    {
        try
        {
            using var nearest = domain.FindDomainController();
            return nearest.Name;
        }
        catch (ActiveDirectoryObjectNotFoundException)
        {
            return null;
        }
    }

    private DnsFacts FactsAbout(string name)
    {
        var facts = new DnsFacts
        {
            Name = name,
            Server = Address.ToLowerInvariant(),
            Target = DnsPlan.Clean(ThisComputer.FullName),
            MyAddresses = ThisComputer.Addresses(),
            Zones = Zones(),
        };

        var zone = DnsPlan.ZoneFor(name, facts.Zones);
        if (zone != null)
        {
            facts.Records = Records(DnsPlan.Clean(zone.Name), name);
        }

        facts.TargetAddresses = AddressesOf(facts.Target, facts.Zones);
        facts.ClashingComputer = OtherComputerNamed(name, facts.Target);
        return facts;
    }

    private List<string> AddressesOf(string computer, List<DnsZoneInfo> zones)
    {
        var zone = DnsPlan.ZoneFor(computer, zones);
        if (zone == null)
        {
            return Dns.GetHostAddresses(computer)
                .Where(address => address.AddressFamily == AddressFamily.InterNetwork)
                .Select(address => address.ToString())
                .ToList();
        }

        return Records(DnsPlan.Clean(zone.Name), computer)
            .Where(record => record.Type == "A")
            .Select(record => record.Data.Trim())
            .ToList();
    }

    private List<DnsZoneInfo> Zones()
    {
        const uint primary = 1;
        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Name, ZoneType, Reverse FROM MicrosoftDNS_Zone"));
        return searcher.Get()
            .Cast<ManagementObject>()
            .Select(zone => new DnsZoneInfo
            {
                Name = (string) zone["Name"] ?? "",
                Primary = Convert.ToUInt32(zone["ZoneType"] ?? 0u) == primary,
                Reverse = zone["Reverse"] is bool reverse && reverse,
            })
            .ToList();
    }

    private IEnumerable<ManagementObject> Aliases(string zone, string name, string target)
    {
        return RecordObjects(zone, name)
            .Where(record => (string) record["__CLASS"] == AliasClass && DnsPlan.Clean((string) record["RecordData"]) == target);
    }

    // both names go into the query as they are
    private List<ManagementObject> RecordObjects(string zone, string name)
    {
        if (!Choices.IsDnsName(zone) || !Choices.IsDnsName(name))
        {
            throw new DnsProblem($"{name} is not a valid DNS name");
        }

        var query = new ObjectQuery($"SELECT * FROM MicrosoftDNS_ResourceRecord WHERE ContainerName = '{zone}' AND OwnerName = '{name}'");
        using var searcher = new ManagementObjectSearcher(scope, query);
        return searcher.Get().Cast<ManagementObject>().ToList();
    }

    // its own record would clash with the alias
    private static string OtherComputerNamed(string name, string target)
    {
        var label = name.Split('.')[0];
        var isInDomain = name == label + "." + DnsPlan.Clean(ThisComputer.Domain);
        var filter = $"(&(objectCategory=computer)(|(dNSHostName={name}){(isInDomain ? $"(sAMAccountName={label}$)" : "")}))";
        try
        {
            using var root = new DirectoryEntry("LDAP://" + ThisComputer.Domain);
            using var searcher = new DirectorySearcher(root, filter, new[] { "dNSHostName", "name" }) { SizeLimit = 5 };
            using var found = searcher.FindAll();
            foreach (SearchResult computer in found)
            {
                if (DnsPlan.Clean(ValueOf(computer, "dNSHostName")) != target)
                {
                    return ValueOf(computer, "name") ?? name;
                }
            }
        }
        catch (COMException)
        {
            // the domain can't be searched, a record it has still shows up in DNS
        }

        return null;
    }

    private static string ValueOf(SearchResult result, string attribute)
    {
        var values = result.Properties[attribute];
        return values.Count > 0 ? values[0] as string : null;
    }
}
