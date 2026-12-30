using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>this computer and who is signed in to it</summary>
internal static class Machine
{
    private const int Active = 0;
    private const int UserName = 5;
    private const int DomainName = 7;

    // portable, laptop, notebook, hand held, sub notebook, tablet, convertible and detachable
    private static readonly ushort[] LaptopCases = { 8, 9, 10, 11, 14, 30, 31, 32 };

    private static bool? isLaptop;

    public static string Name => Environment.MachineName;

    /// <summary>such as Windows 11 Pro 24H2</summary>
    public static string Os => WindowsVersion.Name();

    public static bool DomainController
    {
        get
        {
            try
            {
                using var options = MachineKey.Open(@"SYSTEM\CurrentControlSet\Control\ProductOptions");
                return string.Equals(options?.GetValue("ProductType") as string, "LanmanNT", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (Errors.IsNoAccess(e))
            {
                return false;
            }
        }
    }

    /// <summary>if it's a laptop or a tablet, by its case. A desktop when Windows can't say</summary>
    public static bool Laptop => isLaptop ??= HasLaptopCase();

    private static bool HasLaptopCase()
    {
        var found = false;
        try
        {
            WmiRows.Read(@"root\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure", row =>
            {
                found |= row["ChassisTypes"] is ushort[] types && types.Any(LaptopCases.Contains);
            });
        }
        catch (Exception e) when (Errors.IsNoAnswer(e))
        {
            // a desktop, then
        }

        return found;
    }

    /// <summary>everyone signed in, at the screen or over Remote Desktop, as DOMAIN\name. Null for nobody</summary>
    public static string? Users()
    {
        var users = Sessions()
            .Select(UserOf)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return users.Count == 0 ? null : string.Join(", ", users);
    }

    /// <summary>who is signed in to a session, as DOMAIN\name</summary>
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

    /// <summary>the session of a DOMAIN\name, or of whoever is signed in first when there's no name</summary>
    public static int? SessionOf(string? user)
    {
        foreach (var session in Sessions())
        {
            if (UserOf(session) is not { } name)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(user) || string.Equals(name, user!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return session;
            }
        }

        return null;
    }

    /// <summary>sessions somebody is working in now, never the services' own</summary>
    public static List<int> Sessions()
    {
        var sessions = new List<int>();
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var buffer, out var count))
        {
            return sessions;
        }

        try
        {
            var size = Marshal.SizeOf(typeof(SessionInfo));
            for (var i = 0; i < count; i++)
            {
                var session = (SessionInfo) Marshal.PtrToStructure(IntPtr.Add(buffer, i * size), typeof(SessionInfo));
                if (session.State == Active && session.Id != 0)
                {
                    sessions.Add(session.Id);
                }
            }
        }
        finally
        {
            WTSFreeMemory(buffer);
        }

        return sessions;
    }

    private static string? Ask(int session, int question)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, question, out var buffer, out _))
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
