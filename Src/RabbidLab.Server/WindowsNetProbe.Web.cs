using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace RabbidLab.Server;

/// <summary>what a device says about itself: its web page, certificate and SSH banner</summary>
public sealed partial class WindowsNetProbe
{
    private const int MostPage = 65536;
    private const int MostBanner = 256;

    private static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(3);

    // nearly every device signs its own certificate, and we only send the request
    private static readonly HttpClient Web = new(new SocketsHttpHandler
    {
        SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true },
        ConnectTimeout = AnswerWait,
        MaxAutomaticRedirections = 3,
        UseCookies = false,
    })
    {
        Timeout = AnswerWait,
    };

    public async Task<string?> Page(IPAddress ip, int port, bool tls, CancellationToken stop)
    {
        var address = $"{(tls ? "https" : "http")}://{ip}:{port}/";
        try
        {
            using var response = await Web.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop);
            await using var body = await response.Content.ReadAsStreamAsync(stop);
            var start = new byte[MostPage];
            var length = await body.ReadAtLeastAsync(start, MostPage, throwOnEndOfStream: false, stop);
            return Encoding.UTF8.GetString(start, 0, length);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidOperationException || IsTimeout(e, stop))
        {
            return null;
        }
    }

    public async Task<string?> Certificate(IPAddress ip, int port, CancellationToken stop)
    {
        using var limit = LimitTo(AnswerWait, stop);
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(ip, port, limit.Token);
            await using var ssl = new SslStream(tcp.GetStream());
            var options = new SslClientAuthenticationOptions
            {
                TargetHost = ip.ToString(),
                RemoteCertificateValidationCallback = (_, _, _, _) => true, // we only want to see it
            };
            await ssl.AuthenticateAsClientAsync(options, limit.Token);
            return ssl.RemoteCertificate is X509Certificate2 certificate ? Describe(certificate) : null;
        }
        catch (Exception e) when (e is SocketException or IOException or AuthenticationException || IsTimeout(e, stop))
        {
            return null;
        }
    }

    private static string Describe(X509Certificate2 certificate)
    {
        var owner = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        var issuer = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: true);
        var isSelfSigned = string.Equals(certificate.Subject, certificate.Issuer, StringComparison.OrdinalIgnoreCase);
        return $"For {owner}, {(isSelfSigned ? "self-signed" : $"from {issuer}")}, until {certificate.NotAfter:MMM d, yyyy}";
    }

    public async Task<string?> Banner(IPAddress ip, int port, CancellationToken stop)
    {
        using var limit = LimitTo(AnswerWait, stop);
        using var tcp = new TcpClient();
        try
        {
            await tcp.ConnectAsync(ip, port, limit.Token);
            var start = new byte[MostBanner];
            var length = await tcp.GetStream().ReadAsync(start, limit.Token);
            return PlainText.Trimmed(Encoding.ASCII.GetString(start, 0, length).Split('\n')[0]);
        }
        catch (Exception e) when (e is SocketException or IOException || IsTimeout(e, stop))
        {
            return null;
        }
    }
}
