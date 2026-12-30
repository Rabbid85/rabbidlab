using System;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security;
using System.ServiceProcess;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>whether the antivirus and BitLocker are on, null when Windows can't say</summary>
internal static class Protection
{
    private const string WindowsVersion = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(20);

    /// <summary>any antivirus counts. A server only has Defender to ask</summary>
    public static bool? Antivirus()
    {
        if (WindowsValue("InstallationType").StartsWith("Server", StringComparison.OrdinalIgnoreCase))
        {
            return Defender();
        }

        // Windows Security starts late, its list is empty until then
        bool? listed = null;
        if (IsRunning("wscsvc"))
        {
            listed = AnyOn(@"root\SecurityCenter2", "SELECT productState FROM AntiVirusProduct", IsProductOn);
        }

        return listed == true || Defender() == true ? true : listed;
    }

    /// <summary>the Windows drive, null on an edition without BitLocker</summary>
    public static bool? BitLocker()
    {
        var drive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:").TrimEnd('\\');
        if (!Drives.BitLocker().TryGetValue(drive, out var state))
        {
            return null;
        }
        if (state == "on")
        {
            return true;
        }

        var isHome = WindowsValue("EditionID").StartsWith("Core", StringComparison.OrdinalIgnoreCase);
        return isHome ? null : false;
    }

    private static bool? Defender() =>
        IsRunning("WinDefend") ? AnyOn(@"root\Microsoft\Windows\Defender", "SELECT * FROM MSFT_MpComputerStatus", IsDefenderOn) : null;

    // the second digit says it. 1 is on, 0 off, 2 paused and 3 expired
    private static bool IsProductOn(ManagementBaseObject product)
    {
        var state = Convert.ToUInt32(product["productState"], CultureInfo.InvariantCulture);
        return ((state >> 12) & 0xF) == 1;
    }

    // passive means another antivirus is in charge
    private static bool IsDefenderOn(ManagementBaseObject defender)
    {
        if (defender["AntivirusEnabled"] is true && defender["RealTimeProtectionEnabled"] is true)
        {
            return true;
        }

        // old versions don't have it
        foreach (var property in defender.Properties)
        {
            if (property.Name == "AMRunningMode")
            {
                var mode = Convert.ToString(property.Value, CultureInfo.InvariantCulture) ?? "";
                return mode.StartsWith("Passive", StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private static bool? AnyOn(string space, string query, Func<ManagementBaseObject, bool> isOn)
    {
        try
        {
            var options = new System.Management.EnumerationOptions { Timeout = AnswerWithin };
            using var search = new ManagementObjectSearcher(new ManagementScope(space), new ObjectQuery(query), options);
            using var answers = search.Get();
            var anyOn = false;
            foreach (var answer in answers)
            {
                using (answer)
                {
                    anyOn = anyOn || isOn(answer);
                }
            }

            return anyOn;
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or COMException || IsBadValue(e))
        {
            return null;
        }
    }

    private static bool IsBadValue(Exception e) => e is InvalidCastException or FormatException or OverflowException;

    private static bool IsRunning(string service) => Keeper.StateOf(service) == ServiceControllerStatus.Running;

    private static string WindowsValue(string name)
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(WindowsVersion);
            return Convert.ToString(key?.GetValue(name), CultureInfo.InvariantCulture) ?? "";
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return "";
        }
    }
}
