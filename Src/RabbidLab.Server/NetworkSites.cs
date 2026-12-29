namespace RabbidLab.Server;

/// <summary>a site from Active Directory Sites and Services</summary>
public sealed record AdSite(string Name, string? About, List<AdSubnet> Subnets);

public sealed record AdSubnet(string Cidr, string? About);

public sealed partial class DirectoryTools
{
    private const int MostSubnets = 5000;

    /// <summary>only sites with an IPv4 subnet, there's nothing to scan in the others</summary>
    public async Task<List<AdSite>> SiteSubnets(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        if (await ad.Connection.ReadConfigDn(stop) is not { } config)
        {
            return [];
        }

        var siteRows = await ad.Connection.Find(
            $"CN=Sites,{config}",
            "(objectClass=site)",
            true,
            ["cn", "description", "location"],
            MostSubnets,
            stop);
        var subnetRows = await ad.Connection.Find(
            $"CN=Subnets,CN=Sites,{config}",
            "(objectClass=subnet)",
            true,
            ["cn", "siteObject", "description", "location"],
            MostSubnets,
            stop);
        var subnets = subnetRows
            .Where(row => row.Text("siteObject") is not null && row.Text("cn")?.Contains('.') == true)
            .ToLookup(row => Ldap.Name(row.Text("siteObject")!), ToSubnet, StringComparer.OrdinalIgnoreCase);
        return
        [
            .. siteRows
                .Select(row => ToSite(row, subnets))
                .Where(site => site.Subnets.Count > 0)
                .OrderBy(site => site.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }

    private static AdSite ToSite(LdapRow row, ILookup<string, AdSubnet> subnets)
    {
        var name = row.Text("cn") ?? Ldap.Name(row.Dn);
        return new AdSite(name, AboutPlace(row), [.. subnets[name]]);
    }

    private static AdSubnet ToSubnet(LdapRow row) => new(row.Text("cn")!, AboutPlace(row));

    private static string? AboutPlace(LdapRow row) => row.Text("description") ?? row.Text("location");
}
