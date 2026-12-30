using System.Security;
using Microsoft.Win32;

namespace RabbidLab.Server;

/// <summary>what Setup saved about this install in the registry, nothing off Windows</summary>
internal static class SetupRegistry
{
    public static string KeyPath => @"SOFTWARE\Rabbid\" + Product.Name;

    public static object? Read(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(KeyPath);
            return key?.GetValue(name);
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public static bool IsOn(string name) => Read(name) is 1;
}
