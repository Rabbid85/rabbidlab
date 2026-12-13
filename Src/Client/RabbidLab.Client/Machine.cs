using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace RabbidLab.Client;

/// <summary>This computer as the server sees it: its name, its Windows, and who is signed in to it.</summary>
internal static class Machine
{
    public static string Name => Environment.MachineName;

    /// <summary>Whether this computer is a domain controller, as Windows itself is told at setup (its product type).</summary>
    public static bool DomainController
    {
        get
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ProductOptions");
                return string.Equals(key?.GetValue("ProductType") as string, "LanmanNT", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                return false;
            }
        }
    }

    private static bool? laptop;

    /// <summary>Whether this computer is a laptop or a tablet, by the case its maker says it has. Asked once: a case doesn't change while the service runs.</summary>
    public static bool Laptop
    {
        get
        {
            if (laptop is null)
            {
                var found = false;
                try
                {
                    using var searcher = new System.Management.ManagementObjectSearcher("SELECT ChassisTypes FROM Win32_SystemEnclosure");
                    foreach (var o in searcher.Get())
                    {
                        // Portable, laptop, notebook, hand held, sub notebook, tablet, convertible and detachable.
                        found |= o["ChassisTypes"] is ushort[] types && types.Any(t => t is 8 or 9 or 10 or 11 or 14 or 30 or 31 or 32);
                        o.Dispose();
                    }
                }
                catch (Exception e) when (e is System.Management.ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
                {
                    // WMI can't say: it counts as a desktop.
                }
                laptop = found;
            }
            return laptop.Value;
        }
    }

    /// <summary>Such as Windows 11 Pro 24H2 (WindowsVersion, which the server uses for itself too).</summary>
    public static string Os => RabbidLab.Shared.WindowsVersion.Name();

    /// <summary>Who is signed in, at the screen or over Remote Desktop, as DOMAIN\name; null for nobody.</summary>
    public static string? Users()
    {
        var found = new List<string>();
        foreach (var session in Sessions())
        {
            var user = Ask(session, UserName);
            if (!string.IsNullOrEmpty(user))
            {
                var domain = Ask(session, DomainName);
                found.Add(string.IsNullOrEmpty(domain) ? user! : $"{domain}\\{user}");
            }
        }
        return found.Count == 0 ? null : string.Join(", ", found.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Who is signed in to a session, as DOMAIN\name; null for nobody.</summary>
    public static string? UserOf(int session)
    {
        var user = Ask(session, UserName);
        if (string.IsNullOrEmpty(user))
        {
            return null;
        }
        var domain = Ask(session, DomainName);
        return string.IsNullOrEmpty(domain) ? user : $"{domain}\\{user}";
    }

    /// <summary>Session id of a signed-in user (DOMAIN\name), or of the first signed-in user if no name. Null for none.</summary>
    public static int? SessionOf(string? user)
    {
        foreach (var session in Sessions())
        {
            var name = Ask(session, UserName);
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }
            var domain = Ask(session, DomainName);
            var full = string.IsNullOrEmpty(domain) ? name! : $"{domain}\\{name}";
            if (string.IsNullOrWhiteSpace(user) || string.Equals(full, user!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return session;
            }
        }
        return null;
    }

    /// <summary>Active user sessions (console or RDP). Not services.</summary>
    public static List<int> Sessions()
    {
        var sessions = new List<int>();
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var list, out var count))
        {
            return sessions;
        }
        try
        {
            var size = Marshal.SizeOf(typeof(SessionInfo));
            for (var i = 0; i < count; i++)
            {
                var session = (SessionInfo) Marshal.PtrToStructure(IntPtr.Add(list, i * size), typeof(SessionInfo));
                if (session.State == Active && session.Id != 0)
                {
                    sessions.Add(session.Id);
                }
            }
        }
        finally
        {
            WTSFreeMemory(list);
        }
        return sessions;
    }

    private static string? Ask(int session, int what)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, what, out var buffer, out _))
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    private const int Active = 0;
    private const int UserName = 5;
    private const int DomainName = 7;

    [StructLayout(LayoutKind.Sequential)]
    private struct SessionInfo
    {
        public int Id;
        public IntPtr StationName;
        public int State;
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int what, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
