using System;
using System.IO;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>On a computer whose Windows Rabbid Lab just installed: the token of that install, which the imaging tool left in a registry key only SYSTEM and administrators can open. The first join sends it in place of waiting for approval.</summary>
internal static class InstallTicket
{
    private const string Key = Settings.InstalledKey + @"\Install";

    public static string? Read()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(Key);
            return key?.GetValue("Ticket") as string;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }
    }

    /// <summary>Gone once the server answered: it is good for one join.</summary>
    public static void Forget()
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            machine.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Not the service.
        }
    }
}
