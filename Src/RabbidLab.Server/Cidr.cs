using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace RabbidLab.Server;

/// <summary>IPv4 ranges we can scan, /20 to /30</summary>
public static class Cidr
{
    private const int BiggestRange = 20;
    private const int SmallestRange = 30;

    /// <summary>10.10.1.7/24 becomes 10.10.1.0/24, null when we can't scan it</summary>
    public static string? Normal(string? cidr) =>
        TryRead(cidr, out var start, out var bits) ? $"{Address(start)}/{bits.ToString(CultureInfo.InvariantCulture)}" : null;

    /// <summary>how many addresses there are to scan, 0 when we can't scan it</summary>
    public static int Size(string cidr) => TryRead(cidr, out _, out var bits) ? (1 << (32 - bits)) - 2 : 0;

    /// <summary>every address in it, without the network and broadcast ones</summary>
    public static List<IPAddress> Addresses(string cidr)
    {
        if (!TryRead(cidr, out var start, out _))
        {
            return [];
        }
        return [.. Enumerable.Range(1, Size(cidr)).Select(i => Address(start + (uint) i))];
    }

    public static bool Contains(string cidr, string ip) =>
        TryRead(cidr, out var start, out var bits) && Number(ip) is { } number && (number & Mask(bits)) == start;

    /// <summary>an IPv4 address as a number, to sort and compare by</summary>
    public static uint? Number(string? ip)
    {
        if (!IPAddress.TryParse(ip, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }
        return BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
    }

    private static bool TryRead(string? cidr, out uint start, out int bits)
    {
        start = 0;
        bits = 0;
        var parts = (cidr ?? "").Split('/', 2);
        if (parts.Length < 2
            || Number(parts[0].Trim()) is not { } number
            || !int.TryParse(parts[1].Trim(), out bits)
            || bits is < BiggestRange or > SmallestRange)
        {
            return false;
        }

        start = number & Mask(bits);
        return true;
    }

    private static uint Mask(int bits) => uint.MaxValue << (32 - bits);

    private static IPAddress Address(uint number)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, number);
        return new IPAddress(bytes);
    }
}
