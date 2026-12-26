using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.Serialization;
using Microsoft.Win32;

namespace RabbidLab.Imaging;

/// <summary>What this computer is, as the server lists it.</summary>
[DataContract]
internal sealed class ThisComputer
{
    [DataMember(Name = "serial")] public string? Serial { get; set; }
    [DataMember(Name = "maker")] public string? Maker { get; set; }
    [DataMember(Name = "model")] public string? Model { get; set; }
    [DataMember(Name = "mac")] public string? Mac { get; set; }
    [DataMember(Name = "memory")] public long? Memory { get; set; }
    [DataMember(Name = "via")] public string? Via { get; set; }

    /// <summary>The disks Windows may go on.</summary>
    [DataMember(Name = "disks")] public List<DiskInfo> Disks { get; set; } = new();

    public string Name => string.Join(" ", new[] { Maker, Model }.Where(x => !string.IsNullOrEmpty(x)));

    public static ThisComputer Read()
    {
        var found = new ThisComputer { Via = From() };
        Ask("SELECT SerialNumber FROM Win32_BIOS", o => found.Serial = Text(o["SerialNumber"]));
        Ask("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem", o =>
        {
            (found.Maker, found.Model) = (Text(o["Manufacturer"]), Text(o["Model"]));
            found.Memory = o["TotalPhysicalMemory"] is { } m ? Convert.ToInt64(m) : null;
        });
        // "Dell Inc." and "Dell OptiPlex" make one Dell.
        if (found.Maker is { } maker && maker.Split(' ')[0] is { Length: > 1 } first)
        {
            found.Maker = found.Model?.StartsWith(first, StringComparison.OrdinalIgnoreCase) == true ? null : first;
        }
        found.Disks = Imaging.Disks.All().Where(d => d.Bus is { } bus && InstallPlan.May(bus)).ToList();
        found.ReadMac();
        return found;
    }

    /// <summary>The network card in use, or the first one when none is connected. Null when Windows PE has no driver for any.</summary>
    public void ReadMac()
    {
        var card = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && n.GetPhysicalAddress().GetAddressBytes().Length == 6)
            .OrderByDescending(n => n.OperationalStatus == OperationalStatus.Up).ThenByDescending(n => n.GetIPProperties().GatewayAddresses.Count).FirstOrDefault();
        Mac = card is null ? null : BitConverter.ToString(card.GetPhysicalAddress().GetAddressBytes()).Replace('-', ':');
    }

    // Windows PE keeps what it started from: a network boot server, or the drive the boot image was read from.
    private static string? From()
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

    private static void Ask(string query, Action<ManagementObject> take)
    {
        try
        {
            using var search = new ManagementObjectSearcher(query);
            foreach (ManagementObject o in search.Get())
            {
                using (o)
                {
                    take(o);
                    return;
                }
            }
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // Listed without it.
        }
    }

    // What a board's maker left in place of a serial number or model is the same as none.
    private static readonly HashSet<string> Filler = new(StringComparer.OrdinalIgnoreCase) { "System Serial Number", "System Product Name", "System manufacturer", "To be filled by O.E.M.", "Default string", "None", "0", "123456789" };

    private static string? Text(object? value) => value?.ToString().Trim() is { Length: > 0 } s && !Filler.Contains(s) ? s : null;
}
