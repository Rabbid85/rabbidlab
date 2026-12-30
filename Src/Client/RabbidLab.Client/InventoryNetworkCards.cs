using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>the real network cards in the inventory, for Wake-on-LAN. No VPN, Hyper-V or Bluetooth ones</summary>
internal static class InventoryNetworkCards
{
    private const int UnknownMedium = 0;
    private const int WifiMedium = 9;
    private const int WiredMedium = 14;
    private const string NetworkSpace = @"root\StandardCimv2";

    private static readonly string[] VirtualNames =
    {
        "virtual",
        "hyper-v",
        "vpn",
        "tap-",
        "bluetooth",
        "loopback",
        "miniport",
        "vmware",
        "virtualbox",
    };

    /// <summary>wired first, null when Windows wouldn't say</summary>
    public static List<NicReport>? Read()
    {
        var mediums = Mediums();
        var armed = WakeArmed();
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Select(card => Report(card, mediums, armed))
                .OfType<NicReport>()
                .OrderBy(card => card.Kind == "wifi")
                .ThenBy(card => !card.Up)
                .Take(WakeOnLan.Most)
                .ToList();
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    // null when it isn't a real card
    private static NicReport? Report(NetworkInterface card, Dictionary<int, int>? mediums, HashSet<string>? armed)
    {
        var properties = card.GetIPProperties();
        if (KindOf(card, IndexOf(properties), mediums) is not { } kind
            || WakeOnLan.Mac(card.GetPhysicalAddress().ToString()) is not { } mac)
        {
            return null;
        }

        var address = properties.UnicastAddresses.FirstOrDefault(IsUsable);
        return new NicReport
        {
            Name = card.Name,
            Mac = WakeOnLan.Text(mac),
            Kind = kind,
            Ip = address?.Address.ToString(),
            Prefix = address is null ? 0 : WakeOnLan.Prefix(address) ?? 0,
            Up = card.OperationalStatus == OperationalStatus.Up,
            Wake = armed?.Contains(card.Description),
            WakeOff = kind == "wired" ? WakesFromOff(card.Name) : null,
        };
    }

    // not the ones Windows makes up when there's no DHCP
    private static bool IsUsable(UnicastIPAddressInformation address) =>
        address.Address.AddressFamily == AddressFamily.InterNetwork
        && !address.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal);

    // wired, wifi or null for one that isn't real
    private static string? KindOf(NetworkInterface card, int index, Dictionary<int, int>? mediums)
    {
        if (VirtualNames.Any(name => card.Description.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0))
        {
            return null;
        }

        var isWifi = card.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
        bool isWired;
        if (mediums is null)
        {
            isWired = card.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet;
        }
        else if (mediums.TryGetValue(index, out var medium))
        {
            isWifi |= medium == WifiMedium;
            isWired = medium is UnknownMedium or WiredMedium;
        }
        else
        {
            return null;
        }

        if (isWifi)
        {
            return "wifi";
        }

        return isWired ? "wired" : null;
    }

    private static int IndexOf(IPInterfaceProperties properties)
    {
        try
        {
            return properties.GetIPv4Properties()?.Index ?? -1;
        }
        catch (NetworkInformationException)
        {
            return -1;
        }
    }

    // what kind each hardware card is, by its index. Null when Windows couldn't be asked
    private static Dictionary<int, int>? Mediums()
    {
        Dictionary<int, int>? mediums = null;
        Inventory.Wmi(NetworkSpace, "SELECT InterfaceIndex, HardwareInterface, NdisPhysicalMedium FROM MSFT_NetAdapter", card =>
        {
            mediums ??= new Dictionary<int, int>();
            if (card["HardwareInterface"] is true && card["InterfaceIndex"] is { } index)
            {
                var medium = Convert.ToInt32(card["NdisPhysicalMedium"], CultureInfo.InvariantCulture);
                mediums[Convert.ToInt32(index, CultureInfo.InvariantCulture)] = medium;
            }
        });
        return mediums;
    }

    // every maker names this setting differently. Null when the card doesn't have it
    private static bool? WakesFromOff(string name)
    {
        const string everySetting = "SELECT DisplayName, DisplayValue FROM MSFT_NetAdapterAdvancedPropertySettingData";
        var escaped = name.Replace("\\", "\\\\").Replace("'", "\\'");
        bool? wakes = null;
        try
        {
            WmiRows.Read(NetworkSpace, $"{everySetting} WHERE Name = '{escaped}'", setting =>
            {
                var label = Inventory.Text(setting["DisplayName"]) ?? "";
                var isIt = Regex.IsMatch(label, "shutdown wake|wake from (power off|shutdown)|power off state", RegexOptions.IgnoreCase);
                var isAboutSpeed = label.IndexOf("speed", StringComparison.OrdinalIgnoreCase) >= 0;
                if (wakes is null && isIt && !isAboutSpeed)
                {
                    wakes = Regex.IsMatch(Inventory.Text(setting["DisplayValue"]) ?? "", "^(enabled|on)$", RegexOptions.IgnoreCase);
                }
            });
        }
        catch (Exception e) when (Errors.IsNoAnswer(e))
        {
            // as if it had none
        }

        return wakes;
    }

    // the devices allowed to wake the computer, by name. Null when powercfg wouldn't say
    private static HashSet<string>? WakeArmed()
    {
        try
        {
            var powercfg = WindowsTool.Run("powercfg.exe", "/devicequery wake_armed", TimeSpan.FromSeconds(10));
            if (powercfg.ExitCode != 0)
            {
                return null;
            }

            var names = powercfg.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(name => name.Trim());
            return new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
