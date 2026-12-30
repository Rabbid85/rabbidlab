using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>https to a device we sign in to. The password only goes to a certificate Windows trusts, or the pinned one</summary>
public sealed class DeviceHttp : IDisposable
{
    private readonly string? pin;
    private readonly SocketsHttpHandler handler;
    private string? seen;
    private bool isTrusted;

    /// <summary>acceptAny is for Check now, that's how you get a certificate to pin</summary>
    public DeviceHttp(string? pin, bool acceptAny, TimeSpan timeout)
    {
        this.pin = pin;
        handler = new SocketsHttpHandler
        {
            // a redirect could take the password somewhere else
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(6),
        };
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
        {
            seen = certificate is null ? null : Fingerprint(certificate);
            Expires = certificate is null ? null : new X509Certificate2(certificate).NotAfter.ToUniversalTime();
            isTrusted = errors == SslPolicyErrors.None;
            return isTrusted || (pin is null ? acceptAny : seen == pin);
        };

        Http = new HttpClient(handler) { Timeout = timeout };
        Http.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbidLab/{Product.Version}");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public HttpClient Http { get; }

    /// <summary>certificate to pin, null when Windows trusts it anyway</summary>
    public string? Offer => isTrusted ? null : seen;

    /// <summary>when its certificate runs out, null over plain http</summary>
    public DateTime? Expires { get; private set; }

    /// <summary>type the scheme yourself to get plain http</summary>
    public static string Root(string target) =>
        target.Contains("://", StringComparison.Ordinal) ? target.TrimEnd('/') : $"https://{target}";

    public async Task<JsonElement> Get(string url, CancellationToken stop)
    {
        using var response = await Http.GetAsync(url, stop);
        return await ReadJson(response, stop);
    }

    public async Task<JsonElement> Post(string url, Dictionary<string, string> form, CancellationToken stop)
    {
        using var response = await Http.PostAsync(url, new FormUrlEncodedContent(form), stop);
        return await ReadJson(response, stop);
    }

    /// <summary>null when the device has no such address</summary>
    public async Task<WebSocket?> OpenSocket(string url, CancellationToken stop)
    {
        var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        try
        {
            // through our own handler, so the certificate is checked the same way
            await socket.ConnectAsync(new Uri(url), new HttpMessageInvoker(handler, disposeHandler: false), stop);
            return socket;
        }
        catch (WebSocketException e)
        {
            var status = socket.HttpStatusCode;
            socket.Dispose();
            if (status == HttpStatusCode.NotFound)
            {
                return null;
            }
            throw e.InnerException as HttpRequestException ?? new HttpRequestException(e.Message, e, status == 0 ? null : status);
        }
    }

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response, CancellationToken stop)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"HTTP {(int) response.StatusCode}", null, response.StatusCode);
        }
        await using var stream = await response.Content.ReadAsStreamAsync(stop);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: stop);
        return document.RootElement.Clone();
    }

    /// <summary>what went wrong in plain words, null when we don't know either</summary>
    public string? Explain(Exception e)
    {
        for (var inner = e; inner is not null; inner = inner.InnerException)
        {
            if (inner is AuthenticationException)
            {
                return pin is not null && seen is not null && seen != pin
                    ? "The certificate has changed. Edit the sensor and select Check now to review it."
                    : "The certificate is not trusted. Edit the sensor and select Check now to trust it.";
            }
        }

        return (e as HttpRequestException)?.StatusCode switch
        {
            null => null,
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Sign-in failed: check the username and password",
            { } code => $"HTTP {(int) code}",
        };
    }

    public Probe Failed(string note) => Probe.Down(note) with { Pin = Offer };

    /// <summary>signing out is just being polite, so nobody waits long for it</summary>
    public static async Task SignOut(Func<Task> signOut)
    {
        try
        {
            await signOut().WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception)
        {
            // the check already has its answer
        }
    }

    /// <summary>certificate to pin for a sensor saved without Check now</summary>
    public static async Task<string?> Peek(string address, CancellationToken stop)
    {
        using var device = new DeviceHttp(null, acceptAny: true, TimeSpan.FromSeconds(8));
        try
        {
            using var response = await device.Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UriFormatException)
        {
            // off or wrong address, the first check will say so
        }
        return device.Offer;
    }

    public void Dispose() => Http.Dispose();

    private static string Fingerprint(X509Certificate certificate)
    {
        var hash = Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
        return string.Join(':', hash.Chunk(2).Select(pair => new string(pair)));
    }
}
