using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>Where Rabbid Lab's releases are, and how often it asks which is newest.</summary>
public sealed class GitHubOptions
{
    /// <summary>The GitHub repo whose releases are Rabbid Lab's. A download must be under this address or it isn't fetched.</summary>
    public string Repository { get; set; } = Product.Repository;

    /// <summary>How often it asks GitHub which version is newest, after asking when it starts.</summary>
    public TimeSpan CheckEvery { get; set; } = TimeSpan.FromHours(12);

    /// <summary>How soon it asks again after a check that got no answer (GitHub unreachable, say).</summary>
    public TimeSpan RetryEvery { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The newest release's release.json (publish.sh adds one to every release), via GitHub's latest-release download link: no API, token or rate limit. Dev reads the dev-latest pre-release's instead.</summary>
    public string Manifest => Product.Dev ? Downloads + "dev-latest/release.json" : Repository.TrimEnd('/') + "/releases/latest/download/release.json";

    /// <summary>Where every release's files are: only a download under here is ever fetched.</summary>
    public string Downloads => Repository.TrimEnd('/') + "/releases/download/";
}

/// <summary>release.json as publish.sh and dev.sh write it: version, the Windows installer (file name, size, SHA-256, URL, release signature) and the Docker download. Any part may be missing.</summary>
public sealed record ReleaseManifest(string? Product, string? Version, ReleaseFile? Windows, ReleaseFile? Docker);

public sealed record ReleaseFile(string? Version, string? File, long Size, string? Sha256, string? Url, string? Signature);

/// <summary>Update source: the GitHub repo's releases. Reads only the newest release's manifest: no token, nothing about this machine. Where it self-installs (Windows service) the offer is the newest installer; elsewhere (Docker) the newest Docker download's version.</summary>
public sealed class GitHubUpdateSource(IHttpClientFactory http, GitHubOptions options, IUpdateHost host, ILogger<GitHubUpdateSource> log) : IUpdateSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public UpdateOffer? Offer { get; private set; }

    public DateTime? CheckedAt { get; private set; }

    public string? Problem { get; private set; }

    private Version? newest; // the newest release.json version read so far

    public async Task Check(CancellationToken cancel)
    {
        try
        {
            using var client = http.CreateClient("updates");
            var manifest = await client.GetFromJsonAsync<ReleaseManifest>(options.Manifest, Json, cancel);
            // Right after a release GitHub can serve the old release.json for a while: ignore one older than already seen.
            var read = Version.TryParse(manifest?.Version, out var v) ? v : null;
            if (read is not null && read < newest)
            {
                Problem = null;
                return;
            }
            newest = read ?? newest;
            Offer = host.CanInstall
                ? manifest?.Windows is { } w ? new(w.Version ?? manifest.Version ?? "", w.Size, w.Sha256 ?? "", w.Url ?? "", w.Signature) : null
                : manifest?.Docker is { } d ? new(d.Version ?? manifest.Version ?? "", 0, "", "", null) : null;
            Problem = null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
            || (e is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            Offer = null;
            Problem = e switch
            {
                HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "No release has been published on GitHub yet.",
                TaskCanceledException => "GitHub did not respond in time.",
                HttpRequestException { StatusCode: { } code } => $"GitHub returned HTTP {(int)code} instead of the latest release.",
                HttpRequestException => $"Could not connect to GitHub ({e.Message.TrimEnd('.')}).",
                _ => "Could not read the latest release manifest.",
            };
            log.LogWarning("Could not ask GitHub for the newest version: {Problem}", Problem);
        }
        finally
        {
            CheckedAt = DateTime.UtcNow;
        }
    }

    public async Task Fetch(UpdateOffer offer, Func<Stream, CancellationToken, Task> read, CancellationToken cancel)
    {
        if (!offer.Url.StartsWith(options.Downloads, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("the update is not one of the repository's own releases on GitHub");
        }
        using var client = http.CreateClient("updates");
        client.Timeout = TimeSpan.FromMinutes(15); // for the answer's headers; the engine limits the download itself
        using var response = await client.GetAsync(offer.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"GitHub returned HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        }
        await using var body = await response.Content.ReadAsStreamAsync(cancel);
        await read(body, cancel);
    }

    // Fetches a byte range of the installer (GitHub's file servers honour Range), for parallel download.
    public async Task<bool> FetchPiece(UpdateOffer offer, long from, long to, Func<Stream, CancellationToken, Task> read, CancellationToken cancel)
    {
        if (!offer.Url.StartsWith(options.Downloads, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("the update is not one of the repository's own releases on GitHub");
        }
        using var client = http.CreateClient("updates");
        client.Timeout = TimeSpan.FromMinutes(1); // for the answer's headers; the engine limits the piece itself
        using var request = new HttpRequestMessage(HttpMethod.Get, offer.Url);
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, to);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"GitHub returned HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        }
        // The whole file instead of the piece: then it's downloaded in one go.
        if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange is not { From: { } f, To: { } t } || f != from || t != to)
        {
            return false;
        }
        await using var body = await response.Content.ReadAsStreamAsync(cancel);
        await read(body, cancel);
        return true;
    }
}

/// <summary>Asks GitHub for the newest version at start, every 12 hours, and an hour after a failed check. Check for updates and the page ask too (UpdateEngine); the next check here counts from whichever asked last. The update engine decides what to do.</summary>
public sealed class GitHubChecks(IUpdateSource source, GitHubOptions options, ILogger<GitHubChecks> log) : BackgroundService
{
    /// <summary>When to ask next: now if never asked, else CheckEvery after the last check, or RetryEvery after a failed one.</summary>
    public static DateTime Due(IUpdateSource source, GitHubOptions options) =>
        source.CheckedAt is { } at ? at + (source.Problem is null ? options.CheckEvery : options.RetryEvery) : DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Yield(); // GitHub takes a moment to answer; don't hold up Rabbid Lab starting
        while (!stop.IsCancellationRequested)
        {
            if (DateTime.UtcNow >= Due(source, options))
            {
                try
                {
                    await source.Check(stop);
                }
                catch (Exception e) when (!stop.IsCancellationRequested)
                {
                    log.LogError(e, "Asking GitHub for the newest version failed");
                }
            }
            // Looked at again when it's due (a minute at the least), as anything else that asked meanwhile moves it on.
            var wait = Due(source, options) - DateTime.UtcNow;
            try
            {
                await Task.Delay(wait < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : wait, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

public static class UpdatesSetup
{
    /// <summary>Where updates come from: GitHub, asked when Rabbid Lab starts, every 12 hours, and with Check for updates.</summary>
    public static void AddUpdates(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddSingleton<GitHubOptions>();
        services.AddHttpClient("updates", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbidLab/{Product.Version}");
        });
        services.AddSingleton<IUpdateSource, GitHubUpdateSource>();
        services.AddHostedService<GitHubChecks>();
    }
}
