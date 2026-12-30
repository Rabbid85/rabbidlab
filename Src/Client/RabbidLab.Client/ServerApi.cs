using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>HTTPS to the server. With a fingerprint only that certificate or key is accepted, without one Windows has to trust it</summary>
internal sealed class ServerApi : IDisposable
{
    // the server takes 2 MB, and there's a little around what's measured
    private const int MostAnswer = 2 * 1024 * 1024 - 4096;
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(60);
    private readonly HttpClient http;
    private readonly string? fingerprint;
    private readonly bool isLooking;

    /// <summary>looking accepts any certificate and only notes it in Shown, for Vouch to check the server another way</summary>
    public ServerApi(string server, string? fingerprint, TimeSpan? timeout = null, bool looking = false)
    {
        this.fingerprint = fingerprint;
        isLooking = looking;

        // HttpClientHandler can't check certificates before .NET Framework 4.7.1
        var handler = new WebRequestHandler
        {
            ServerCertificateValidationCallback = (_, certificate, _, errors) => IsAccepted(certificate, errors),
        };
        http = new HttpClient(handler)
        {
            BaseAddress = new Uri(server + "/"),
            Timeout = timeout ?? TimeSpan.FromSeconds(30),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbidLab-Client/{Agent.Version}");
    }

    /// <summary>if the server answered with a certificate we don't accept</summary>
    public bool Untrusted { get; private set; }

    /// <summary>fingerprint of the server's key, only when we accepted it</summary>
    public string? Key { get; private set; }

    /// <summary>fingerprint of the server's key, accepted or not</summary>
    public string? Shown { get; private set; }

    private bool IsAccepted(X509Certificate? shown, SslPolicyErrors errors)
    {
        var certificate = shown?.GetRawCertData();
        Shown = certificate is null ? null : Pin.OfKey(certificate);
        if (isLooking)
        {
            return certificate is not null;
        }

        var isAccepted = fingerprint is null
            ? errors == SslPolicyErrors.None
            : certificate is not null && Pin.Matches(certificate, fingerprint);
        Untrusted = !isAccepted;
        Key = isAccepted ? Shown : null;
        return isAccepted;
    }

    /// <summary>the answer is null when the server refused, or it wasn't JSON</summary>
    public async Task<(HttpStatusCode Code, T? Answer)> Post<T>(string path, object body, string? authorization, CancellationToken stop)
        where T : class
    {
        using var response = await Send(HttpMethod.Post, path, body, authorization, stop).ConfigureAwait(false);
        return (response.StatusCode, response.IsSuccessStatusCode ? await Read<T>(response).ConfigureAwait(false) : null);
    }

    /// <summary>the answer is null when the server refused, or it wasn't JSON</summary>
    public async Task<(HttpStatusCode Code, T? Answer)> Get<T>(string path, string? authorization, CancellationToken stop)
        where T : class
    {
        using var response = await Send(HttpMethod.Get, path, null, authorization, stop).ConfigureAwait(false);
        return (response.StatusCode, response.IsSuccessStatusCode ? await Read<T>(response).ConfigureAwait(false) : null);
    }

    /// <summary>for somebody who wants to know why the server refused. The error is null when it didn't</summary>
    public async Task<(HttpStatusCode Code, string? Error)> PostSaying(
        string path, object body, string? authorization, CancellationToken stop)
    {
        using var response = await Send(HttpMethod.Post, path, body, authorization, stop).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return (response.StatusCode, null);
        }

        var said = await Read<Said>(response).ConfigureAwait(false);
        return (response.StatusCode, said?.Error ?? $"The server returned HTTP {(int) response.StatusCode}.");
    }

    private async Task<HttpResponseMessage> Send(
        HttpMethod method, string path, object? body, string? authorization, CancellationToken stop)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(JsonOf(body));
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        return await http.SendAsync(request, stop).ConfigureAwait(false);
    }

    private static byte[] JsonOf(object body)
    {
        using var json = new MemoryStream();
        new DataContractJsonSerializer(body.GetType()).WriteObject(json, body);
        return json.ToArray();
    }

    /// <summary>if the server takes an answer with this in it. Nobody hears about one that's too large</summary>
    public static bool FitsInAnswer(object value) => JsonOf(value).Length <= MostAnswer;

    private static async Task<T?> Read<T>(HttpResponseMessage response) where T : class
    {
        try
        {
            using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            return (T?) new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }
        catch (SerializationException)
        {
            return null;
        }
    }

    /// <summary>false when the server doesn't have it, throws when it stops halfway</summary>
    public async Task<bool> Download(string path, string file, CancellationToken stop)
    {
        using var response = await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, stop).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return false;
        }

        using var download = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var saved = File.Create(file);
        await Copy(download, saved, stop).ConfigureAwait(false);
        return true;
    }

    // the client's timeout ends with the headers, after that a dead connection would hold this up forever
    private static async Task Copy(Stream from, Stream to, CancellationToken stop)
    {
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = from.ReadAsync(buffer, 0, buffer.Length, stop);
            var first = await Task.WhenAny(read, Task.Delay(StallLimit, stop)).ConfigureAwait(false);
            stop.ThrowIfCancellationRequested();
            if (first != read)
            {
                throw new IOException("The download stopped.");
            }

            var count = await read.ConfigureAwait(false);
            if (count == 0)
            {
                return;
            }

            await to.WriteAsync(buffer, 0, count, stop).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        http.Dispose();
    }
}
