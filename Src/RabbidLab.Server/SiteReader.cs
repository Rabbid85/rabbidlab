using System.Net;

namespace RabbidLab.Server;

/// <summary>what a site says about itself. Served is true when it has the icon we asked about</summary>
public sealed record LinkLook(
    string? Name,
    string? Description,
    string? Address,
    string? Icon,
    string? Problem,
    string? IconFrom = null,
    bool Served = false);

/// <summary>Guarded is only off in tests. Describe uses our own description for products we know, Icon is one to look for</summary>
public sealed record LookOptions(bool Guarded = true, bool Describe = false, string? Icon = null);

/// <summary>Fill in on Add a link: the site's name, description, IP and icon</summary>
public static class SiteReader
{
    /// <summary>for all of it together</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);

    public static async Task<LinkLook> Look(string? address, LookOptions options, CancellationToken stop)
    {
        if (Links.Clean(address) is not { } url)
        {
            return new LinkLook(null, null, null, null, "Enter a valid URL.");
        }

        var site = new Uri(url);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(Timeout);
        var ip = await SiteAddress.IpOf(site.Host, timeout.Token);
        if (site.Scheme is not ("http" or "https"))
        {
            return new LinkLook(site.Host, Known(options, site.Host, url), ip?.ToString(), null, null);
        }

        try
        {
            return await Read(site, ip, options, timeout.Token);
        }
        catch (Exception e) when (SiteHttp.IsNoAnswer(e))
        {
            var name = await LocalName(ip, stop) ?? site.Host;
            var why = SiteHttp.IsRefused(e)
                ? $"is on this server or a link-local address, which {Product.Title} does not read"
                : "did not respond";
            return new LinkLook(name, Known(options, name, url), ip?.ToString(), null, $"{site.Host} {why}. Enter the details manually.");
        }
    }

    private static async Task<LinkLook> Read(Uri site, IPAddress? ip, LookOptions options, CancellationToken stop)
    {
        var http = options.Guarded ? SiteHttp.Guarded : SiteHttp.Any;
        var page = await SiteHttp.ReadPage(http, site, stop);

        // somebody else's sign-in page has the wrong name and icon on it
        if (!SiteAddress.IsSameSite(site.Host, page.Address.Host) && !Equals(await SiteAddress.IpOf(page.Address.Host, stop), ip))
        {
            page = new SitePage("", site, IsOk: false);
        }

        var name = page.Name;
        var description = page.Description;
        var html = page.Html;
        var found = await SiteIcons.Find(http, page, options.Icon, stop);

        // vCenter's front page has nothing on it, the real one is behind its first link
        if (name is null && found.Icon is null && page.FirstLink() is { } next)
        {
            page = await SiteHttp.ReadPage(http, next, stop);
            name = page.Name;
            description ??= page.Description;
            html += page.Html;
            found = await SiteIcons.Find(http, page, options.Icon, stop);
        }

        // never tell them about a host that isn't public
        var isPublic = ip is not null && SiteAddress.IsPublic(ip) && site.HostNameType == UriHostNameType.Dns;
        if (found.Icon is null && isPublic)
        {
            found = await SiteIcons.FromDuckDuckGo(http, site.Host, options.Icon, stop);
        }

        // ESXi, iDRAC and TrueNAS fill in their title with a script
        name ??= await LocalName(ip, stop);

        // ours first, vendors put marketing there
        var known = Known(options, name, site.ToString(), IsLocal(ip) ? html : null);
        return new LinkLook(name, known ?? description, ip?.ToString(), found.Icon?.Data, null, found.Icon?.From, found.IsServed);
    }

    private static string? Known(LookOptions options, string? name, string url, string? html = null) =>
        options.Describe ? KnownSites.Describe(name, url, html) : null;

    private static bool IsLocal(IPAddress? ip) => ip is not null && (SiteAddress.IsOnLan(ip) || IPAddress.IsLoopback(ip));

    private static async Task<string?> LocalName(IPAddress? ip, CancellationToken stop) =>
        IsLocal(ip) ? await SiteAddress.ComputerName(ip!, stop) : null;
}
