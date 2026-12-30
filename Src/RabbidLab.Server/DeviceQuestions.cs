using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>asks a device that answered what it is</summary>
internal sealed partial class DeviceQuestions(INetProbe probe, string community, IReadOnlyDictionary<string, string> systems)
{
    private const int PortsAtOnce = 12;
    private const int LongestTitle = 120;

    private static readonly int[] Ports =
    [
        21, 22, 23, 53, 80, 88, 135, 139, 389, 443, 445, 515,
        554, 631, 902, 3389, 5000, 5001, 5985, 8000, 8080, 9100, 62078,
    ];

    // where its web page may be, the secure ones first
    private static readonly (int Port, bool Tls)[] WebPorts =
        [(443, true), (5001, true), (80, false), (8080, false), (8000, false), (5000, false)];

    private readonly IReadOnlyList<string> gateways = probe.Gateways();

    /// <summary>what we know before asking: how it answered and its MAC</summary>
    public NetFacts Start(IPAddress ip, int? ping, int? ttl, string? mac) => new(ip.ToString())
    {
        Ping = ping,
        Ttl = ttl,
        Mac = mac,
        IsGateway = gateways.Contains(ip.ToString()),
    };

    public async Task<NetFacts> Ask(NetFacts facts, bool isDeep, CancellationToken stop)
    {
        var ip = IPAddress.Parse(facts.Ip);
        var ports = await OpenPorts(ip, stop);
        var dns = await probe.Dns(ip, stop);
        var (netBios, netBiosMac) = await probe.NetBios(ip, stop);
        var isWindows = ports.Contains(445) || ports.Contains(135);
        var (descr, snmpName) = isWindows ? (null, null) : await probe.Snmp(ip, community, stop);

        var answered = facts with
        {
            Ports = ports,
            Dns = dns,
            NetBios = netBios,
            Mac = facts.Mac ?? netBiosMac,
            SnmpDescr = descr,
            SnmpName = snmpName,
            Says = isDeep ? await Says(ip, ports, stop) : null,
        };
        return answered with { Os = answered.Name is { } name ? systems.GetValueOrDefault(name) : null };
    }

    private async Task<List<int>> OpenPorts(IPAddress ip, CancellationToken stop)
    {
        var open = new ConcurrentBag<int>();
        var limits = new ParallelOptions { MaxDegreeOfParallelism = PortsAtOnce, CancellationToken = stop };
        await Parallel.ForEachAsync(Ports, limits, async (port, token) =>
        {
            if (await probe.Tcp(ip, port, token) == true)
            {
                open.Add(port);
            }
        });
        return [.. open.Order()];
    }

    private async Task<NetSays> Says(IPAddress ip, List<int> ports, CancellationToken stop)
    {
        var html = await FirstPage(ip, ports, stop);
        var certificatePort = ports.Contains(443) ? 443 : 5001;
        var certificate = ports.Contains(certificatePort) ? await probe.Certificate(ip, certificatePort, stop) : null;
        var ssh = ports.Contains(22) ? await probe.Banner(ip, 22, stop) : null;
        return new NetSays(Title(html), html, certificate, ssh);
    }

    private async Task<string?> FirstPage(IPAddress ip, List<int> ports, CancellationToken stop)
    {
        foreach (var (port, tls) in WebPorts.Where(web => ports.Contains(web.Port)))
        {
            if (await probe.Page(ip, port, tls, stop) is { } html)
            {
                return html;
            }
        }
        return null;
    }

    private static string? Title(string? html)
    {
        var title = WebUtility.HtmlDecode(TitleTag().Match(html ?? "").Groups[1].Value);
        var words = title.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries);
        return PlainText.Line(string.Join(' ', words), LongestTitle);
    }

    [GeneratedRegex("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleTag();
}
