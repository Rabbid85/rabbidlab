using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>What was pulled for the admin portals: when, and each site's icon as a data: URL (null for a site that gave none).</summary>
public sealed class PortalIconsFile
{
    public DateTime? Pulled { get; set; }
    public Dictionary<string, string?> Icons { get; set; } = [];
}

/// <summary>A site in the admin portals catalogue: its host, and the first address the catalogue has there.</summary>
public sealed record PortalSite(string Host, string Url);

/// <summary>The catalogue's sites and the internet they are on, so a test can stand in for both.</summary>
public interface IPortalSites
{
    /// <summary>Each site in the catalogue, once.</summary>
    IReadOnlyList<PortalSite> Sites();

    /// <summary>The site's icon as a data: URL; null when it gives none or doesn't answer.</summary>
    Task<string?> Icon(string url, CancellationToken stop);
}

/// <summary>
/// The catalogue is the page's own file (Assets/portal-catalog.js), so there is one list of portals. Each site is read the
/// way Add a link reads one (Links.Look): never this server or a link-local address, twelve seconds at most.
/// </summary>
public sealed partial class PortalSites(IWebHostEnvironment env) : IPortalSites
{
    private readonly Lazy<IReadOnlyList<PortalSite>> sites = new(() =>
    {
        var file = env.WebRootFileProvider.GetFileInfo("Assets/portal-catalog.js");
        if (!file.Exists)
        {
            return [];
        }
        using var reader = new StreamReader(file.CreateReadStream());
        return From(reader.ReadToEnd());
    });

    [GeneratedRegex(@"'(https://[^'\s]+)'")]
    private static partial Regex Address();

    public IReadOnlyList<PortalSite> Sites() => sites.Value;

    public async Task<string?> Icon(string url, CancellationToken stop) => (await Links.Look(url, stop)).Icon;

    /// <summary>The sites in the catalogue's text: every https address in quotes, one for each host, named as the page names it.</summary>
    public static IReadOnlyList<PortalSite> From(string catalogue) => [.. Address().Matches(catalogue).Select(m => m.Groups[1].Value)
        .Where(u => Uri.TryCreate(u, UriKind.Absolute, out _)).Select(u => (Url: u, At: new Uri(u)))
        .Select(s => new PortalSite(s.At.IsDefaultPort ? s.At.Host : $"{s.At.Host}:{s.At.Port}", s.Url)).DistinctBy(s => s.Host)];
}

