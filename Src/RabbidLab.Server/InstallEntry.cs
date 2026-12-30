using System.Runtime.Versioning;
using System.Security;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Win32;

namespace RabbidLab.Server;

/// <summary>what Installed apps calls this server and the client, Contoso Server (Rabbid Lab) and Contoso Client</summary>
public static class InstallEntry
{
    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

    private static string EntryKey => Uninstall + Product.Name.Replace(" ", "", StringComparison.Ordinal);

    public static string Server(string? name) => string.IsNullOrEmpty(name) ? $"{Product.Name} Server" : $"{name} Server ({Product.Name})";

    /// <summary>null keeps the name Windows Installer gave it</summary>
    public static string? Client(string? name) => string.IsNullOrEmpty(name) ? null : $"{name} Client";

    /// <summary>at start, the name Setup was given goes into the settings once</summary>
    public static void Start(SettingsStore settings)
    {
        if (!IsInstalled())
        {
            return;
        }

        try
        {
            TakeNameFromSetup(settings);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
        {
            // tried again at the next start
        }

        Keep(settings.Current.ClientName);
    }

    /// <summary>only renames an entry Setup made</summary>
    public static void Keep(string? name)
    {
        if (!IsInstalled())
        {
            return;
        }

        try
        {
            using var entry = Registry.LocalMachine.OpenSubKey(EntryKey, writable: true);
            if (entry is not null && entry.GetValue("DisplayName") as string != Server(name))
            {
                entry.SetValue("DisplayName", Server(name));
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
        {
            // stays as it is until the next change or start
        }
    }

    [SupportedOSPlatform("windows")]
    private static void TakeNameFromSetup(SettingsStore settings)
    {
        using var setup = Registry.LocalMachine.OpenSubKey(SetupRegistry.KeyPath, writable: true);
        if (setup?.GetValue("InstallName") is not string given)
        {
            return;
        }

        var name = given.Trim();
        if (name.Length is > 0 and <= Brand.NameLength && !name.Any(char.IsControl))
        {
            settings.Change(s => s.ClientName ??= name);
        }

        setup.DeleteValue("InstallName", throwOnMissingValue: false);
    }

    [SupportedOSPlatformGuard("windows")]
    private static bool IsInstalled() => OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService();
}
