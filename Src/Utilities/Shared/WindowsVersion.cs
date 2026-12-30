using Microsoft.Win32;

namespace RabbidLab.Shared;

#if NET
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
#endif
public static class WindowsVersion
{
    /// <summary>such as Windows 11 Pro 24H2</summary>
    public static string Name()
    {
        const int firstWindows11 = 22000;
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var windows = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var product = windows?.GetValue("ProductName") as string ?? "Windows";

        // Windows 11 calls itself Windows 10 here, only the build number tells
        if (int.TryParse(windows?.GetValue("CurrentBuildNumber") as string, out var build) && build >= firstWindows11)
        {
            product = product.Replace("Windows 10", "Windows 11");
        }

        return windows?.GetValue("DisplayVersion") is string version ? $"{product} {version}" : product;
    }
}
