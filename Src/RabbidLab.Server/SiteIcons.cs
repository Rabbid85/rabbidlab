namespace RabbidLab.Server;

/// <summary>an icon as a data: URL, and the path it came from</summary>
internal sealed record SiteIcon(string Data, string From);

/// <summary>IsServed says the site has the icon we asked about, even when it isn't the best one</summary>
internal sealed record FoundIcon(SiteIcon? Icon, bool IsServed);

internal static class SiteIcons
{
    public const int MaxSize = 192 * 1024;

    // a big .ico has smaller ones in it
    private const int MaxDownload = 512 * 1024;
    private const int MaxTries = 6;

    // for sites that don't say, an iDRAC 8 has it in /images
    private static readonly string[] UsualPaths = ["/favicon.ico", "/favicon.png", "/images/favicon.png", "/images/favicon.ico"];

    /// <summary>with an icon to compare it also looks at the site's other ones, until it comes across that one</summary>
    public static async Task<FoundIcon> Find(HttpClient http, SitePage page, string? compare, CancellationToken stop)
    {
        SiteIcon? best = null;
        var targets = Targets(page);
        for (var i = 0; i < targets.Count; i++)
        {
            // we have one, no need to guess
            if (best is not null && UsualPaths.Contains(targets[i]))
            {
                break;
            }

            var (icon, isTooBig) = await Read(http, page.Address, targets[i], stop);
            if (isTooBig)
            {
                var others = OtherTypes(page.Address, targets[i]).Where(path => !targets.Contains(path)).ToList();
                targets.InsertRange(i + 1, others);
            }
            if (icon is null)
            {
                continue;
            }

            best ??= icon;
            if (compare is null || icon.Data == compare)
            {
                return new FoundIcon(best, IsServed: compare is not null);
            }
        }
        return new FoundIcon(best, IsServed: false);
    }

    /// <summary>they have it for most public sites, even behind a bot check</summary>
    public static async Task<FoundIcon> FromDuckDuckGo(HttpClient http, string host, string? compare, CancellationToken stop)
    {
        var (icon, _) = await Read(http, new Uri("https://icons.duckduckgo.com"), $"/ip3/{host}.ico", stop);
        var named = icon is null ? null : icon with { From = "DuckDuckGo's icon service" };
        return new FoundIcon(named, IsServed: icon is not null && icon.Data == compare);
    }

    private static List<string> Targets(SitePage page)
    {
        List<string> targets = [.. page.IconLinks(), .. UsualPaths];

        // TrueNAS lists its black icon, on a dark tile you want the white one
        if (page.Html.Contains("id=\"main-page-title\"", StringComparison.OrdinalIgnoreCase))
        {
            targets.Insert(0, "assets/images/truenas_ondark_favicon.png");
        }
        return [.. targets.Distinct().Take(MaxTries)];
    }

    private static IEnumerable<string> OtherTypes(Uri page, string target)
    {
        var path = new Uri(page, target).AbsolutePath;
        var dot = path.LastIndexOf('.');
        return dot > 0 ? [path[..dot] + ".svg", path[..dot] + ".png"] : [];
    }

    private static async Task<(SiteIcon? Icon, bool IsTooBig)> Read(HttpClient http, Uri page, string target, CancellationToken stop)
    {
        if (target.StartsWith("data:image/", StringComparison.Ordinal))
        {
            // an iDRAC's error page has an empty one
            var isEmpty = target.IndexOf(',') < 0 || target.EndsWith(',');
            return (isEmpty || target.Length > MaxSize ? null : new SiteIcon(target, "the page itself"), false);
        }
        if (!Uri.TryCreate(page, target, out var address) || address.Scheme is not ("http" or "https"))
        {
            return (null, false);
        }

        try
        {
            using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop);

            // Netflix sends its whole home page for /favicon.png
            var type = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || type == "text/html")
            {
                return (null, false);
            }
            return await SiteHttp.ReadFile(response, MaxDownload, stop) is { Length: > 0 } file
                ? ToIcon(file, type, address.AbsolutePath)
                : (null, false);
        }
        catch (Exception e) when (SiteHttp.IsNoAnswer(e))
        {
            return (null, false);
        }
    }

    private static (SiteIcon? Icon, bool IsTooBig) ToIcon(byte[] file, string? sentAs, string path)
    {
        var type = IconFile.TypeOf(file, sentAs);
        if (type is null)
        {
            return (null, false);
        }

        if (file.Length > MaxSize && type == IconFile.Ico && IconFile.Largest(file, MaxSize) is { } smaller)
        {
            file = smaller;
            type = IconFile.TypeOf(smaller, null);
        }
        if (file.Length > MaxSize)
        {
            return (null, true);
        }
        return (new SiteIcon($"data:{type};base64,{Convert.ToBase64String(file)}", path), false);
    }
}
