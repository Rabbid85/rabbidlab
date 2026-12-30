using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace RabbidLab.Server;

internal static class Addresses
{
    private const long KeepMilliseconds = 60_000;
    private static readonly Lock Gate = new();
    private static HashSet<string> own = [];
    private static long? listed;

    /// <summary>IPv4 when it's IPv4 underneath, so the browser and the client on one computer match</summary>
    public static string? Normal(string? address) => IPAddress.TryParse(address, out var ip) ? Normal(ip).ToString() : null;

    public static IPAddress Normal(IPAddress ip) => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;

    /// <summary>what rate limits count: the address, or its /64 for IPv6. One computer can use any address in it</summary>
    public static string Network(string? address)
    {
        if (!IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6 || ip.IsIPv4MappedToIPv6)
        {
            return address ?? "";
        }

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    /// <summary>loopback, or one of this computer's network cards</summary>
    public static bool OnServer(IPAddress? ip)
    {
        if (ip is null)
        {
            return false;
        }

        var address = Normal(ip);
        return IPAddress.IsLoopback(address) || Own().Contains(address.ToString());
    }

    /// <summary>the domain this computer is in, empty for a workgroup</summary>
    public static string ComputerDomain() => (IPGlobalProperties.GetIPGlobalProperties().DomainName ?? "").ToLowerInvariant();

    private static HashSet<string> Own()
    {
        lock (Gate)
        {
            if (listed is { } last && Environment.TickCount64 - last < KeepMilliseconds)
            {
                return own;
            }

            own = ReadOwn();
            listed = Environment.TickCount64;
            return own;
        }
    }

    private static HashSet<string> ReadOwn()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .SelectMany(card => card.GetIPProperties().UnicastAddresses)
                .Select(address => Normal(address.Address).ToString())
                .ToHashSet();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }
}
