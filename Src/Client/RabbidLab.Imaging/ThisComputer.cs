using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using Microsoft.Win32;

namespace RabbidLab.Imaging;

/// <summary>what this computer is, as the server lists it</summary>
[DataContract]
internal sealed class ThisComputer
{
    // left there by the board's maker instead of a real one
    private static readonly HashSet<string> Placeholders = new(StringComparer.OrdinalIgnoreCase)
    {
        "System Serial Number",
        "System Product Name",
        "System manufacturer",
        "To be filled by O.E.M.",
        "Default string",
        "None",
        "0",
        "123456789",
    };

    [DataMember(Name = "serial")]
    public string? Serial { get; set; }

    [DataMember(Name = "maker")]
    public string? Maker { get; set; }

    [DataMember(Name = "model")]
    public string? Model { get; set; }

    [DataMember(Name = "mac")]
    public string? Mac { get; set; }

    [DataMember(Name = "memory")]
    public long? Memory { get; set; }

    /// <summary>started from the network, an ISO or a USB drive</summary>
    [DataMember(Name = "via")]
    public string? Via { get; set; }

    /// <summary>only the ones Windows may go on</summary>
    [DataMember(Name = "disks")]
    public List<DiskInfo> Disks { get; set; } = [];

    public string Name => string.Join(" ", new[] { Maker, Model }.Where(part => !string.IsNullOrEmpty(part)));

    public static ThisComputer Read()
    {
        var computer = new ThisComputer
        {
            Via = ReadBootSource(),
            Disks = Imaging.Disks.ReadAll().Where(disk => disk.Bus is { } bus && InstallPlan.IsInsideComputer(bus)).ToList(),
        };
        ReadWmi("SELECT SerialNumber FROM Win32_BIOS", row => computer.Serial = Clean(row["SerialNumber"]));
        ReadWmi("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem", row =>
        {
            computer.Model = Clean(row["Model"]);
            computer.Maker = ShortenMaker(Clean(row["Manufacturer"]), computer.Model);
            computer.Memory = row["TotalPhysicalMemory"] is { } memory ? Convert.ToInt64(memory) : null;
        });
        computer.ReadMac();
        return computer;
    }

    /// <summary>the network card in use, or any other; none when Windows PE has no driver for it</summary>
    public void ReadMac()
    {
        var card = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => IsNetworkCard(network) && network.GetPhysicalAddress().GetAddressBytes().Length == 6)
            .OrderByDescending(network => network.OperationalStatus == OperationalStatus.Up)
            .ThenByDescending(network => network.GetIPProperties().GatewayAddresses.Count)
            .FirstOrDefault();
        Mac = card is null ? null : BitConverter.ToString(card.GetPhysicalAddress().GetAddressBytes()).Replace('-', ':');
    }

    public static bool IsNetworkCard(NetworkInterface network) =>
        network.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel);

    // "Dell Inc." is Dell, and nothing at all when the model already says Dell
    private static string? ShortenMaker(string? maker, string? model)
    {
        var first = maker?.Split(' ')[0];
        if (first is not { Length: > 1 })
        {
            return maker;
        }

        return model?.StartsWith(first, StringComparison.OrdinalIgnoreCase) == true ? null : first;
    }

    private static string? ReadBootSource()
    {
        using var control = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control");
        if (control?.GetValue("PEBootServerName") is string { Length: > 0 })
        {
            return "network";
        }

        if (control?.GetValue("PEBootRamdiskSourceDrive") is not string { Length: > 1 } drive)
        {
            return null;
        }

        try
        {
            return new DriveInfo(drive.Substring(0, 1)).DriveType == DriveType.CDRom ? "iso" : "usb";
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static void ReadWmi(string query, Action<ManagementObject> read)
    {
        try
        {
            using var search = new ManagementObjectSearcher(query);
            using var row = search.Get().Cast<ManagementObject>().FirstOrDefault();
            if (row is not null)
            {
                read(row);
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            // listed without it
        }
    }

    private static string? Clean(object? value)
    {
        var text = value?.ToString().Trim();
        return string.IsNullOrEmpty(text) || Placeholders.Contains(text!) ? null : text;
    }
}
