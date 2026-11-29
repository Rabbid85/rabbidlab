using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>
/// The Drives tool in Devices, as SYSTEM: only a read. Each drive with its label, file system, size and free space, the
/// disk under it (NVMe, SSD, hard disk or USB, and its health) and whether BitLocker protects it; then the drives each
/// signed-in person has mapped, read from their own settings (HKEY_USERS\SID\Network), since SYSTEM cannot see them.
/// </summary>
internal static class Drives
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    public static bool Is(AccountOrder order) => order.Action == AccountOrder.Drives;

    public static AccountAnswer Do(AccountOrder order)
    {
        var disks = Disks();
        var locked = BitLocker();
        var rows = new List<List<string>>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom))
        {
            var letter = d.Name.Substring(0, 2).ToUpperInvariant();
            disks.TryGetValue(letter[0], out var disk);
            var ready = d.IsReady;
            rows.Add(new List<string>
            {
                letter, ready ? Safe(() => d.VolumeLabel) : "",
                d.DriveType == DriveType.CDRom ? "cd" : disk.Bus == 7 || d.DriveType == DriveType.Removable ? "usb" : disk.Bus == 17 ? "nvme" : disk.Media == 3 ? "hdd" : disk.Media == 4 ? "ssd" : "disk",
                ready ? Safe(() => d.DriveFormat) : "", locked.TryGetValue(letter, out var on) ? on : "", ready ? N(d.AvailableFreeSpace) : "", ready ? N(d.TotalSize) : "",
                disk.Name ?? "", disk.Health switch { 1 => "warning", 2 => "unhealthy", _ => disk.Name is null ? "" : "healthy" }, "", "",
            });
        }
        foreach (var (letter, user, path) in Mapped())
        {
            rows.Add(new List<string> { letter, path.Split('\\').LastOrDefault(p => p.Length > 0) ?? path, "net", "", "", "", "", "", "", user, path });
        }
        return new AccountAnswer
        {
            Ok = true, Rows = rows,
            Columns = new List<string> { "drive", "label", "kind", "fs", "bitlocker", "free", "size", "disk", "health", "user", "path" },
        };
    }

    // The physical disk under each drive letter: its name, media type (3 hard disk, 4 SSD), bus (7 USB, 17 NVMe) and health.
    private static Dictionary<char, (string? Name, int Media, int Bus, int Health)> Disks()
    {
        var found = new Dictionary<char, (string? Name, int Media, int Bus, int Health)>();
        try
        {
            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            var disks = new Dictionary<string, (string? Name, int Media, int Bus, int Health)>();
            using (var search = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId, FriendlyName, MediaType, BusType, HealthStatus FROM MSFT_PhysicalDisk")))
            {
                foreach (ManagementObject d in search.Get())
                {
                    using (d)
                    {
                        disks[Convert.ToString(d["DeviceId"], Plain) ?? ""] = (Convert.ToString(d["FriendlyName"], Plain), Int(d["MediaType"]), Int(d["BusType"]), Int(d["HealthStatus"]));
                    }
                }
            }
            using (var search = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DiskNumber, DriveLetter FROM MSFT_Partition")))
            {
                foreach (ManagementObject p in search.Get())
                {
                    using (p)
                    {
                        var letter = (char) Int(p["DriveLetter"]);
                        if (char.IsLetter(letter) && disks.TryGetValue(Convert.ToString(p["DiskNumber"], Plain) ?? "", out var disk))
                        {
                            found[char.ToUpperInvariant(letter)] = disk;
                        }
                    }
                }
            }
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // Older Windows has no storage classes: the drives are listed without their disks.
        }
        return found;
    }

    // BitLocker on each drive that has it: "on" or "off".
    private static Dictionary<string, string> BitLocker()
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var search = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption"),
                new ObjectQuery("SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume"));
            foreach (ManagementObject v in search.Get())
            {
                using (v)
                {
                    if (Convert.ToString(v["DriveLetter"], Plain) is { Length: 2 } letter)
                    {
                        found[letter] = Int(v["ProtectionStatus"]) == 1 ? "on" : "off";
                    }
                }
            }
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            // Editions without BitLocker have no such class.
        }
        return found;
    }

    // Each signed-in person's mapped drives: the letter, whose they are, and the share.
    private static IEnumerable<(string Letter, string User, string Path)> Mapped()
    {
        var found = new List<(string, string, string)>();
        try
        {
            using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default);
            foreach (var sid in users.GetSubKeyNames().Where(s => s.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !s.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase)))
            {
                using var network = users.OpenSubKey(sid + @"\Network", false);
                if (network is null)
                {
                    continue;
                }
                var who = Hives.Who(sid);
                foreach (var letter in network.GetSubKeyNames().Where(l => l.Length == 1 && char.IsLetter(l[0])))
                {
                    using var drive = network.OpenSubKey(letter, false);
                    if (drive?.GetValue("RemotePath") is string path && path.Length > 0)
                    {
                        found.Add((letter.ToUpperInvariant() + ":", who, path));
                    }
                }
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Listed without the mapped drives.
        }
        return found.OrderBy(f => f.Item1, StringComparer.Ordinal);
    }

    private static int Int(object? value)
    {
        try
        {
            return value is null ? 0 : Convert.ToInt32(value, Plain);
        }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }

    private static string N(long n) => n.ToString(Plain);

    private static string Safe(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
