using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace RabbidLab.Setup;

/// <summary>this computer's names and addresses</summary>
public static class ThisComputer
{
    // their addresses change with every restart, and each change would mean a new certificate
    private static readonly string[] VirtualAdapters =
    {
        "hyper-v",
        "vethernet",
        "wsl",
        "virtualbox",
        "vmware",
        "tap-",
        "wireguard",
        "wintun",
        "vpn",
        "docker",
        "loopback",
    };

    private sealed class NetworkFacts
    {
        public string Domain;
        public List<string> Addresses;
        public DateTime ReadAt;
    }

    private static readonly object Reading = new object();
    private static NetworkFacts lastRead;

    public static string ShortName => Environment.MachineName.ToLowerInvariant();

    /// <summary>server.domain, or only the server's name outside a domain</summary>
    public static string FullName
    {
        get
        {
            var domain = Domain;
            return domain.Length == 0 ? ShortName : (ShortName + "." + domain).ToLowerInvariant();
        }
    }

    /// <summary>empty outside a domain</summary>
    public static string Domain => Network().Domain;

    /// <summary>IPv4 only, of real networks that are up</summary>
    public static List<string> Addresses() => Network().Addresses.ToList();

    /// <summary>Contoso from contoso.local; empty outside a domain</summary>
    public static string SuggestedName
    {
        get
        {
            var first = Domain.Split('.')[0];
            if (first.Length <= 4)
            {
                return first.ToUpperInvariant();
            }

            return char.ToUpperInvariant(first[0]) + first.Substring(1);
        }
    }

    // the pages redraw their addresses on every key pressed, no need to ask windows each time
    private static NetworkFacts Network()
    {
        lock (Reading)
        {
            if (lastRead == null || DateTime.UtcNow - lastRead.ReadAt >= TimeSpan.FromSeconds(5))
            {
                lastRead = new NetworkFacts
                {
                    Domain = IPGlobalProperties.GetIPGlobalProperties().DomainName ?? "",
                    Addresses = ReadAddresses(),
                    ReadAt = DateTime.UtcNow,
                };
            }

            return lastRead;
        }
    }

    private static List<string> ReadAddresses()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up && !IsVirtual(adapter))
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .Where(unicast => unicast.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(unicast => unicast.Address.ToString())
            .Where(address => !address.StartsWith("169.254."))
            .Distinct()
            .ToList();
    }

    private static bool IsVirtual(NetworkInterface adapter)
    {
        switch (adapter.NetworkInterfaceType)
        {
            case NetworkInterfaceType.Loopback:
            case NetworkInterfaceType.Ppp:
            case NetworkInterfaceType.Tunnel:
                return true;
            default:
                var name = adapter.Name + " " + adapter.Description;
                return VirtualAdapters.Any(word => name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }
}
