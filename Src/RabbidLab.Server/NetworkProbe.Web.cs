using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RabbidLab.Server;

public sealed partial class NetworkProbe
{
    private const int MostPageBytes = 2 * 1024 * 1024;
    private static readonly HttpClient Http = MakeHttp();
    private readonly ConcurrentDictionary<string, SiteCertificate> certificates = new();

    private sealed record SiteCertificate(DateTime Read, int Ms, DateTime Ends, string Name, string Issuer);

    private static HttpClient MakeHttp()
    {
        var handler = new SocketsHttpHandler
        {
            MaxAutomaticRedirections = 5,

            // new connection every check, or the reply times jump around
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15),

            SslOptions =
            {
                // homelab gear signs its own, we only care that it answers
                RemoteCertificateValidationCallback = SiteCerts.Note,

                // netflix never answers on a resumed session
                AllowTlsResume = false,
            },
        };

        // just over the longest timeout you can pick
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(31) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"RabbidLab/{Product.Version}");
        return http;
    }

    private async Task<Probe> CheckPage(Sensor sensor, CancellationToken stop)
    {
        var page = await ReadPage(sensor, stop);
        if (!page.Ok || sensor.CertDays is not { } warnDays)
        {
            return page;
        }
        if (!Uri.TryCreate(sensor.Target, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
        {
            return page;
        }
        if (await PageCertificate(sensor, address, stop) is not { } certificate)
        {
            return page;
        }

        var checkedCertificate = Judge(certificate, warnDays);
        var note = $"Certificate {PlainText.LowerFirst(checkedCertificate.Note ?? "")}";
        return !checkedCertificate.Ok || checkedCertificate.Warn
            ? page with { Warn = true, Note = note, Detail = page.Note }
            : page with { Detail = note };
    }

    // once an hour is plenty
    private async Task<SiteCertificate?> PageCertificate(Sensor sensor, Uri address, CancellationToken stop)
    {
        var key = $"{address.Host}:{address.Port}";
        var isFresh = certificates.TryGetValue(key, out var known) && (Now - known.Read).TotalHours < 1;
        if (isFresh && !sensor.Trying)
        {
            return known;
        }

        try
        {
            if (await ReadCertificate(address.Host, address.Port, stop) is { } certificate)
            {
                certificates[key] = certificate;
                return certificate;
            }
        }
        catch (Exception e) when (e is SocketException or IOException or AuthenticationException or OperationCanceledException)
        {
            // the page did answer, try the certificate again next time
        }
        return null;
    }

    private static async Task<Probe> ReadPage(Sensor sensor, CancellationToken stop)
    {
        var watch = Stopwatch.StartNew();
        using var response = await Http.GetAsync(sensor.Target, HttpCompletionOption.ResponseHeadersRead, stop);
        var ms = (int) watch.ElapsedMilliseconds;
        var code = (int) response.StatusCode;
        var note = $"HTTP {code} {response.ReasonPhrase}".TrimEnd();

        // a 401 or 404 is still the site answering
        if (sensor.Expect is null)
        {
            return code < 500 ? new Probe(true, ms, note) : Probe.Down($"HTTP {code}");
        }
        if (code is < 200 or > 399)
        {
            return Probe.Down(note);
        }
        if (sensor.Expect == "text")
        {
            var text = await ReadText(response, stop);
            if (!text.Contains(sensor.Text ?? "", StringComparison.OrdinalIgnoreCase))
            {
                return Probe.Down("Expected text not found on the page");
            }
        }
        return new Probe(true, ms, note);
    }

    // stops at 2 MB, somebody will point this at an iso
    private static async Task<string> ReadText(HttpResponseMessage response, CancellationToken stop)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(stop);
        var buffer = new byte[MostPageBytes];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, stop);
        return Encoding.UTF8.GetString(buffer, 0, length);
    }

    private async Task<Probe> CheckCertificate(Sensor sensor, CancellationToken stop)
    {
        var certificate = await ReadCertificate(sensor.Target, sensor.Port ?? 443, stop);
        return certificate is null
            ? Probe.Down("No certificate")
            : Judge(certificate, sensor.WarnDays ?? SensorKinds.CertificateWarnDays);
    }

    private async Task<SiteCertificate?> ReadCertificate(string host, int port, CancellationToken stop)
    {
        using var tcp = new TcpClient();
        var watch = Stopwatch.StartNew();
        await tcp.ConnectAsync(host, port, stop);

        // any certificate, we're only here for the date on it
        await using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, stop);
        if (ssl.RemoteCertificate is not { } raw)
        {
            return null;
        }

        using var certificate = new X509Certificate2(raw);
        SiteCerts.Keep(host, port, certificate);
        return new SiteCertificate(
            Now,
            (int) watch.ElapsedMilliseconds,
            certificate.NotAfter.ToUniversalTime(),
            certificate.GetNameInfo(X509NameType.SimpleName, false),
            certificate.GetNameInfo(X509NameType.SimpleName, true));
    }

    private Probe Judge(SiteCertificate certificate, int warnDays)
    {
        var days = (int) Math.Floor((certificate.Ends - Now).TotalDays);
        var detail = $"{certificate.Name} · issued by {certificate.Issuer} · expires {certificate.Ends:MMM d, yyyy}";
        if (days < 0)
        {
            return Probe.Down($"Expired {PlainText.Count(-days, "day", "days")} ago") with { Detail = detail };
        }

        var note = days == 0 ? "Expires today" : $"Expires in {PlainText.Count(days, "day", "days")}";
        return new Probe(true, certificate.Ms, note, Warn: days < warnDays, Detail: detail);
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
}
