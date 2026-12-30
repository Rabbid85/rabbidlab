using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Imaging;

/// <summary>a disk, by Windows' number for it</summary>
[DataContract]
internal sealed class DiskInfo
{
    [DataMember(Name = "number")]
    public int Number { get; set; }

    [DataMember(Name = "name")]
    public string? Name { get; set; }

    [DataMember(Name = "size")]
    public long Size { get; set; }

    /// <summary>STORAGE_BUS_TYPE, not sent</summary>
    public int? Bus { get; set; }
}

/// <summary>this computer's disks; it only reads</summary>
internal static class Disks
{
    private const uint GetVolumeDiskExtents = 0x00560000;
    private const uint StorageQueryProperty = 0x002D1400;

    /// <summary>every disk, the ones that may not be erased too</summary>
    public static List<DiskInfo> ReadAll()
    {
        List<DiskInfo> disks = [];
        try
        {
            using var search = new ManagementObjectSearcher("SELECT Index, Model, Size FROM Win32_DiskDrive");
            foreach (var row in search.Get().Cast<ManagementObject>())
            {
                using (row)
                {
                    if (row["Index"] is { } index && row["Size"] is { } size)
                    {
                        var number = Convert.ToInt32(index);
                        disks.Add(new DiskInfo
                        {
                            Number = number,
                            Name = row["Model"]?.ToString().Trim(),
                            Size = Convert.ToInt64(size),
                            Bus = ReadBus(number),
                        });
                    }
                }
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            // then none are listed and nothing is installed
        }

        return disks.OrderBy(disk => disk.Number).ToList();
    }

    /// <summary>the disk a drive letter is on, null when it's on none or on several</summary>
    public static int? FindDiskOf(char drive)
    {
        // VOLUME_DISK_EXTENTS: the count, then the first disk's number
        var extents = Query($@"\\.\{drive}:", GetVolumeDiskExtents, null);
        return extents is { Length: >= 12 } && BitConverter.ToInt32(extents, 0) == 1 ? BitConverter.ToInt32(extents, 8) : null;
    }

    private static int? ReadBus(int disk)
    {
        // STORAGE_DEVICE_DESCRIPTOR, BusType is at 28
        var descriptor = Query($@"\\.\PhysicalDrive{disk}", StorageQueryProperty, new byte[12]);
        return descriptor is { Length: >= 32 } ? BitConverter.ToInt32(descriptor, 28) : null;
    }

    private static byte[]? Query(string device, uint code, byte[]? input)
    {
        using var handle = CreateFile(device, 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        var output = new byte[1024];
        if (!DeviceIoControl(handle, code, input, input?.Length ?? 0, output, output.Length, out var length, IntPtr.Zero))
        {
            return null;
        }

        Array.Resize(ref output, length);
        return output;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string name,
        uint access,
        FileShare share,
        IntPtr security,
        FileMode mode,
        uint flags,
        IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint code,
        byte[]? input,
        int inputSize,
        byte[] output,
        int outputSize,
        out int length,
        IntPtr overlapped);
}