/// <summary>
/// The admin portals' own icons (Links, Admin portals). The first time someone opens Admin portals, each site in the
/// catalogue is asked for its icon, six at a time, and what comes is kept in the data folder (portal-icons.json). They are
/// asked again after 30 days, or after a day when nothing came at all (the server was offline). Nothing about the lab is
/// sent: each request is what a browser opening the site's front page sends.
/// An icon is a site's own when fewer than four sites give the same one: the plain Microsoft mark that twenty of them
/// share tells no portal from another, so those keep their letter.
/// </summary>
public sealed class PortalIcons(DataFolder folder, TimeProvider clock, IPortalSites sites, ILogger<PortalIcons> log)
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(30);
    public static readonly TimeSpan TriedAgainAfter = TimeSpan.FromDays(1);
    public const int SharedBy = 4;
    private const int AtOnce = 6;
    private static readonly TimeSpan PullFor = TimeSpan.FromMinutes(5);
    // Pictures only: whatever else a site sends as its icon is never served from here.
    private static readonly string[] Types = ["image/png", "image/x-icon", "image/vnd.microsoft.icon", "image/jpeg", "image/gif", "image/webp", "image/svg+xml"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly JsonFile<PortalIconsFile> file = folder.Json<PortalIconsFile>("portal-icons.json", Json);
    private readonly Lock gate = new();
    private Task pull = Task.CompletedTask;
    private (PortalIconsFile From, Dictionary<string, Kept> Own)? made;

    private sealed record Kept(string Stamp, string Type, byte[] Bytes);

    /// <summary>The pull under way, or one that is done: for a test to wait on.</summary>
    public Task Pulling
    {
        get
        {
            lock (gate)
            {
                return pull;
            }
        }
    }

    /// <summary>
    /// The sites that have an icon of their own, each with its picture's stamp (the picture's address carries it, so a
    /// browser keeps the picture until it changes), and whether more are on their way. Asking starts the pull when it's due.
    /// </summary>
    public (IReadOnlyDictionary<string, string> Icons, bool Pulling) Now()
    {
        Start();
        var own = Own();
        lock (gate)
        {
            return (own.ToDictionary(p => p.Key, p => p.Value.Stamp), !pull.IsCompleted);
        }
    }

    /// <summary>One site's own icon, as the picture it is; null when it has none.</summary>
    public (string Type, byte[] Bytes)? Get(string host) => Own().TryGetValue(host, out var icon) ? (icon.Type, icon.Bytes) : null;

    private void Start()
    {
        lock (gate)
        {
            if (!pull.IsCompleted)
            {
                return;
            }
            var all = sites.Sites();
            var f = file.Read();
            var stale = f.Pulled is not { } at || clock.GetUtcNow().UtcDateTime - at >= (f.Icons.Values.Any(i => i is not null) ? KeptFor : TriedAgainAfter);
            // In between, only a site the catalogue has gained is asked.
            IReadOnlyList<PortalSite> todo = stale ? all : [.. all.Where(s => !f.Icons.ContainsKey(s.Host))];
            if (todo.Count > 0)
            {
                pull = Task.Run(() => Pull(todo, all));
            }
        }
    }

    private async Task Pull(IReadOnlyList<PortalSite> todo, IReadOnlyList<PortalSite> all)
    {
        var got = new ConcurrentDictionary<string, string?>();
        try
        {
            using var stop = new CancellationTokenSource(PullFor);
            var done = 0;
            await Parallel.ForEachAsync(todo, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = stop.Token }, async (site, cancel) =>
            {
                string? icon = null;
                try
                {
                    icon = await sites.Icon(site.Url, cancel);
                }
                catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or UriFormatException)
                {
                    // Nothing from this one: its letter stays.
                }
                got[site.Host] = Parse(icon) is null ? null : icon;
                // Kept as they come, so the page shows the first ones while the rest are asked.
                if (Interlocked.Increment(ref done) % 12 == 0)
                {
                    Keep(got, all, whole: false);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Out of time: what came is kept.
        }
        try
        {
            Keep(got, all, whole: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The admin portals' icons could not be saved");
        }
    }

    // What came is added to what was kept. A site that gave nothing this time keeps the icon it gave before; a site the
    // catalogue no longer has is dropped. whole: every site was asked, so the time is noted.
    private void Keep(ConcurrentDictionary<string, string?> got, IReadOnlyList<PortalSite> all, bool whole)
    {
        lock (gate)
        {
            var was = file.Read();
            var icons = new Dictionary<string, string?>();
            foreach (var s in all)
            {
                var asked = got.TryGetValue(s.Host, out var icon);
                if (asked || whole || was.Icons.ContainsKey(s.Host))
                {
                    icons[s.Host] = icon ?? was.Icons.GetValueOrDefault(s.Host);
                }
            }
            file.Save(new PortalIconsFile { Pulled = whole ? clock.GetUtcNow().UtcDateTime : was.Pulled, Icons = icons });
        }
    }

    // The icons that are a site's own, read from the file once each time it changes.
    private Dictionary<string, Kept> Own()
    {
        var f = file.Read();
        lock (gate)
        {
            if (made is { } m && ReferenceEquals(m.From, f))
            {
                return m.Own;
            }
            var all = f.Icons.Select(p => (Host: p.Key, Icon: Parse(p.Value))).Where(p => p.Icon is not null)
                .Select(p => (p.Host, Icon: new Kept(Convert.ToHexString(SHA256.HashData(p.Icon!.Value.Bytes))[..16].ToLowerInvariant(), p.Icon.Value.Type, p.Icon.Value.Bytes))).ToList();
            var shared = all.GroupBy(p => p.Icon.Stamp).Where(g => g.Count() >= SharedBy).Select(g => g.Key).ToHashSet();
            var own = all.Where(p => !shared.Contains(p.Icon.Stamp)).ToDictionary(p => p.Host, p => p.Icon, StringComparer.OrdinalIgnoreCase);
            made = (f, own);
            return own;
        }
    }

    // A data: URL as its type and bytes; null unless it is one of the picture types.
    private static (string Type, byte[] Bytes)? Parse(string? icon)
    {
        if (icon is null || !icon.StartsWith("data:", StringComparison.Ordinal))
        {
            return null;
        }
        var comma = icon.IndexOf(',');
        if (comma < 0)
        {
            return null;
        }
        var head = icon[5..comma].Split(';', StringSplitOptions.TrimEntries);
        var type = head[0].ToLowerInvariant();
        if (!Types.Contains(type))
        {
            return null;
        }
        try
        {
            var bytes = head.Contains("base64", StringComparer.OrdinalIgnoreCase) ? Convert.FromBase64String(icon[(comma + 1)..]) : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(icon[(comma + 1)..]));
            return bytes.Length == 0 ? null : (type, bytes);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
