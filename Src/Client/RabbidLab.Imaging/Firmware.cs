using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RabbidLab.Imaging;

/// <summary>how this computer was started, and what it starts</summary>
internal static class Firmware
{
    private const int Uefi = 2;
    private const int SystemEnvironmentPrivilege = 22;

    /// <summary>nothing is erased in any other Windows</summary>
    public static bool IsWindowsPe()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\MiniNT");
        return key is not null;
    }

    public static bool IsUefi() => GetFirmwareType(out var type) && type == Uefi;

    /// <summary>it no longer starts what is signed with Microsoft's 2011 certificate, only with the 2023 one</summary>
    public static bool Needs2023BootFiles()
    {
        RtlAdjustPrivilege(SystemEnvironmentPrivilege, true, false, out _);

        // the list of what the firmware refuses
        var revoked = new byte[256 * 1024];
        var length = GetFirmwareEnvironmentVariable("dbx", "{d719b2cb-3d3a-4596-a3bc-dad00e67656f}", revoked, revoked.Length);
        return length > 0 && Encoding.ASCII.GetString(revoked, 0, length).Contains("Microsoft Windows Production PCA 2011");
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFirmwareType(out int type);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetFirmwareEnvironmentVariable(string name, string guid, byte[] value, int size);

    [DllImport("ntdll.dll")]
    private static extern int RtlAdjustPrivilege(int privilege, bool enable, bool thread, out bool wasEnabled);
}
