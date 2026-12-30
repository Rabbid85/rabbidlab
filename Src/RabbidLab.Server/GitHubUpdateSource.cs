using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using RabbidLab.Updater;

namespace RabbidLab.Server;

/// <summary>where our releases are and how often to ask for the newest</summary>
public sealed class GitHubOptions
{
    public string Repository { get; set; } = Product.Repository;

    public TimeSpan CheckEvery { get; set; } = TimeSpan.FromHours(12);

    /// <summary>after a check that got no answer</summary>
    public TimeSpan RetryEvery { get; set; } = TimeSpan.FromHours(1);

    /// <summary>the newest release's release.json, a plain download without API limits</summary>
    public string Manifest =>
        Product.Dev ? $"{Downloads}dev-latest/release.json" : $"{Repository.TrimEnd('/')}/releases/latest/download/release.json";

    /// <summary>nothing outside of here is ever downloaded</summary>
    public string Downloads => $"{Repository.TrimEnd('/')}/releases/download/";
}

/// <summary>release.json, any part can be missing</summary>
public sealed record ReleaseManifest(string? Product, string? Version, ReleaseFile? Windows, ReleaseFile? Docker);

public sealed record ReleaseFile(string? Version, string? File, long Size, string? Sha256, string? Url, string? Signature);

/// <summary>reads the newest release from GitHub. No token, and nothing about this computer is sent</summary>
public sealed class GitHubUpdateSource(
    IHttpClientFactory http,
    GitHubOptions options,
    IUpdateHost host,
    ILogger<GitHubUpdateSource> log) : IUpdateSource
{
    private Version? newestSeen;

    public UpdateOffer? Offer { get; private set; }

    public DateTime? CheckedAt { get; private set; }

    public string? Problem { get; private set; }

    public async Task Check(CancellationToken cancel)
    {
        try
        {
            using var client = http.CreateClient("updates");
            var manifest = await client.GetFromJsonAsync<ReleaseManifest>(options.Manifest, JsonStyle.Compact, cancel);
            Problem = null;

            // GitHub hands out the old file for a while after a release
            var version = Version.TryParse(manifest?.Version, out var parsed) ? parsed : null;
            if (version is not null && version < newestSeen)
            {
                return;
            }

            newestSeen = version ?? newestSeen;
            Offer = OfferIn(manifest);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException
            || (e is TaskCanceledException && !cancel.IsCancellationRequested))
        {
            Offer = null;
            Problem = ProblemFor(e);
            log.LogWarning("Could not ask GitHub for the newest version: {Problem}", Problem);
        }
        finally
        {
            CheckedAt = DateTime.UtcNow;
        }
    }

    public async Task Fetch(UpdateOffer offer, Func<Stream, CancellationToken, Task> read, CancellationToken cancel)
    {
        // only until the first byte, the engine limits the download itself
        using var client = http.CreateClient("updates");
        client.Timeout = TimeSpan.FromMinutes(15);
        using var request = NewRequest(offer);
        using var response = await Send(client, request, cancel);
        await using var body = await response.Content.ReadAsStreamAsync(cancel);
        await read(body, cancel);
    }

    /// <summary>false when GitHub sends the whole file instead of the piece, then it's downloaded in one go</summary>
    public async Task<bool> FetchPiece(
        UpdateOffer offer,
        long from,
        long to,
        Func<Stream, CancellationToken, Task> read,
        CancellationToken cancel)
    {
        using var client = http.CreateClient("updates");
        client.Timeout = TimeSpan.FromMinutes(1);
        using var request = NewRequest(offer);
        request.Headers.Range = new RangeHeaderValue(from, to);
        using var response = await Send(client, request, cancel);
        var range = response.Content.Headers.ContentRange;
        if (response.StatusCode != HttpStatusCode.PartialContent || range?.From != from || range.To != to)
        {
            return false;
        }

        await using var body = await response.Content.ReadAsStreamAsync(cancel);
        await read(body, cancel);
        return true;
    }

    // the Windows installer, or in Docker only the version
    private UpdateOffer? OfferIn(ReleaseManifest? manifest)
    {
        if (host.CanInstall)
        {
            return manifest?.Windows is { } file
                ? new UpdateOffer(file.Version ?? manifest.Version ?? "", file.Size, file.Sha256 ?? "", file.Url ?? "", file.Signature)
                : null;
        }

        return manifest?.Docker is { } image ? new UpdateOffer(image.Version ?? manifest.Version ?? "", 0, "", "", null) : null;
    }

    private static string ProblemFor(Exception e) => e switch
    {
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "No release has been published on GitHub yet.",
        TaskCanceledException => "GitHub did not respond in time.",
        HttpRequestException { StatusCode: { } code } => $"GitHub returned HTTP {(int) code} instead of the latest release.",
        HttpRequestException => $"Could not connect to GitHub ({e.Message.TrimEnd('.')}).",
        _ => "Could not read the latest release manifest.",
    };

    private HttpRequestMessage NewRequest(UpdateOffer offer)
    {
        if (!offer.Url.StartsWith(options.Downloads, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("the update is not one of the repository's own releases on GitHub");
        }

        return new HttpRequestMessage(HttpMethod.Get, offer.Url);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpRequestMessage request, CancellationToken cancel)
    {
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw new HttpRequestException($"GitHub returned HTTP {(int) response.StatusCode} {response.ReasonPhrase}");
        }
    }
}
