using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Imaging;

/// <summary>A disk in this computer, as the server lists it, by Windows' number for it.</summary>
[DataContract]
internal sealed class DiskInfo
{
    [DataMember(Name = "number")] public int Number { get; set; }
    [DataMember(Name = "name")] public string? Name { get; set; }
    [DataMember(Name = "size")] public long Size { get; set; }
    public int? Bus { get; set; }
}

/// <summary>This computer's disks, and how it starts. Only reads.</summary>
internal static class Disks
{
    /// <summary>Whether this is Windows PE. Nothing is erased in any other Windows.</summary>
    public static bool InPe
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\MiniNT");
            return key is not null;
        }
    }

    public static bool Uefi => GetFirmwareType(out var type) && type == 2;

    /// <summary>Every disk, the ones that may not be erased too.</summary>
    public static List<DiskInfo> All()
    {
        List<DiskInfo> all = new();
        try
        {
            using var search = new ManagementObjectSearcher("SELECT Index, Model, Size FROM Win32_DiskDrive");
            foreach (ManagementObject o in search.Get())
            {
                using (o)
                {
                    if (o["Index"] is { } index && o["Size"] is { } size)
                    {
                        var number = Convert.ToInt32(index);
                        all.Add(new DiskInfo { Number = number, Name = o["Model"]?.ToString().Trim(), Size = Convert.ToInt64(size), Bus = BusOf(number) });
                    }
                }
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException)
        {
            // None are listed, and nothing is installed.
        }
        return all.OrderBy(d => d.Number).ToList();
    }

    /// <summary>The number of the disk a drive is on, or null when it is on none or on several.</summary>
    public static int? Of(char drive)
    {
        var said = Ask($@"\\.\{drive}:", 0x00560000, null); // IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS
        return said is { Length: >= 12 } && BitConverter.ToInt32(said, 0) == 1 ? BitConverter.ToInt32(said, 8) : null;
    }

    // STORAGE_DEVICE_DESCRIPTOR.BusType.
    private static int? BusOf(int disk)
    {
        var said = Ask($@"\\.\PhysicalDrive{disk}", 0x002D1400, new byte[12]); // IOCTL_STORAGE_QUERY_PROPERTY, StorageDeviceProperty
        return said is { Length: >= 32 } ? BitConverter.ToInt32(said, 28) : null;
    }

    private static byte[]? Ask(string device, uint what, byte[]? with)
    {
        using var handle = CreateFile(device, 0, FileShare.ReadWrite, IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero);
        var answer = new byte[1024];
        if (handle.IsInvalid || !DeviceIoControl(handle, what, with, with?.Length ?? 0, answer, answer.Length, out var length, IntPtr.Zero))
        {
            return null;
        }
        Array.Resize(ref answer, length);
        return answer;
    }

    /// <summary>Whether this computer's firmware no longer starts what is signed with Microsoft's 2011 certificate, so its boot files have to be the ones signed with the 2023 one.</summary>
    public static bool Needs2023()
    {
        RtlAdjustPrivilege(22, true, false, out _); // SeSystemEnvironmentPrivilege
        var revoked = new byte[256 * 1024];
        var length = GetFirmwareEnvironmentVariable("dbx", "{d719b2cb-3d3a-4596-a3bc-dad00e67656f}", revoked, revoked.Length);
        return length > 0 && Encoding.ASCII.GetString(revoked, 0, length).Contains("Microsoft Windows Production PCA 2011");
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFirmwareType(out int type);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetFirmwareEnvironmentVariable(string name, string guid, byte[] value, int size);

    [DllImport("ntdll.dll")]
    private static extern int RtlAdjustPrivilege(int privilege, bool enable, bool thread, out bool was);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? with, int withSize, byte[] answer, int answerSize, out int length, IntPtr overlapped);
}
