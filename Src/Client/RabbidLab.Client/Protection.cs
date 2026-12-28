using System;
using System.Globalization;
using System.IO;
using System.Management;
using System.ServiceProcess;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>Whether this computer's antivirus and its BitLocker are on. Null when Windows can't say. Read-only.</summary>
internal static class Protection
{
    private const string Version = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    /// <summary>Any antivirus, not only Microsoft's. Windows Security keeps the list on a workstation, and a server has only Microsoft Defender to ask.</summary>
    public static bool? Antivirus()
    {
        if (Value("InstallationType").StartsWith("Server", StringComparison.OrdinalIgnoreCase))
        {
            return Defender();
        }
        bool? on = null;
        // Windows Security starts a few minutes after Windows. Until then its list is empty.
        if (Running("wscsvc"))
        {
            on = Ask(@"root\SecurityCenter2", "SELECT productState FROM AntiVirusProduct", false, (was, o) => was || On(Convert.ToUInt32(o["productState"], CultureInfo.InvariantCulture)));
        }
        return on == true ? true : Defender() == true ? true : on;
    }

    /// <summary>Whether a productState of Windows Security says the product is on: 1 is on, 0 off, 2 paused, 3 expired.</summary>
    public static bool On(uint state) => ((state >> 12) & 0xF) == 1;

    /// <summary>BitLocker on the Windows drive. Null on an edition without it.</summary>
    public static bool? BitLocker()
    {
        var drive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:").TrimEnd('\\');
        return !Drives.BitLocker().TryGetValue(drive, out var state) ? null : state == "on" ? true : Value("EditionID").StartsWith("Core", StringComparison.OrdinalIgnoreCase) ? null : false;
    }

    // Passive: another antivirus is in charge.
    private static bool? Defender() => !Running("WinDefend") ? null : Ask(@"root\Microsoft\Windows\Defender", "SELECT * FROM MSFT_MpComputerStatus", false, (was, o) =>
        was || (o["AntivirusEnabled"] is true && o["RealTimeProtectionEnabled"] is true) || Convert.ToString(Of(o, "AMRunningMode"), CultureInfo.InvariantCulture) is { } mode && mode.StartsWith("Passive", StringComparison.OrdinalIgnoreCase));

    private static object? Of(ManagementBaseObject o, string name)
    {
        foreach (var p in o.Properties)
        {
            if (p.Name == name)
            {
                return p.Value;
            }
        }
        return null;
    }

    private static bool? Ask(string space, string query, bool start, Func<bool, ManagementBaseObject, bool> each)
    {
        try
        {
            var found = start;
            using var search = new ManagementObjectSearcher(new ManagementScope(space), new ObjectQuery(query), new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(20) });
            foreach (var o in search.Get())
            {
                using (o)
                {
                    found = each(found, o);
                }
            }
            return found;
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidCastException or FormatException or OverflowException)
        {
            return null;
        }
    }

    private static bool Running(string service)
    {
        try
        {
            using var s = new ServiceController(service);
            return s.Status == ServiceControllerStatus.Running;
        }
        catch (InvalidOperationException)
        {
            return false; // not installed here
        }
    }

    private static string Value(string name)
    {
        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(Version);
            return Convert.ToString(key?.GetValue(name), CultureInfo.InvariantCulture) ?? "";
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return "";
        }
    }
}
