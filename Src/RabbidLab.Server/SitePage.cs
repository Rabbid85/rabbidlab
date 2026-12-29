using System.Net;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>a page we read, Address is where we ended up</summary>
internal sealed partial record SitePage(string Html, Uri Address, bool IsOk)
{
    private const int MostText = 200;

    /// <summary>null for an error page, or it's called Not Found</summary>
    public string? Name => IsOk ? NameIn(Html) : null;

    public string? Description => IsOk ? Meta(Html, "description") : null;

    public static bool HasNameOrIcon(string html) => NameIn(html) is not null || IconLinks(html).Any();

    private static string? NameIn(string html) => Meta(html, "application-name") ?? Meta(html, "og:site_name") ?? Title(html);

    private static string? Title(string html)
    {
        var title = TitleTag().Match(html);

        // vCenter's is " + ID_VC_Welcome + " until its script has run
        return title.Success && Text(title.Groups[1].Value) is { } text && !ScriptText().IsMatch(text) ? text : null;
    }

    private static string? Meta(string html, string name)
    {
        foreach (var meta in Tags(MetaTag(), html))
        {
            var tagName = meta.GetValueOrDefault("name") ?? meta.GetValueOrDefault("property");
            if (string.Equals(tagName, name, StringComparison.OrdinalIgnoreCase) && meta.TryGetValue("content", out var content))
            {
                return Text(content);
            }
        }
        return null;
    }

    /// <summary>where a meta refresh goes, such as 0;URL='/ui'</summary>
    public Uri? Redirect()
    {
        foreach (var meta in Tags(MetaTag(), Html))
        {
            var isRefresh = string.Equals(meta.GetValueOrDefault("http-equiv"), "refresh", StringComparison.OrdinalIgnoreCase);
            var target = RefreshUrl().Match(meta.GetValueOrDefault("content") ?? "");
            if (isRefresh && target.Success && WebAddress(target.Groups[1].Value) is { } address && address != Address)
            {
                return address;
            }
        }
        return null;
    }

    /// <summary>to another page on the same site</summary>
    public Uri? FirstLink()
    {
        foreach (var link in Tags(LinkTag(), Html))
        {
            var target = link.GetValueOrDefault("href") ?? "";
            if (target.Length == 0 || target.StartsWith('#') || WebAddress(target) is not { } address)
            {
                continue;
            }
            var isSameSite = address.Host == Address.Host && address.Port == Address.Port;
            if (isSameSite && address.AbsolutePath != Address.AbsolutePath)
            {
                return address;
            }
        }
        return null;
    }

    private Uri? WebAddress(string target) =>
        Uri.TryCreate(Address, target, out var address) && address.Scheme is "http" or "https" ? address : null;

    /// <summary>best one first. The browser tab's wins, a phone icon can be a different design (Plex's is white on black)</summary>
    public IEnumerable<string> IconLinks() => IconLinks(Html)
        .OrderByDescending(IsTabIcon)
        .ThenByDescending(IsSvg)
        .ThenByDescending(SizeOf)
        .Select(icon => icon["href"]);

    private static IEnumerable<Dictionary<string, string>> IconLinks(string html) =>
        Tags(IconTag(), html).Where(link =>
        {
            var isIcon = IsTabIcon(link) || RelOf(link).Contains("apple-touch-icon");
            return isIcon && link.GetValueOrDefault("href") is { Length: > 0 };
        });

    private static string RelOf(Dictionary<string, string> link) => (link.GetValueOrDefault("rel") ?? "").ToLowerInvariant();

    private static bool IsTabIcon(Dictionary<string, string> link) => RelOf(link).Split(' ').Contains("icon");

    private static bool IsSvg(Dictionary<string, string> link) =>
        link.GetValueOrDefault("type") == "image/svg+xml" || link["href"].EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    private static int SizeOf(Dictionary<string, string> link) =>
        int.TryParse(link.GetValueOrDefault("sizes")?.Split('x')[0], out var size) ? size : 0;

    private static IEnumerable<Dictionary<string, string>> Tags(Regex tag, string html) =>
        tag.Matches(html).Select(match => Attributes(match.Value));

    private static Dictionary<string, string> Attributes(string tag)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Attribute().Matches(tag))
        {
            attributes.TryAdd(match.Groups["name"].Value, WebUtility.HtmlDecode(match.Groups["value"].Value));
        }
        return attributes;
    }

    private static string? Text(string html)
    {
        var text = Spaces().Replace(WebUtility.HtmlDecode(html), " ");
        return PlainText.Line(text, MostText);
    }

    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleTag();

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaTag();

    [GeneratedRegex(@"<a\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTag();

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex IconTag();

    [GeneratedRegex(@"(?<name>[^\s""'<>/=]+)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s>]+))")]
    private static partial Regex Attribute();

    [GeneratedRegex(@"url\s*=\s*['""]?([^'"";>\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex RefreshUrl();

    [GeneratedRegex(@"[""']\s*\+|\+\s*[""']|\{\{|\$\{|<%")]
    private static partial Regex ScriptText();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
