using System;
using System.Globalization;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>what the client keeps about itself in the registry. Everybody can read it, the installer does too</summary>
internal static class ClientRegistry
{
    /// <summary>null when it isn't there</summary>
    public static string? Text(string name)
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(Settings.InstalledKey);
            return key?.GetValue(name) as string;
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public static DateTime? Time(string name) => ParseTime(Text(name));

    /// <summary>throws for anyone who isn't an administrator</summary>
    public static void Change(Action<RegistryKey> change)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.CreateSubKey(Settings.InstalledKey);
        change(key);
    }

    public static void SetText(this RegistryKey key, string name, string text) => key.SetValue(name, text, RegistryValueKind.String);

    public static void SetTime(this RegistryKey key, string name, DateTime utc) => key.SetText(name, FormatTime(utc));

    public static DateTime? GetTime(this RegistryKey key, string name) => ParseTime(key.GetValue(name) as string);

    public static void Remove(this RegistryKey key, params string[] names)
    {
        foreach (var name in names)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    public static string FormatTime(DateTime utc) => utc.ToString("o", CultureInfo.InvariantCulture);

    public static DateTime? ParseTime(string? text)
    {
        var isTime = DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time);
        return isTime ? time.ToUniversalTime() : null;
    }
}
