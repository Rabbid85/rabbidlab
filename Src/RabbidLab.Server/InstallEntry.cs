using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Win32;

namespace RabbidLab.Server;

/// <summary>The names in Windows' Installed apps: this server's entry, which Setup makes, and the client's on every computer, which the client keeps.</summary>
public static class InstallEntry
{
    // Setup's keys: HKLM\SOFTWARE\Rabbid\<product> and the uninstall entry named for the service (RabbidLab, RabbidLabDev).
    private static string SavedKey => @"SOFTWARE\Rabbid\" + Product.Name;
    private static string EntryKey => @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + Product.Name.Replace(" ", "", StringComparison.Ordinal);

    /// <summary>This server's entry: "Contoso Server (Rabbid Lab)" with a name on people's computers, else "Rabbid Lab Server".</summary>
    public static string Server(string? name) => name is { Length: > 0 } n ? $"{n} Server ({Product.Name})" : $"{Product.Name} Server";

    /// <summary>The client's entry on every computer: "Contoso Client", or null to keep Windows Installer's own, Rabbid Lab Client.</summary>
    public static string? Client(string? name) => name is { Length: > 0 } n ? $"{n} Client" : null;

    /// <summary>At start: takes the name Setup was given into the settings, once, and names this server's entry.</summary>
    public static void Start(SettingsStore settings)
    {
        if (!Installed())
        {
            return;
        }
        try
        {
            using var saved = Registry.LocalMachine.OpenSubKey(SavedKey, writable: true);
            if (saved?.GetValue("InstallName") is string given)
            {
                if (given.Trim() is { Length: > 0 and <= Brand.NameLength } name && !name.Any(char.IsControl))
                {
                    settings.Change(s => s.ClientName ??= name);
                }
                saved.DeleteValue("InstallName", throwOnMissingValue: false);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Read again at the next start.
        }
        Keep(settings.Current.ClientName);
    }

    /// <summary>Names this server's entry for the name on people's computers. Only in the installed service, and only when Setup made the entry.</summary>
    public static void Keep(string? name)
    {
        if (!Installed())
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
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Left as it is until the next change or start.
        }
    }

    private static bool Installed() => OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService();
}
