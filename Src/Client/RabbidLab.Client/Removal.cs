using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>why the client may be uninstalled, or that it's locked</summary>
internal enum Unlocked
{
    Locked,
    NoServer,
    ByServer,
    ByCode,
    Offline,
}

/// <summary>the uninstall lock, an admin or the code opens it for an hour and too many days without the server open it too</summary>
internal static class Removal
{
    public const string CouldNotStart = "Could not start the uninstall. Use Settings > Apps > Installed apps instead.";

    private const string AllowedValue = "RemovalAllowed";
    private const string UntilValue = "RemovalUntil";
    private const string CodeValue = "UninstallCode";
    private const string CodeUntilValue = "CodeUnlockedUntil";
    private const string CodeUsedValue = "CodeUsed";
    private const string LastContactValue = "LastContact";
    private const string OfflineDaysValue = "UnlockAfterDays";

    private const string Yes = "yes";
    private const string UpgradeCode = "{C344F3AC-01E7-4D01-AB7E-C0BB0DF38689}";
    private const uint IgnoreThisComputer = 1;
    private const int ProductCodeLength = 39;

    /// <summary>the installer looks at the same value</summary>
    public static bool Allowed => ClientRegistry.Text(AllowedValue) == Yes;

    /// <summary>set when the server allowed it</summary>
    public static DateTime? Until => ClientRegistry.Time(UntilValue);

    /// <summary>set when the code was typed here</summary>
    public static DateTime? CodeUntil => ClientRegistry.Time(CodeUntilValue);

    /// <summary>what the typed code is checked against, the server sends it</summary>
    public static string? CodeCheck => ClientRegistry.Text(CodeValue);

    /// <summary>when the code was last typed here, the server wants to know</summary>
    public static string? CodeUsed => ClientRegistry.Text(CodeUsedValue);

    /// <summary>it has a server, so it stays locked even when its identity file is gone</summary>
    public static bool Enrolled => LastContact is not null;

    /// <summary>when the server last answered</summary>
    public static string? LastContact => ClientRegistry.Text(LastContactValue);

    public static DateTime? Parse(string? text) => ClientRegistry.ParseTime(text);

    /// <summary>every round, until is what the server allows. The installer goes by what this writes</summary>
    public static Unlocked Apply(bool joined, DateTime? until)
    {
        var reason = Unlocked.Locked;
        ClientRegistry.Change(key =>
        {
            reason = ReasonIn(key, joined, until);
            if (reason == Unlocked.Locked)
            {
                key.Remove(AllowedValue);
            }
            else
            {
                key.SetText(AllowedValue, Yes);
            }

            if (reason == Unlocked.ByServer)
            {
                key.SetTime(UntilValue, until!.Value);
            }
            else
            {
                key.Remove(UntilValue);
            }

            if (reason != Unlocked.ByCode)
            {
                key.Remove(CodeUntilValue);
            }
        });
        return reason;
    }

    /// <summary>the server answered a check-in, check is for the uninstall code</summary>
    public static void Reached(string? check, int? offlineDays) => ClientRegistry.Change(key =>
    {
        key.SetTime(LastContactValue, DateTime.UtcNow);
        if (!string.IsNullOrEmpty(check) && key.GetValue(CodeValue) as string != check)
        {
            key.SetText(CodeValue, check!);
        }
        if (offlineDays is not null && key.GetValue(OfflineDaysValue) as int? != offlineDays)
        {
            key.SetValue(OfflineDaysValue, Math.Max(0, offlineDays.Value), RegistryValueKind.DWord);
        }
    });

    /// <summary>no answer. The days without the server start now, if nothing says when it last answered</summary>
    public static void Unreached() => ClientRegistry.Change(key =>
    {
        if (key.GetValue(LastContactValue) is not string)
        {
            key.SetTime(LastContactValue, DateTime.UtcNow);
        }
    });

    /// <summary>it has no server any more, so nothing of the old one stays</summary>
    public static void Left() => ClientRegistry.Change(key =>
        key.Remove(LastContactValue, CodeValue, OfflineDaysValue, CodeUntilValue, CodeUsedValue));

    /// <summary>until when it's open now, or null when the code is wrong. Takes an administrator</summary>
    public static DateTime? UnlockWith(string typed)
    {
        DateTime? until = null;
        ClientRegistry.Change(key =>
        {
            if (!UninstallCode.Matches(typed, key.GetValue(CodeValue) as string))
            {
                return;
            }

            var now = DateTime.UtcNow;
            until = now.AddHours(1);
            key.SetTime(CodeUntilValue, until.Value);
            key.SetTime(CodeUsedValue, now);
            key.SetText(AllowedValue, Yes);
        });
        return until;
    }

    /// <summary>the installed client's, null when it isn't installed</summary>
    public static string? ProductCode()
    {
        var code = new StringBuilder(ProductCodeLength);
        return MsiEnumRelatedProducts(UpgradeCode, 0, 0, code) == 0 ? code.ToString() : null;
    }

    /// <summary>the one in an MSI, every build has its own even for the same version</summary>
    public static string? ProductCode(string msi)
    {
        if (MsiOpenPackageEx(msi, IgnoreThisComputer, out var package) != 0)
        {
            return null;
        }

        try
        {
            var code = new StringBuilder(ProductCodeLength);
            var length = code.Capacity;
            return MsiGetProductProperty(package, "ProductCode", code, ref length) == 0 ? code.ToString() : null;
        }
        finally
        {
            MsiCloseHandle(package);
        }
    }

    /// <summary>quiet when the server ordered it. False when it couldn't start</summary>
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
            WindowsTool.StartInstaller($"/x {code} {(quiet ? "/qn" : "/qb")} /norestart", isHidden: quiet);
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    private static Unlocked ReasonIn(RegistryKey key, bool joined, DateTime? until)
    {
        var now = DateTime.UtcNow;
        if (!joined)
        {
            return Unlocked.NoServer;
        }
        if (until > now)
        {
            return Unlocked.ByServer;
        }
        if (key.GetTime(CodeUntilValue) > now)
        {
            return Unlocked.ByCode;
        }

        var limit = key.GetValue(OfflineDaysValue) as int?;
        var away = now - key.GetTime(LastContactValue);
        return limit > 0 && away?.TotalDays > limit ? Unlocked.Offline : Unlocked.Locked;
    }

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiOpenPackageEx(string path, uint options, out uint package);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiGetProductProperty(uint package, string property, StringBuilder value, ref int length);

    [DllImport("msi.dll")]
    private static extern uint MsiCloseHandle(uint handle);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern uint MsiEnumRelatedProducts(string upgradeCode, uint reserved, uint index, StringBuilder productCode);
}
