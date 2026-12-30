namespace RabbidLab.Server;

public static class BrowserName
{
    // the order matters, Edge and Opera say they're Chrome too and Chrome says it's Safari
    private static readonly (string Mark, string Name)[] Browsers =
    [
        ("Edg/", "Edge"),
        ("OPR/", "Opera"),
        ("Firefox/", "Firefox"),
        ("Chrome/", "Chrome"),
        ("Safari/", "Safari"),
    ];

    // Android says Linux and an iPhone says Mac OS X
    private static readonly (string Mark, string Name)[] Systems =
    [
        ("Windows", "Windows"),
        ("Android", "Android"),
        ("iPhone", "iOS"),
        ("iPad", "iOS"),
        ("Mac OS X", "macOS"),
        ("Linux", "Linux"),
    ];

    /// <summary>Edge on Windows, out of a user agent nobody can read</summary>
    public static string From(string? agent)
    {
        if (string.IsNullOrWhiteSpace(agent))
        {
            return "Unknown";
        }

        if (agent.Contains("RabbidLab-Client", StringComparison.Ordinal))
        {
            return $"{Product.Title} client";
        }

        var browser = Find(Browsers, agent) ?? "Unknown browser";
        return Find(Systems, agent) is { } system ? $"{browser} on {system}" : browser;
    }

    private static string? Find((string Mark, string Name)[] known, string agent) =>
        known.FirstOrDefault(entry => agent.Contains(entry.Mark, StringComparison.Ordinal)).Name;
}
