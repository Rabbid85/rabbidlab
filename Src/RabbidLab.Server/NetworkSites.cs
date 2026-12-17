namespace RabbidLab.Server;

/// <summary>A site in Active Directory Sites and Services: its name, what it is (its description or location), and its subnets.</summary>
public sealed record AdSite(string Name, string? About, List<AdSubnet> Subnets);

/// <summary>A subnet of an Active Directory site: its range and what it is.</summary>
public sealed record AdSubnet(string Cidr, string? About);

public sealed partial class DirectoryTools
{
    private const int MostSubnets = 5000;

    /// <summary>The sites in Active Directory Sites and Services with their IPv4 subnets, for scan jobs to choose from. A site with no subnets is left out.</summary>
    public async Task<List<AdSite>> SiteSubnets(CancellationToken stop)
    {
        using var ldap = await Open(stop);
        var config = (await ldap.Find("", "(objectClass=*)", false, ["configurationNamingContext"], 1, stop)).FirstOrDefault()?.Text("configurationNamingContext");
        if (config is null)
        {
            return [];
        }
        var sites = await ldap.Find($"CN=Sites,{config}", "(objectClass=site)", true, ["cn", "description", "location"], MostSubnets, stop);
        var subnets = await ldap.Find($"CN=Subnets,CN=Sites,{config}", "(objectClass=subnet)", true, ["cn", "siteObject", "description", "location"], MostSubnets, stop);
        var bySite = subnets.Where(s => s.Text("siteObject") is not null && (s.Text("cn") ?? "").Contains('.'))
            .GroupBy(s => Ldap.Name(s.Text("siteObject")!), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(s => new AdSubnet(s.Text("cn")!, s.Text("description") ?? s.Text("location"))).ToList(), StringComparer.OrdinalIgnoreCase);
        return [.. sites.Select(s => s.Text("cn") ?? Ldap.Name(s.Dn)).Where(bySite.ContainsKey).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(n => new AdSite(n, About(sites, n), bySite[n]))];
    }

    private static string? About(List<LdapRow> sites, string name)
    {
        var site = sites.FirstOrDefault(s => string.Equals(s.Text("cn") ?? Ldap.Name(s.Dn), name, StringComparison.OrdinalIgnoreCase));
        return site?.Text("description") ?? site?.Text("location");
    }
}
