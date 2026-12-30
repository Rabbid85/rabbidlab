using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace RabbidLab.Server;

/// <summary>one address of a network card</summary>
public sealed record NetCard(string Name, string Description, NetworkInterfaceType Type, IPAddress Address, int PrefixLength);

/// <summary>the networks this server is on, as ranges to scan</summary>
public static class ServerNetworks
{
    // bigger than this and we only offer the /24 around the server
    private const int BiggestPrefix = 22;

    private static readonly string[] VpnWords =
    [
        "vpn", "wireguard", "anyconnect", "fortinet", "forticlient", "globalprotect",
        "pangp", "openvpn", "tap-windows", "zerotier", "tailscale", "wintun",
        "pulse secure", "juniper", "sonicwall", "check point", "nordlynx", "cloudflare warp",
    ];

    public static List<LocalNet> Read() => Find(
        from card in NetworkInterface.GetAllNetworkInterfaces()
        where card.OperationalStatus == OperationalStatus.Up && card.NetworkInterfaceType != NetworkInterfaceType.Loopback
        from address in card.GetIPProperties().UnicastAddresses
        select new NetCard(card.Name, card.Description, card.NetworkInterfaceType, address.Address, address.PrefixLength));

    public static List<LocalNet> Find(IEnumerable<NetCard> cards)
    {
        var networks = new List<LocalNet>();
        foreach (var card in cards.Where(HasRealAddress))
        {
            var prefix = card.PrefixLength < BiggestPrefix ? 24 : card.PrefixLength;
            if (Cidr.Normal($"{card.Address}/{prefix}") is not { } cidr || networks.Any(net => net.Cidr == cidr))
            {
                continue;
            }

            var isVpn = IsVpn(card);
            var number = networks.Count(net => !net.Vpn) + 1;
            var name = number == 1 ? "This network" : $"Network {number}";
            var from = $"{(isVpn ? "VPN connection" : card.Name)} on {Environment.MachineName}, address {card.Address}";
            networks.Add(new LocalNet(cidr, isVpn ? card.Name : name, from, isVpn));
        }
        return networks;
    }

    // 169.254 is what Windows makes up when DHCP doesn't answer
    private static bool HasRealAddress(NetCard card) =>
        card.Address.AddressFamily == AddressFamily.InterNetwork
        && !card.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal);

    private static bool IsVpn(NetCard card) =>
        card.Type is NetworkInterfaceType.Ppp or NetworkInterfaceType.Tunnel
        || VpnWords.Any(word => $"{card.Name}\n{card.Description}".Contains(word, StringComparison.OrdinalIgnoreCase));
}
