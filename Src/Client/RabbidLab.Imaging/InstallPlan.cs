using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;

namespace RabbidLab.Imaging;

/// <summary>What installing an image writes and checks, without doing any of it: which disk may be erased, how it is laid out, and what the new Windows is told. The server's tests check it too.</summary>
internal static class InstallPlan
{
    // Windows' bus types (STORAGE_BUS_TYPE) for disks inside a computer: SCSI, ATA, RAID, SAS, SATA, eMMC, virtual machines' disks, NVMe, storage class memory, UFS.
    private static readonly int[] Inside = { 1, 3, 8, 10, 11, 13, 14, 17, 18, 19 };

    /// <summary>A virtual disk in a file, which only a test may erase.</summary>
    public const int InAFile = 15;

    /// <summary>Whether Windows may go on a disk with this bus type. Never on USB, SD cards, iSCSI, Fibre Channel or a kind that is not known.</summary>
    public static bool May(int bus) => Inside.Contains(bus);

    /// <summary>Why the disk that was approved cannot be erased, or null when it is the same one still. A size of null is not checked: the disk the old Windows is on.</summary>
    public static string? Problem(int number, long? size, long room, int? foundBus, long foundSize) =>
        foundBus is not { } bus ? $"Disk {number} is no longer in this computer."
        : !May(bus) ? $"Disk {number} is not a disk inside this computer."
        : size is { } approved && approved != foundSize ? $"Disk {number} is not the disk that was approved: its size is different."
        : foundSize < room ? $"Disk {number} has {foundSize / 1073741824} GB, and the image needs {room / 1073741824} GB." : null;

    /// <summary>Drive letters for the three partitions, as Microsoft's own scripts name them, or the next free ones.</summary>
    public static (char System, char Windows, char Recovery) Letters(IEnumerable<char> taken)
    {
        var free = "SWRTUVYZQPONMLKJIHGFED".Where(c => !taken.Select(char.ToUpperInvariant).Contains(c)).Take(3).ToArray();
        return (free[0], free[1], free[2]);
    }

    /// <summary>DiskPart's script for the whole disk, laid out as Microsoft documents it: the boot partition, Windows, and the recovery environment behind it.</summary>
    public static string DiskPart(int disk, bool uefi, (char System, char Windows, char Recovery) at) => string.Join("\r\n", uefi
        ? new[]
        {
            $"select disk {disk}", "clean", "convert gpt",
            "create partition efi size=260", "format quick fs=fat32 label=\"System\"", $"assign letter={at.System}",
            "create partition msr size=16",
            "create partition primary", "shrink minimum=1024", "format quick fs=ntfs label=\"Windows\"", $"assign letter={at.Windows}",
            "create partition primary", "format quick fs=ntfs label=\"Recovery\"", $"assign letter={at.Recovery}", "set id=\"de94bba4-06d1-4d40-a16a-bfd50179d6ac\"", "gpt attributes=0x8000000000000001",
            "exit", "",
        }
        : new[]
        {
            $"select disk {disk}", "clean",
            "create partition primary size=100", "format quick fs=ntfs label=\"System\"", $"assign letter={at.System}", "active",
            "create partition primary", "shrink minimum=1024", "format quick fs=ntfs label=\"Windows\"", $"assign letter={at.Windows}",
            "create partition primary", "format quick fs=ntfs label=\"Recovery\"", $"assign letter={at.Recovery}", "set id=27",
            "exit", "",
        });

    /// <summary>The answer file for the new Windows' first start: its name. Everything else it asks, as a new computer does.</summary>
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
