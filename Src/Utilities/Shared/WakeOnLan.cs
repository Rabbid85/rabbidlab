using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace RabbidLab.Shared;

/// <summary>
/// wakes a computer with a broadcast that has its MAC address in it.
/// Routers don't pass those on, so it has to come from a computer on the same network
/// </summary>
public static class WakeOnLan
{
    /// <summary>MAC addresses in one go, and network cards kept for a computer</summary>
    public const int Most = 8;

    private const int Port = 9;
    private const int MacLength = 6;
    private const int SmallestNetwork = 30;

    /// <summary>from AA:BB:CC:DD:EE:FF, with dashes, dots or nothing between them. Null when it isn't one</summary>
    public static byte[]? Mac(string? text)
    {
        var hex = new string((text ?? "").Where(letter => letter is not (':' or '-' or '.') && !char.IsWhiteSpace(letter)).ToArray());
        if (hex.Length != MacLength * 2 || !hex.All(Uri.IsHexDigit))
        {
            return null;
        }

        var mac = new byte[MacLength];
        for (var i = 0; i < MacLength; i++)
        {
            mac[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        // no card has these
        var isNobody = mac.All(part => part == 0) || mac.All(part => part == 0xFF);
        return isNobody ? null : mac;
    }

    /// <summary>as AA:BB:CC:DD:EE:FF</summary>
    public static string Text(byte[] mac) => string.Join(":", mac.Select(part => part.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>six times FF, then the MAC sixteen times</summary>
    public static byte[] Packet(byte[] mac)
    {
        const int copies = 16;
        var packet = new byte[MacLength * (copies + 1)];
        for (var i = 0; i < MacLength; i++)
        {
            packet[i] = 0xFF;
        }

        for (var copy = 1; copy <= copies; copy++)
        {
            Buffer.BlockCopy(mac, 0, packet, copy * MacLength, MacLength);
        }

        return packet;
    }

    /// <summary>192.0.2.255 for 192.0.2.28/24, null when it isn't an IPv4 network</summary>
    public static IPAddress? Broadcast(IPAddress address, int prefix)
    {
        var isNetwork = address.AddressFamily == AddressFamily.InterNetwork && prefix is >= 1 and <= SmallestNetwork;
        return isNetwork ? AddressOf(NumberOf(address) | HostBits(prefix)) : null;
    }

    /// <summary>192.0.2.0/24 for 192.0.2.28/24, the address itself when it isn't an IPv4 network</summary>
    public static string Network(IPAddress address, int prefix)
    {
        if (Broadcast(address, prefix) is not { } broadcast)
        {
            return address.ToString();
        }

        return $"{AddressOf(NumberOf(broadcast) & ~HostBits(prefix))}/{prefix}";
    }

    public static bool SameNetwork(IPAddress one, IPAddress other, int prefix) =>
        Broadcast(one, prefix) is { } broadcast && broadcast.Equals(Broadcast(other, prefix));

    private static uint HostBits(int prefix) => uint.MaxValue >> prefix;

    private static uint NumberOf(IPAddress address) =>
        address.GetAddressBytes().Aggregate(0u, (number, part) => (number << 8) | part);

    private static IPAddress AddressOf(uint number) =>
        new(new[] { (byte) (number >> 24), (byte) (number >> 16), (byte) (number >> 8), (byte) number });

    /// <summary>this computer's own IPv4 networks, with its address in each</summary>
    public static List<(IPAddress Address, int Prefix)> Networks()
    {
        var found = new List<(IPAddress, int)>();
        foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (card.OperationalStatus != OperationalStatus.Up
                || card.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            foreach (var address in card.GetIPProperties().UnicastAddresses)
            {
                if (IsOnNetwork(address.Address) && Prefix(address) is { } prefix)
                {
                    found.Add((address.Address, prefix));
                }
            }
        }

        return found;
    }

    // 169.254 is what a card gives itself when nobody gave it an address
    private static bool IsOnNetwork(IPAddress address) =>
        address.AddressFamily == AddressFamily.InterNetwork && !address.ToString().StartsWith("169.254.", StringComparison.Ordinal);

    /// <summary>24 for 255.255.255.0, null when it has no network</summary>
    public static int? Prefix(UnicastIPAddressInformation address)
    {
        try
        {
            if (address.IPv4Mask?.GetAddressBytes() is not { Length: 4 } mask)
            {
                return null;
            }

            var bits = mask.Sum(part => Convert.ToString(part, 2).Count(bit => bit == '1'));
            return bits is >= 1 and <= SmallestNetwork ? bits : null;
        }
        catch (NotImplementedException)
        {
            return null;
        }
    }

    /// <summary>wakes them from one of this computer's own addresses. Returns how many packets went out</summary>
    public static int Send(IPAddress from, int prefix, IEnumerable<byte[]> macs)
    {
        // packets get lost, and nothing answers one
        const int rounds = 3;
        var targets = new List<IPAddress> { IPAddress.Broadcast };
        if (Broadcast(from, prefix) is { } broadcast)
        {
            targets.Add(broadcast);
        }

        var sent = 0;
        using var udp = new UdpClient(new IPEndPoint(from, 0)) { EnableBroadcast = true };
        foreach (var packet in macs.Take(Most).Select(Packet))
        {
            for (var round = 0; round < rounds; round++)
            {
                sent += targets.Count(target => IsSent(udp, packet, target));
            }
        }

        return sent;
    }

    private static bool IsSent(UdpClient udp, byte[] packet, IPAddress target)
    {
        try
        {
            udp.Send(packet, packet.Length, new IPEndPoint(target, Port));
            return true;
        }
        catch (SocketException)
        {
            // no way out to there, the others may still work
            return false;
        }
    }
}
