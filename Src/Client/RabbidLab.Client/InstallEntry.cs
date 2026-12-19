using System;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>The client's entry in Installed apps. Windows Installer names it Rabbid Lab Client; a lab with a name for people's computers has it say that, such as Contoso Client.</summary>
internal static class InstallEntry
{
    private const string Own = "Rabbid Lab Client";

    /// <summary>Names the entry at each check-in, since an update or a repair puts Windows Installer's name back. Null: Rabbid Lab Client.</summary>
    public static void Name(string? shown)
    {
        var want = shown ?? Own;
        try
        {
            if (Removal.ProductCode() is not { } code)
            {
                return;
            }
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var entry = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + code, writable: true);
            if (entry is not null && entry.GetValue("DisplayName") as string != want)
            {
                entry.SetValue("DisplayName", want);
            }
        }
        catch (Exception)
        {
            // Only a name: nothing here may stop a check-in. The next check-in tries again.
        }
    }
}
