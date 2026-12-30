namespace RabbidLab.Server;

/// <summary>the ranges Scan now and a Scan step can choose from</summary>
internal static class NetworkOffer
{
    /// <summary>this server's own networks, the Active Directory sites' subnets and what was typed in before</summary>
    public static async Task<object> Read(
        INetProbe probe,
        DirectoryTools directory,
        IEnumerable<ScanTarget> used,
        CancellationToken stop)
    {
        List<AdSite> sites = [];
        string? siteProblem = null;
        try
        {
            sites = await directory.SiteSubnets(stop);
        }
        catch (ToolProblem problem)
        {
            siteProblem = problem.Message;
        }

        var server = Environment.MachineName;
        var local = probe.LocalNetworks().Select(net => Range(net.Cidr, net.Name, net.From, net.Vpn));
        var groups = new List<object> { Group("This server", $"{server}'s own networks", local) };
        groups.AddRange(sites.Select(site => Group(
            site.Name,
            site.About ?? "Active Directory site",
            site.Subnets.Select(subnet => Range(subnet.Cidr, subnet.About ?? subnet.Cidr, $"Active Directory site {site.Name}")))));

        var typed = used.Where(target => target.Site is null).DistinctBy(target => target.Cidr).ToList();
        if (typed.Count > 0)
        {
            var ranges = typed.Select(target => Range(target.Cidr, target.Name, "Typed in"));
            groups.Add(Group(ScanSteps.TypedGroup, "Typed in by hand", ranges));
        }
        return new { server, groups, siteProblem };
    }

    private static object Group(string key, string about, IEnumerable<object> ranges) => new { key, about, ranges };

    private static object Range(string cidr, string name, string from, bool vpn = false)
    {
        var normal = Cidr.Normal(cidr);
        return new
        {
            cidr = normal ?? cidr,
            name,
            size = Cidr.Size(cidr),
            from,
            vpn,
            scannable = normal is not null,
        };
    }
}
