namespace RabbidLab.Server;

/// <summary>a DC from DNS, and whether it answers on the LDAP port</summary>
public sealed record FoundController(string Name, bool Online, int? Ms);

/// <summary>the Active Directory domains this server can find, and their DCs</summary>
public interface IDomainFinder
{
    Task<IReadOnlyList<string>> Domains(CancellationToken stop);

    /// <summary>fastest first</summary>
    Task<IReadOnlyList<FoundController>> Controllers(string domain, CancellationToken stop);

    /// <summary>for the sign-in page, null when one of them answers</summary>
    Task<NoController?> WhyNone(string domain, IReadOnlyList<FoundController> found, CancellationToken stop) => Task.FromResult<NoController?>(null);

    /// <summary>the chosen DC, or the fastest one, or just the domain's name</summary>
    async Task<string> Host(string domain, string? server, CancellationToken stop)
    {
        if (!string.IsNullOrWhiteSpace(server))
        {
            return server.Trim().ToLowerInvariant();
        }

        var controllers = await Controllers(domain, stop);
        return controllers.FirstOrDefault(controller => controller.Online)?.Name ?? domain;
    }
}

/// <summary>what looking for a DC came to. Vpn is the one this server is connected to, Unresolved a DC that DNS has no address for</summary>
public sealed record ControllerSearch(
    string Domain,
    string Server,
    string? Vpn,
    int Found,
    string? Unresolved);

/// <summary>why no DC answers, as the sign-in page says it</summary>
public sealed record NoController(string Title, string Text)
{
    public static NoController For(ControllerSearch search)
    {
        var (domain, server, vpn, found, unresolved) = search;
        var who = $"The {Product.Title} server ({server})";
        if (vpn is not null)
        {
            return new("VPN detected.", $"{who} is connected to a VPN ({vpn}) and can't reach a domain controller for {domain}. Disconnect from the VPN, or use a local account.");
        }

        if (found == 0)
        {
            return new("Domain controllers not found.", $"{who} finds no domain controllers for {domain} in DNS. Check that it is on the {domain} network and uses its DNS servers, or use a local account.");
        }

        if (unresolved is not null)
        {
            return new("Domain controllers not found.", $"{who} can't look up {unresolved} in DNS. Check that it is on the {domain} network and uses its DNS servers, or use a local account.");
        }

        return new("Domain controllers not reachable.", $"{who} can't reach a domain controller for {domain}. Check its network connection and any firewall in between, or use a local account.");
    }
}
