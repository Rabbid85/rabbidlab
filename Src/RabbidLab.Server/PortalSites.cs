using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>Url is the first address the catalogue has on that host</summary>
public sealed record PortalSite(string Host, string Url);

/// <summary>the admin portals and the internet they're on, tests bring their own</summary>
public interface IPortalSites
{
    IReadOnlyList<PortalSite> Sites();

    /// <summary>a data: URL, null when it has none or doesn't answer</summary>
    Task<string?> Icon(string url, CancellationToken stop);
}

/// <summary>reads the page's own Assets/portal-catalog.js, so there's only one list</summary>
public sealed partial class PortalSites(IWebHostEnvironment environment) : IPortalSites
{
    private readonly Lazy<IReadOnlyList<PortalSite>> sites = new(() =>
    {
        var file = environment.WebRootFileProvider.GetFileInfo("Assets/portal-catalog.js");
        if (!file.Exists)
        {
            return [];
        }
        using var reader = new StreamReader(file.CreateReadStream());
        return From(reader.ReadToEnd());
    });

    public IReadOnlyList<PortalSite> Sites() => sites.Value;

    public async Task<string?> Icon(string url, CancellationToken stop) => (await SiteReader.Look(url, new LookOptions(), stop)).Icon;

    /// <summary>every https address with quotes around it, one per host</summary>
    public static IReadOnlyList<PortalSite> From(string catalogue) =>
    [
        .. Address().Matches(catalogue)
            .Select(match => match.Groups[1].Value)
            .Where(url => Uri.TryCreate(url, UriKind.Absolute, out _))
            .Select(url => new PortalSite(new Uri(url).Authority, url))
            .DistinctBy(site => site.Host),
    ];

    [GeneratedRegex(@"'(https://[^'\s]+)'")]
    private static partial Regex Address();
}
