using System.Net;

namespace RabbidLab.Server;

/// <summary>a network this server is on</summary>
public sealed record LocalNet(string Cidr, string Name, string From, bool Vpn);

/// <summary>how a scan reaches the network, tests bring their own</summary>
public interface INetProbe
{
    // Windows, remote access and the web, for whatever blocks ping
    private static readonly int[] KnockPorts = [445, 3389, 135, 22, 80, 443];

    /// <summary>the wait between two addresses: 96 at once at about 3.2 s each is 30 a second</summary>
    TimeSpan Pace => TimeSpan.FromMilliseconds(33);

    Task<(bool Alive, int? Ms, int? Ttl)> Ping(IPAddress ip, TimeSpan wait, CancellationToken stop);

    /// <summary>true is open, false is refused (so it's there), null is no answer</summary>
    Task<bool?> Tcp(IPAddress ip, int port, CancellationToken stop);

    /// <summary>MAC by IP address</summary>
    Dictionary<string, string> Arp();

    Task<string?> Dns(IPAddress ip, CancellationToken stop);

    Task<(string? Name, string? Mac)> NetBios(IPAddress ip, CancellationToken stop);

    Task<(string? Descr, string? Name)> Snmp(IPAddress ip, string community, CancellationToken stop);

    /// <summary>the start of its web page</summary>
    Task<string?> Page(IPAddress ip, int port, bool tls, CancellationToken stop);

    /// <summary>who the certificate is for and from, in words</summary>
    Task<string?> Certificate(IPAddress ip, int port, CancellationToken stop);

    /// <summary>the line an SSH server greets with</summary>
    Task<string?> Banner(IPAddress ip, int port, CancellationToken stop);

    IReadOnlyList<string> Gateways();

    IReadOnlyList<LocalNet> LocalNetworks();

    /// <summary>is anything there, even if it blocks ping</summary>
    async Task<bool> AnswersPort(IPAddress ip, CancellationToken stop)
    {
        foreach (var port in KnockPorts)
        {
            if (await Tcp(ip, port, stop) is not null)
            {
                return true;
            }
        }
        return false;
    }
}
