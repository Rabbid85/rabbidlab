using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>Why the client may be uninstalled now, or that it's locked.</summary>
internal enum Unlocked
{
    Locked,
    NoServer,
    ByServer,
    ByCode,
    Offline,
}

/// <summary>Uninstall lock. Locked once joined. Unlocked for an hour by an admin in Devices or by the uninstall code (UninstallCode), or by the offline limit (30 days by default). Written to the registry, where the MSI checks it.</summary>
internal static class Removal
{
    private const string Yes = "yes";

    /// <summary>What the installer checks: set means uninstalling is allowed now.</summary>
    public static bool Allowed => Text("RemovalAllowed") == Yes;

    /// <summary>Until when the server allowed it, when it did.</summary>
    public static DateTime? Until => Parse(Text("RemovalUntil"));

    /// <summary>Until when the uninstall code allowed it, when it was typed.</summary>
    public static DateTime? CodeUntil => Parse(Text("CodeUnlockedUntil"));

    /// <summary>The check the server gave this computer for its uninstall code; null when it hasn't one yet.</summary>
    public static string? CodeCheck => Text("UninstallCode");

    /// <summary>When the code was last typed here, for the server to be told.</summary>
    public static string? CodeUsed => Text("CodeUsed");

    /// <summary>This computer has checked in with a server, so it stays locked whatever becomes of its identity file.</summary>
    public static bool Enrolled => Text("LastContact") is not null;

    public static DateTime? Parse(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at.ToUniversalTime() : (DateTime?) null;

    /// <summary>Called every round with whether the computer is joined and until when the server allows uninstall. Writes what the MSI reads; returns why it is allowed, or locked.</summary>
    public static Unlocked Apply(bool joined, DateTime? until)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.CreateSubKey(Settings.InstalledKey);
        var now = DateTime.UtcNow;
        var why = !joined ? Unlocked.NoServer
            : until > now ? Unlocked.ByServer
            : Parse(key.GetValue("CodeUnlockedUntil") as string) > now ? Unlocked.ByCode
            : key.GetValue("UnlockAfterDays") is int days && days > 0 && Parse(key.GetValue("LastContact") as string) is { } last && now - last > TimeSpan.FromDays(days) ? Unlocked.Offline
            : Unlocked.Locked;
        if (why == Unlocked.Locked)
        {
            key.DeleteValue("RemovalAllowed", throwOnMissingValue: false);
        }
        else
        {
            key.SetValue("RemovalAllowed", Yes, RegistryValueKind.String);
        }
        if (why == Unlocked.ByServer)
        {
            key.SetValue("RemovalUntil", until!.Value.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue("RemovalUntil", throwOnMissingValue: false);
        }
        if (why != Unlocked.ByCode)
        {
            key.DeleteValue("CodeUnlockedUntil", throwOnMissingValue: false);
        }
        return why;
    }

    /// <summary>Check-in answered: store the time, the uninstall-code check value and the offline limit. Writes only what changed.</summary>
    public static void Reached(string? check, int? offlineDays)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.CreateSubKey(Settings.InstalledKey);
        key.SetValue("LastContact", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
        if (!string.IsNullOrEmpty(check) && key.GetValue("UninstallCode") as string != check)
        {
            key.SetValue("UninstallCode", check!, RegistryValueKind.String);
        }
        if (offlineDays is { } days && !(key.GetValue("UnlockAfterDays") is int had && had == days))
        {
            key.SetValue("UnlockAfterDays", Math.Max(0, days), RegistryValueKind.DWord);
        }
    }

    /// <summary>The server can't be reached: the days without it count from now, when nothing says since when.</summary>
    public static void Unreached()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.CreateSubKey(Settings.InstalledKey);
        if (key.GetValue("LastContact") is not string)
        {
            key.SetValue("LastContact", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
        }
    }

    /// <summary>This computer left its server (removed there, or it has none): nothing of the old one is kept.</summary>
    public static void Left()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.CreateSubKey(Settings.InstalledKey);
        foreach (var name in new[] { "LastContact", "UninstallCode", "UnlockAfterDays", "CodeUnlockedUntil", "CodeUsed" })
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    /// <summary>Uninstall code typed by a local admin: if right, uninstall is allowed for an hour and its use is recorded for the server. Returns until when, or null if wrong.</summary>
    public static DateTime? UnlockWith(string typed)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.CreateSubKey(Settings.InstalledKey);
        if (!UninstallCode.Matches(typed, key.GetValue("UninstallCode") as string))
        {
            return null;
        }
        var now = DateTime.UtcNow;
        var until = now.AddHours(1);
        key.SetValue("CodeUnlockedUntil", until.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
        key.SetValue("CodeUsed", now.ToString("o", CultureInfo.InvariantCulture), RegistryValueKind.String);
        key.SetValue("RemovalAllowed", Yes, RegistryValueKind.String);
        return until;
    }

    /// <summary>The client's product code, found by its upgrade code (Package.wxs), whatever its entry in Installed apps is named.</summary>
    public static string? ProductCode()
    {
        var code = new StringBuilder(39);
        return MsiEnumRelatedProducts(UpgradeCode, 0, 0, code) == 0 ? code.ToString() : null;
    }

    private const string UpgradeCode = "{C344F3AC-01E7-4D01-AB7E-C0BB0DF38689}";

    /// <summary>The version Windows Installer has as installed. After a rollback that is not the one running.</summary>
    public static string? ProductVersion()
    {
        var version = new StringBuilder(64);
        var length = version.Capacity;
        return ProductCode() is { } code && MsiGetProductInfo(code, "VersionString", version, ref length) == 0 ? version.ToString() : null;
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiGetProductInfo(string productCode, string property, StringBuilder value, ref int length);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint index, StringBuilder productCode);

    /// <summary>Starts the uninstall: quiet when the server ordered it, with Windows prompts from the window. False if it couldn't start.</summary>
    public static bool Uninstall(bool quiet)
    {
        if (ProductCode() is not { } code)
        {
            return false;
        }
        if (quiet)
        {
            Rollback.Cancel();
        }
        try
        {
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            using var installer = Process.Start(new ProcessStartInfo(Path.Combine(system, "msiexec.exe"), $"/x {code} {(quiet ? "/qn" : "/qb")} /norestart") { UseShellExecute = false, CreateNoWindow = quiet });
            return installer is not null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    private static string? Text(string name) => Read(key => key?.GetValue(name) as string);

    // Anyone on the computer can read these; false, null or 0 when they can't be read.
    private static T Read<T>(Func<RegistryKey?, T> read)
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(Settings.InstalledKey);
            return read(key);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return read(null);
        }
    }
}
