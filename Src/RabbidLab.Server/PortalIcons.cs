using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace RabbidLab.Server;

/// <summary>data: URLs by host, null for a site without one</summary>
public sealed class PortalIconsFile
{
    public DateTime? Pulled { get; set; }
    public Dictionary<string, string?> Icons { get; set; } = [];
}

/// <summary>Stamp changes when the picture does, it's in the address so browsers can keep it forever</summary>
public sealed record PortalIcon(string Stamp, string Type, byte[] Bytes);

/// <summary>the icons on Links, Admin portals. We ask each site once and keep them in portal-icons.json</summary>
public sealed class PortalIcons(DataFolder folder, TimeProvider clock, IPortalSites sites, ILogger<PortalIcons> log)
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(30);
    public static readonly TimeSpan TriedAgainAfter = TimeSpan.FromDays(1);

    /// <summary>twenty Microsoft sites with the same icon tell you nothing</summary>
    public const int SharedBy = 4;

    private const int AtOnce = 6;
    private const int SaveEvery = 12;
    private static readonly TimeSpan PullTimeout = TimeSpan.FromMinutes(5);

    // whatever else a site sends, we never pass it on
    private static readonly string[] Types =
    [
        "image/png",
        "image/x-icon",
        "image/vnd.microsoft.icon",
        "image/jpeg",
        "image/gif",
        "image/webp",
        "image/svg+xml",
    ];

    private readonly JsonFile<PortalIconsFile> file = folder.Json<PortalIconsFile>("portal-icons.json", JsonStyle.Compact);
    private readonly Lock gate = new();
    private Task pull = Task.CompletedTask;
    private PortalIconsFile? readFrom;
    private Dictionary<string, PortalIcon> own = [];

    /// <summary>for tests to wait on</summary>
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

    /// <summary>the stamps by host, and starts asking the sites when it's time</summary>
    public (IReadOnlyDictionary<string, string> Stamps, bool IsPulling) Now()
    {
        lock (gate)
        {
            StartWhenDue();
            return (Own().ToDictionary(icon => icon.Key, icon => icon.Value.Stamp), !pull.IsCompleted);
        }
    }

    public PortalIcon? Get(string host)
    {
        lock (gate)
        {
            return Own().GetValueOrDefault(host);
        }
    }

    private void StartWhenDue()
    {
        if (!pull.IsCompleted)
        {
            return;
        }

        var all = sites.Sites();
        var saved = file.Read();
        var keep = saved.Icons.Values.Any(icon => icon is not null) ? KeptFor : TriedAgainAfter;
        var isOld = saved.Pulled is null || clock.GetUtcNow().UtcDateTime - saved.Pulled >= keep;

        // until then only the ones that were added to the catalogue
        var toAsk = isOld ? all : [.. all.Where(site => !saved.Icons.ContainsKey(site.Host))];
        if (toAsk.Count > 0)
        {
            pull = Task.Run(() => Pull(toAsk, all));
        }
    }

    private async Task Pull(IReadOnlyList<PortalSite> toAsk, IReadOnlyList<PortalSite> all)
    {
        var icons = new ConcurrentDictionary<string, string?>();
        try
        {
            using var timeout = new CancellationTokenSource(PullTimeout);
            var options = new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = timeout.Token };
            await Parallel.ForEachAsync(toAsk, options, async (site, stop) =>
            {
                icons[site.Host] = await IconOf(site, stop);

                // so the page can show the first ones already
                if (icons.Count % SaveEvery == 0)
                {
                    Save(icons, all, isDone: false);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // took too long, we keep what we have
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The admin portals' icons could not be saved");
            return;
        }

        try
        {
            Save(icons, all, isDone: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The admin portals' icons could not be saved");
        }
    }

    private async Task<string?> IconOf(PortalSite site, CancellationToken stop)
    {
        try
        {
            var icon = await sites.Icon(site.Url, stop);
            return Parse(icon) is null ? null : icon;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException or UriFormatException)
        {
            return null;
        }
    }

    // a site that gives nothing this time keeps its old one
    private void Save(ConcurrentDictionary<string, string?> icons, IReadOnlyList<PortalSite> all, bool isDone)
    {
        lock (gate)
        {
            var old = file.Read();
            var saved = new PortalIconsFile { Pulled = isDone ? clock.GetUtcNow().UtcDateTime : old.Pulled };
            foreach (var host in all.Select(site => site.Host))
            {
                if (isDone || icons.ContainsKey(host) || old.Icons.ContainsKey(host))
                {
                    saved.Icons[host] = icons.GetValueOrDefault(host) ?? old.Icons.GetValueOrDefault(host);
                }
            }
            file.Save(saved);
        }
    }

    // only worked out again when the file changed
    private Dictionary<string, PortalIcon> Own()
    {
        var saved = file.Read();
        if (ReferenceEquals(readFrom, saved))
        {
            return own;
        }

        var icons = new Dictionary<string, PortalIcon>(StringComparer.OrdinalIgnoreCase);
        foreach (var (host, data) in saved.Icons)
        {
            if (Parse(data) is { } icon)
            {
                icons[host] = icon;
            }
        }

        var shared = icons.Values
            .CountBy(icon => icon.Stamp)
            .Where(stamp => stamp.Value >= SharedBy)
            .Select(stamp => stamp.Key)
            .ToHashSet();
        foreach (var host in icons.Keys.Where(host => shared.Contains(icons[host].Stamp)).ToList())
        {
            icons.Remove(host);
        }

        own = icons;
        readFrom = saved;
        return own;
    }

    // such as data:image/png;base64,iVBORw0
    private static PortalIcon? Parse(string? data)
    {
        if (data?.StartsWith("data:", StringComparison.Ordinal) != true || data.Split(',', 2) is not [var start, var content])
        {
            return null;
        }

        var parts = start["data:".Length..].Split(';', StringSplitOptions.TrimEntries);
        var type = parts[0].ToLowerInvariant();
        if (!Types.Contains(type))
        {
            return null;
        }

        try
        {
            var bytes = parts.Contains("base64", StringComparer.OrdinalIgnoreCase)
                ? Convert.FromBase64String(content)
                : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(content));
            var stamp = Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant();
            return bytes.Length == 0 ? null : new PortalIcon(stamp, type, bytes);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
