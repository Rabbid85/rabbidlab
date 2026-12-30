using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>the programs in Installed apps, for everyone and for each person signed in</summary>
internal static class InstalledPrograms
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static List<ProgramReport> Read()
    {
        var found = new Dictionary<string, ProgramReport>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var programs = machine.OpenSubKey(UninstallKey);
                Read(programs, found);
            }

            using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
            foreach (var sid in users.GetSubKeyNames().Where(Hives.IsPerson))
            {
                using var programs = users.OpenSubKey($@"{sid}\{UninstallKey}");
                Read(programs, found);
            }
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // the ones before it are still good
        }

        return found.Values.OrderBy(program => program.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static void Read(RegistryKey? programs, Dictionary<string, ProgramReport> found)
    {
        foreach (var name in programs?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            try
            {
                using var key = programs!.OpenSubKey(name);
                if (key is not null && Report(key) is { } program)
                {
                    found[$"{program.Name}\n{program.Version}"] = program;
                }
            }
            catch (Exception e) when (Errors.IsNoAccess(e))
            {
                // only that one is missing
            }
        }
    }

    // null for a part of Windows or another program, and for updates
    private static ProgramReport? Report(RegistryKey key)
    {
        if (key.GetValue("DisplayName") is not string name || name.Trim().Length == 0)
        {
            return null;
        }

        if (key.GetValue("SystemComponent") is 1 || key.GetValue("ParentKeyName") is string)
        {
            return null;
        }

        if (key.GetValue("ReleaseType") is string release && release.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return null;
        }

        return new ProgramReport
        {
            Name = name.Trim(),
            Version = key.GetValue("DisplayVersion") as string,
            Publisher = key.GetValue("Publisher") as string,
            Installed = Inventory.Day(key.GetValue("InstallDate") as string),
        };
    }
}
