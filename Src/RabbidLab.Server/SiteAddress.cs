using System.Net;
using System.Net.Sockets;

namespace RabbidLab.Server;

/// <summary>which site an address is, and whose network it's on</summary>
public static class SiteAddress
{
    /// <summary>the short name counts too, and another name under the same domain. An IP is only itself</summary>
    public static bool IsSameSite(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (Parse(from) is not null || Parse(to) is not null)
        {
            return false;
        }

        var fromParts = from.ToLowerInvariant().Split('.');
        var toParts = to.ToLowerInvariant().Split('.');
        if (fromParts.Length == 1 || toParts.Length == 1)
        {
            return fromParts[0] == toParts[0];
        }

        // three for example.co.uk
        var isCountry = fromParts[^1].Length == 2 && fromParts[^2].Length <= 3;
        var count = isCountry ? 3 : 2;
        return fromParts.Length >= count
            && toParts.Length >= count
            && fromParts[^count..].SequenceEqual(toParts[^count..]);
    }

    private static IPAddress? Parse(string host) => IPAddress.TryParse(host.Trim('[', ']'), out var ip) ? ip : null;

    /// <summary>this server or a link-local address, we don't read those for anyone</summary>
    public static bool IsRefused(IPAddress address)
    {
        var ip = Addresses.Normal(address);
        return ip.Equals(IPAddress.Any)
            || ip.Equals(IPAddress.IPv6Any)
            || ip.IsIPv6LinkLocal
            || IsLinkLocal(ip)
            || Addresses.OnServer(ip);
    }

    private static bool IsLinkLocal(IPAddress ip) => ip.GetAddressBytes() is [169, 254, _, _];

    public static bool IsOnLan(IPAddress ip) =>
        ip.IsIPv6UniqueLocal
        || ip.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and < 32, _, _] or [192, 168, _, _] or [100, >= 64 and < 128, _, _];

    public static bool IsPublic(IPAddress ip) =>
        !IsOnLan(ip)
        && !IPAddress.IsLoopback(ip)
        && !ip.IsIPv6LinkLocal
        && !ip.IsIPv6SiteLocal
        && !IsLinkLocal(ip)
        && ip.GetAddressBytes() is not [0, _, _, _];

    /// <summary>IPv4 when it has one</summary>
    public static async Task<IPAddress?> IpOf(string host, CancellationToken stop)
    {
        if (Parse(host) is { } ip)
        {
            return ip;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var found = await Dns.GetHostAddressesAsync(host, timeout.Token);
            return found.OrderBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).FirstOrDefault();
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>from reverse DNS without the domain, such as esxi01</summary>
    public static async Task<string?> ComputerName(IPAddress ip, CancellationToken stop)
    {
        // that would be the server's own name
        if (IPAddress.IsLoopback(ip))
        {
            return null;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            var entry = await Dns.GetHostEntryAsync(ip.ToString(), timeout.Token);
            return entry.HostName.Length == 0 || Parse(entry.HostName) is not null ? null : entry.HostName.Split('.')[0];
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }
}
