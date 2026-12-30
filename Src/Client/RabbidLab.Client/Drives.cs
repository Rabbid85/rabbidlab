using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>the Drives tool: this computer's drives with their disk and BitLocker, then everybody's mapped drives</summary>
internal static class Drives
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    private sealed class PhysicalDisk
    {
        public string Name { get; set; } = "";
        public int Media { get; set; }
        public int Bus { get; set; }
        public int Health { get; set; }
    }

    private sealed class MappedDrive
    {
        public string Letter { get; set; } = "";
        public string User { get; set; } = "";
        public string Path { get; set; } = "";
    }

    public static bool Is(AccountOrder order) => order.Action == AccountOrder.Drives;

    public static AccountAnswer Do(AccountOrder order)
    {
        var disks = DisksByLetter();
        var bitLocker = BitLocker();
        var rows = new List<List<string>>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom)
            {
                rows.Add(RowOf(drive, disks, bitLocker));
            }
        }

        rows.AddRange(MappedDrives().OrderBy(drive => drive.Letter, StringComparer.Ordinal).Select(RowOf));
        return new AccountAnswer
        {
            Ok = true,
            Rows = rows,
            Columns = new List<string> { "drive", "label", "kind", "fs", "bitlocker", "free", "size", "disk", "health", "user", "path" },
        };
    }

    private static List<string> RowOf(DriveInfo drive, Dictionary<char, PhysicalDisk> disks, Dictionary<string, string> bitLocker)
    {
        var letter = drive.Name.Substring(0, 2).ToUpperInvariant();
        disks.TryGetValue(letter[0], out var disk);
        bitLocker.TryGetValue(letter, out var protection);
        var facts = new DriveFacts(drive);
        return new List<string>
        {
            letter,
            facts.Label,
            KindOf(drive.DriveType, disk),
            facts.Format,
            protection ?? "",
            facts.Free,
            facts.Size,
            disk?.Name ?? "",
            disk is null ? "" : HealthOf(disk),
            "",
            "",
        };
    }

    private static List<string> RowOf(MappedDrive drive)
    {
        var share = drive.Path.Split('\\').LastOrDefault(part => part.Length > 0) ?? drive.Path;
        return new List<string> { drive.Letter, share, "net", "", "", "", "", "", "", drive.User, drive.Path };
    }

    private static string KindOf(DriveType type, PhysicalDisk? disk)
    {
        const int usb = 7;
        const int nvme = 17;
        const int hardDisk = 3;
        const int solidState = 4;

        if (type == DriveType.CDRom)
        {
            return "cd";
        }

        if (type == DriveType.Removable || disk?.Bus == usb)
        {
            return "usb";
        }

        if (disk?.Bus == nvme)
        {
            return "nvme";
        }

        return disk?.Media switch
        {
            hardDisk => "hdd",
            solidState => "ssd",
            _ => "disk",
        };
    }

    private static string HealthOf(PhysicalDisk disk) => disk.Health switch
    {
        1 => "warning",
        2 => "unhealthy",
        _ => "healthy",
    };

    private static Dictionary<char, PhysicalDisk> DisksByLetter()
    {
        const string storage = @"\\.\root\Microsoft\Windows\Storage";
        var found = new Dictionary<char, PhysicalDisk>();
        try
        {
            var disks = new Dictionary<string, PhysicalDisk>();
            WmiRows.Read(storage, "SELECT DeviceId, FriendlyName, MediaType, BusType, HealthStatus FROM MSFT_PhysicalDisk", row =>
            {
                disks[Text(row["DeviceId"])] = new PhysicalDisk
                {
                    Name = Text(row["FriendlyName"]),
                    Media = Number(row["MediaType"]),
                    Bus = Number(row["BusType"]),
                    Health = Number(row["HealthStatus"]),
                };
            });
            WmiRows.Read(storage, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition", row =>
            {
                var letter = (char) Number(row["DriveLetter"]);
                if (char.IsLetter(letter) && disks.TryGetValue(Text(row["DiskNumber"]), out var disk))
                {
                    found[char.ToUpperInvariant(letter)] = disk;
                }
            });
        }
        catch (Exception e) when (Errors.IsNoAnswer(e))
        {
            // older Windows doesn't have these, the drives are listed without their disks
        }

        return found;
    }

    /// <summary>on or off for each drive that can have it</summary>
    internal static Dictionary<string, string> BitLocker()
    {
        const string encryption = @"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption";
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            WmiRows.Read(encryption, "SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume", row =>
            {
                if (Text(row["DriveLetter"]) is { Length: 2 } letter)
                {
                    found[letter] = Number(row["ProtectionStatus"]) == 1 ? "on" : "off";
                }
            });
        }
        catch (Exception e) when (Errors.IsNoAnswer(e))
        {
            // this edition of Windows doesn't have BitLocker
        }

        return found;
    }

    private static List<MappedDrive> MappedDrives()
    {
        var found = new List<MappedDrive>();
        try
        {
            using var users = Hives.Open("HKEY_USERS", isWritable: false)!;
            foreach (var sid in users.GetSubKeyNames().Where(Hives.IsPerson))
            {
                using var network = users.OpenSubKey(sid + @"\Network");
                if (network is not null)
                {
                    AddMapped(found, network, Hives.Who(sid));
                }
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // the ones found so far are listed
        }

        return found;
    }

    private static void AddMapped(List<MappedDrive> found, RegistryKey network, string user)
    {
        foreach (var letter in network.GetSubKeyNames().Where(name => name.Length == 1 && char.IsLetter(name[0])))
        {
            using var drive = network.OpenSubKey(letter);
            if (drive?.GetValue("RemotePath") is string { Length: > 0 } path)
            {
                found.Add(new MappedDrive
                {
                    Letter = letter.ToUpperInvariant() + ":",
                    User = user,
                    Path = path,
                });
            }
        }
    }

    private static string Text(object? value) => Convert.ToString(value, Plain) ?? "";

    private static int Number(object? value)
    {
        try
        {
            return Convert.ToInt32(value, Plain);
        }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
        {
            return 0;
        }
    }
}
