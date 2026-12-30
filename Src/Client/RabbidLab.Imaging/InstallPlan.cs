using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;

namespace RabbidLab.Imaging;

/// <summary>which disk may be erased, how it's laid out and what the new Windows is told; it does none of it</summary>
internal static class InstallPlan
{
    /// <summary>the bus type of a virtual disk in a file, which only a test may erase</summary>
    public const int FileDisk = 15;

    private const long Gigabyte = 1024 * 1024 * 1024;

    // STORAGE_BUS_TYPE
    private static readonly int[] InsideComputer =
    [
        1, // SCSI
        3, // ATA
        8, // RAID
        10, // SAS
        11, // SATA
        13, // eMMC
        14, // a virtual machine's disk
        17, // NVMe
        18, // storage class memory
        19, // UFS
    ];

    /// <summary>never USB, SD cards, iSCSI, Fibre Channel or a kind nobody knows</summary>
    public static bool IsInsideComputer(int bus) => InsideComputer.Contains(bus);

    /// <summary>why the approved disk can't be erased, or null; without a size it's the disk the old Windows is on</summary>
    public static string? Problem(int number, long? approvedSize, long room, int? bus, long size)
    {
        if (bus is null)
        {
            return $"Disk {number} is no longer in this computer.";
        }

        if (!IsInsideComputer(bus.Value))
        {
            return $"Disk {number} is not a disk inside this computer.";
        }

        if (approvedSize is not null && approvedSize != size)
        {
            return $"Disk {number} is not the disk that was approved: its size is different.";
        }

        return size < room ? $"Disk {number} has {size / Gigabyte} GB, and the image needs {room / Gigabyte} GB." : null;
    }

    /// <summary>S, W and R as in Microsoft's own scripts, or the next free ones</summary>
    public static (char System, char Windows, char Recovery) Letters(IEnumerable<char> taken)
    {
        var used = taken.Select(char.ToUpperInvariant).ToList();
        var free = "SWRTUVYZQPONMLKJIHGFED".Where(letter => !used.Contains(letter)).Take(3).ToArray();
        if (free.Length < 3)
        {
            throw new InvalidOperationException("Three free drive letters are needed. Disconnect some drives and try again.");
        }

        return (free[0], free[1], free[2]);
    }

    /// <summary>DiskPart's script for the whole disk, laid out as Microsoft documents it</summary>
    public static string DiskPart(int disk, bool isUefi, (char System, char Windows, char Recovery) letters)
    {
        string[] uefi =
        [
            $"select disk {disk}",
            "clean",
            "convert gpt",
            "create partition efi size=260",
            "format quick fs=fat32 label=\"System\"",
            $"assign letter={letters.System}",
            "create partition msr size=16",
            "create partition primary",
            "shrink minimum=1024",
            "format quick fs=ntfs label=\"Windows\"",
            $"assign letter={letters.Windows}",
            "create partition primary",
            "format quick fs=ntfs label=\"Recovery\"",
            $"assign letter={letters.Recovery}",
            "set id=\"de94bba4-06d1-4d40-a16a-bfd50179d6ac\"",
            "gpt attributes=0x8000000000000001",
            "exit",
            "",
        ];
        string[] bios =
        [
            $"select disk {disk}",
            "clean",
            "create partition primary size=100",
            "format quick fs=ntfs label=\"System\"",
            $"assign letter={letters.System}",
            "active",
            "create partition primary",
            "shrink minimum=1024",
            "format quick fs=ntfs label=\"Windows\"",
            $"assign letter={letters.Windows}",
            "create partition primary",
            "format quick fs=ntfs label=\"Recovery\"",
            $"assign letter={letters.Recovery}",
            "set id=27",
            "exit",
            "",
        ];
        return string.Join("\r\n", isUefi ? uefi : bios);
    }

    /// <summary>the answer file: only the name, Windows asks the rest as on a new computer</summary>
    public static string Unattend(string computer) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <unattend xmlns="urn:schemas-microsoft-com:unattend">
          <settings pass="specialize">
            <component name="Microsoft-Windows-Shell-Setup" processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS">
              <ComputerName>{SecurityElement.Escape(computer)}</ComputerName>
            </component>
          </settings>
        </unattend>
        """;
}
