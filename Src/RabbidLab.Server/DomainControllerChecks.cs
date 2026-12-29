using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>how many domain controllers there are, and whether they're any good</summary>
internal static partial class DomainControllerChecks
{
    private const int ControllersListed = 50;

    // dfsrmig sets this when it's done
    private const int MigratedToDfs = 48;

    public static async Task Run(DomainReport report)
    {
        await report.Try("dcs", "Domain controllers", () => CheckControllers(report));
        await report.Try("sysvol", "SYSVOL replication", () => CheckSysvol(report));
        if (report.Config is { } config)
        {
            await report.Try("subnets", "Domain controllers in an AD subnet", () => CheckSubnets(report, config));
        }
    }

    private static Task<List<LdapRow>> FindControllers(DomainReport report, params string[] attributes) =>
        report.Ad.Connection.Find(
            report.Ad.BaseDn,
            $"(&{DomainFilters.Computers}{DomainFilters.Controller})",
            true,
            attributes,
            ControllersListed,
            report.Ad.Stop);

    private static async Task CheckControllers(DomainReport report)
    {
        var controllers = await FindControllers(report, "cn", "operatingSystem");
        var names = controllers.Select(controller => controller.Text("cn"));
        report.Add(new AdSetting
        {
            Key = "dcs",
            Name = "Domain controllers",
            Now = $"{controllers.Count}: {string.Join(", ", names)}",
            Recommended = "2 or more",
            Tone = controllers.Count >= 2 ? "good" : "warn",
            About = "With only one domain controller, nobody can sign in while it is offline.",
        });

        var systems = controllers.Select(controller => controller.Text("operatingSystem")).OfType<string>().ToList();
        var oldest = systems.Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        report.Add(new AdSetting
        {
            Key = "dcos",
            Name = "Oldest domain controller OS",
            Now = oldest ?? "Unknown",
            Recommended = "Windows Server 2016 or later",
            Tone = systems.Any(IsOutOfSupport) ? "warn" : "good",
            About = "Older Windows Server versions are out of support.",
        });
    }

    private static bool IsOutOfSupport(string system) => OldServer().IsMatch(system);

    [GeneratedRegex("200[038]|2012")]
    private static partial Regex OldServer();

    private static async Task CheckSysvol(DomainReport report)
    {
        var system = $"CN=System,{report.Ad.BaseDn}";
        var hasFrs = await report.Ad.Read($"CN=File Replication Service,{system}", "cn") is not null;
        var settings = await report.Ad.Read($"CN=DFSR-GlobalSettings,{system}", "msDFSR-Flags");
        var isOld = hasFrs && settings?.Number("msDFSR-Flags") != MigratedToDfs;
        report.Add(new AdSetting
        {
            Key = "sysvol",
            Name = "SYSVOL replication",
            Now = isOld ? "FRS (deprecated)" : "DFS Replication",
            Recommended = "DFS Replication",
            Tone = isOld ? "bad" : "good",
            About = "FRS is removed from current Windows Server versions, and a domain that still uses it cannot add new domain controllers.",
            Fix = isOld ? "Migrate SYSVOL to DFS Replication with dfsrmig." : null,
        });
    }

    private static async Task CheckSubnets(DomainReport report, string config)
    {
        var rows = await report.Ad.Connection.Find(
            $"CN=Subnets,CN=Sites,{config}",
            "(objectClass=subnet)",
            true,
            ["cn"],
            Ldap.PageSize,
            report.Ad.Stop);
        var subnets = rows.Select(row => row.Text("cn") ?? Ldap.Name(row.Dn)).ToList();
        var controllers = await FindControllers(report, "cn", "dNSHostName", "objectClass", "sAMAccountName");
        var outside = new List<AdMember>();
        foreach (var controller in controllers)
        {
            var addresses = await FindAddresses(controller.Text("dNSHostName"), report.Ad.Stop);
            if (addresses.Length > 0 && !addresses.Any(address => subnets.Any(subnet => IsInSubnet(address, subnet))))
            {
                var where = $"No subnet defined for {string.Join<IPAddress>(", ", addresses)}";
                outside.Add(report.ToMember(controller) with { Where = where });
            }
        }

        report.AddFound(
            new DomainCheck
            {
                Key = "subnets",
                Name = "Domain controllers in an AD subnet",
                One = "controller",
                Many = "controllers",
                Recommended = "All in a defined subnet",
                About = "Without a subnet, clients may authenticate at the wrong site and replication may not be optimal.",
                Fix = "Add the subnet in Active Directory Sites and Services.",
                Tone = "warn",
            },
            outside);
    }

    // empty when DNS doesn't know it
    private static async Task<IPAddress[]> FindAddresses(string? host, CancellationToken stop)
    {
        if (host is null)
        {
            return [];
        }

        try
        {
            return await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, stop);
        }
        catch (SocketException)
        {
            return [];
        }
    }

    private static bool IsInSubnet(IPAddress address, string subnet) =>
        IPNetwork.TryParse(subnet, out var network) && network.Contains(address);
}
