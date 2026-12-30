using System;

namespace RabbidLab.Client;

/// <summary>the client's name in Installed apps, a lab can have it say Contoso Client</summary>
internal static class InstallEntry
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

    /// <summary>set at every check-in, an update or a repair puts Windows Installer's name back</summary>
    public static void Name(string? labName)
    {
        var name = labName ?? "Rabbid Lab Client";
        try
        {
            if (Removal.ProductCode() is not { } code)
            {
                return;
            }

            using var entry = MachineKey.Open(UninstallKey + code, isWritable: true);
            if (entry is not null && entry.GetValue("DisplayName") as string != name)
            {
                entry.SetValue("DisplayName", name);
            }
        }
        catch (Exception)
        {
            // it's only a name, nothing here may stop a check-in
        }
    }
}
