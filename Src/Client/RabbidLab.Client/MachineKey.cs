using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>HKEY_LOCAL_MACHINE, always the 64-bit side</summary>
internal static class MachineKey
{
    /// <summary>null when there's no such key</summary>
    public static RegistryKey? Open(string path, bool isWritable = false)
    {
        using var machine = Root();
        return machine.OpenSubKey(path, isWritable);
    }

    /// <summary>opens it for writing, and makes it when it isn't there</summary>
    public static RegistryKey Create(string path)
    {
        using var machine = Root();
        return machine.CreateSubKey(path);
    }

    /// <summary>gone with everything under it, fine when it wasn't there</summary>
    public static void Delete(string path)
    {
        using var machine = Root();
        machine.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
    }

    /// <summary>null when it isn't set, or isn't a DWORD</summary>
    public static int? Number(string path, string name)
    {
        using var key = Open(path);
        return key?.GetValue(name) as int?;
    }

    public static RegistryKey Root() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
}
