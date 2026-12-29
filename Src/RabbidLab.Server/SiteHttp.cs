using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RabbidLab.Server;

/// <summary>how we read other people's sites. Any certificate will do, we only look at what everyone gets to see</summary>
internal static class SiteHttp
{
    // an iDRAC can take 4 seconds
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(8);

    public static readonly HttpClient Any = Client(guarded: false);

    /// <summary>for an address someone typed, never gets to this server or a link-local one</summary>
    public static readonly HttpClient Guarded = Client(guarded: true);

    private const int MaxPage = 512 * 1024;
    private const int MaxRedirects = 2;

    private sealed class RefusedSite(string host) : IOException($"{host} is on this server or a link-local address");

    private static HttpClient Client(bool guarded)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,

            // an iDRAC gives a 404 when you don't ask for gzip
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = ConnectTimeout,
            SslOptions =
            {
                // Netflix never answers on a resumed session
                AllowTlsResume = false,
                RemoteCertificateValidationCallback = SiteCerts.Note,

                // looking up revocation can hang
                CertificateChainPolicy = new X509ChainPolicy
                {
                    DisableCertificateDownloads = true,
                    RevocationMode = X509RevocationMode.NoCheck,
                },
            },
        };
        if (guarded)
        {
            // checked on every connection, a redirect or DNS name could still lead back here
            handler.ConnectCallback = ConnectGuarded;
        }

        var http = new HttpClient(handler) { Timeout = Timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbidLab/{Product.Version}");
        http.DefaultRequestHeaders.Accept.ParseAdd("text/html,image/*;q=0.9,*/*;q=0.8");
        return http;
    }

    private static async ValueTask<Stream> ConnectGuarded(SocketsHttpConnectionContext context, CancellationToken stop)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = await Dns.GetHostAddressesAsync(host, stop);
        if (addresses.Length == 0)
        {
            throw new SocketException((int) SocketError.HostNotFound);
        }

        var allowed = addresses.Where(address => !SiteAddress.IsRefused(address)).ToArray();
        if (allowed.Length == 0)
        {
            throw new RefusedSite(host);
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, stop);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public static bool IsNoAnswer(Exception e) =>
        e is HttpRequestException
            or OperationCanceledException
            or IOException
            or UriFormatException
            or InvalidOperationException
            or NotSupportedException;

    public static bool IsRefused(Exception e)
    {
        for (var inner = e; inner is not null; inner = inner.InnerException)
        {
            if (inner is RefusedSite)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>follows the redirects a page does itself too, like ESXi's front page to /ui</summary>
    public static async Task<SitePage> ReadPage(HttpClient http, Uri address, CancellationToken stop)
    {
        for (var redirects = 0; ; redirects++)
        {
            using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop);
            var html = await ReadHtml(response, stop);
            var page = new SitePage(html, response.RequestMessage?.RequestUri ?? address, response.IsSuccessStatusCode);
            if (redirects == MaxRedirects || page.Redirect() is not { } next)
            {
                return page;
            }
            address = next;
        }
    }

    // Yahoo Finance's page is 1.5 MB, all we want is in the first 80 KB
    private static async Task<string> ReadHtml(HttpResponseMessage response, CancellationToken stop)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(stop);
        using var page = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int count;
        while ((count = await stream.ReadAsync(buffer, stop)) > 0 && page.Length + count <= MaxPage)
        {
            // the end of the head can be cut in two
            var searchFrom = (int) Math.Max(0, page.Length - 6);
            page.Write(buffer, 0, count);
            if (HeadOf(page, searchFrom) is { } head && SitePage.HasNameOrIcon(head))
            {
                return head;
            }
        }
        return Encoding.UTF8.GetString(page.GetBuffer(), 0, (int) page.Length);
    }

    private static string? HeadOf(MemoryStream page, int searchFrom)
    {
        var bytes = page.GetBuffer().AsSpan(0, (int) page.Length);
        var end = "</head"u8;
        for (var i = searchFrom; i <= bytes.Length - end.Length; i++)
        {
            if (Ascii.EqualsIgnoreCase(bytes.Slice(i, end.Length), end))
            {
                return Encoding.UTF8.GetString(bytes[..i]);
            }
        }
        return null;
    }

    /// <summary>null when it's bigger than that</summary>
    public static async Task<byte[]?> ReadFile(HttpResponseMessage response, int limit, CancellationToken stop)
    {
        if (response.Content.Headers.ContentLength > limit)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(stop);
        using var file = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int count;
        while ((count = await stream.ReadAsync(buffer, stop)) > 0)
        {
            if (file.Length + count > limit)
            {
                return null;
            }
            file.Write(buffer, 0, count);
        }
        return file.ToArray();
    }
}
