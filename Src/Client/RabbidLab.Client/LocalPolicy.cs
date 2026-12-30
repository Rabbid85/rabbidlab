using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace RabbidLab.Client;

/// <summary>the password, lockout, firewall and sign-in settings Windows goes by now</summary>
internal static class LocalPolicy
{
    private const string PolicyFirewall = @"SOFTWARE\Policies\Microsoft\WindowsFirewall\";
    private const string OwnFirewall = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\";
    private const string PolicyRdp = @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";
    private const string OwnRdp = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    private const uint Never = uint.MaxValue;

    public static LocalPolicyReport Read()
    {
        var report = new LocalPolicyReport
        {
            Firewall = Firewall(),
            Rdp = Rdp(),
            Smb1 = Smb1(),
            AuditLogon = AuditLogon(),
        };
        if (MachineKey.Number(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA") is { } uac)
        {
            report.Uac = uac != 0;
        }

        if (Modals<PasswordModals>(0) is { } password)
        {
            report.MinLength = password.MinLength;
            report.MaxAge = password.MaxAge == Never ? 0 : (int) (password.MaxAge / 86400);
            report.History = password.History;
        }

        if (Modals<LockoutModals>(3) is { } lockout)
        {
            report.Lockout = lockout.Threshold;
            report.LockoutMinutes = lockout.Duration == Never ? 0 : (int) (lockout.Duration / 60);
        }

        return report;
    }

    private static T? Modals<T>(int level) where T : struct
    {
        if (NetUserModalsGet(null, level, out var buffer) != 0)
        {
            return null;
        }

        try
        {
            return (T) Marshal.PtrToStructure(buffer, typeof(T));
        }
        finally
        {
            NetApiBufferFree(buffer);
        }
    }

    private static string? Firewall()
    {
        var states = new Dictionary<string, int?>
        {
            // Windows calls its own private profile StandardProfile
            ["Domain"] = FirewallState("DomainProfile", "DomainProfile"),
            ["Private"] = FirewallState("PrivateProfile", "StandardProfile"),
            ["Public"] = FirewallState("PublicProfile", "PublicProfile"),
        };
        var known = states.Count(state => state.Value is not null);
        var on = states.Where(state => state.Value == 1).Select(state => state.Key).ToList();
        if (known == 0)
        {
            return null;
        }

        if (on.Count == 0)
        {
            return "Off";
        }

        return on.Count == known ? "On" : $"On ({string.Join(", ", on)})";
    }

    private static int? FirewallState(string policyProfile, string ownProfile) =>
        MachineKey.Number(PolicyFirewall + policyProfile, "EnableFirewall")
        ?? MachineKey.Number(OwnFirewall + ownProfile, "EnableFirewall");

    private static string? Rdp()
    {
        var denied = MachineKey.Number(PolicyRdp, "fDenyTSConnections") ?? MachineKey.Number(OwnRdp, "fDenyTSConnections");
        if (denied is null)
        {
            return null;
        }

        if (denied == 1)
        {
            return "Off";
        }

        var nla = MachineKey.Number(PolicyRdp, "UserAuthentication")
            ?? MachineKey.Number(OwnRdp + @"\WinStations\RDP-Tcp", "UserAuthentication");
        return nla == 1 ? "On (NLA required)" : "On";
    }

    private static bool? Smb1()
    {
        bool? isOn = null;
        try
        {
            WmiRows.Read(@"root\Microsoft\Windows\SMB", "SELECT EnableSMB1Protocol FROM MSFT_SmbServerConfiguration", row =>
            {
                isOn = row["EnableSMB1Protocol"] as bool?;
            });
        }
        catch (Exception e) when (Errors.IsNoAnswer(e))
        {
            // too old to have the class
        }

        return isOn;
    }

    // the Logon subcategory, by its ID because the name is in the language of Windows
    private static string? AuditLogon()
    {
        try
        {
            const string logon = "/get /subcategory:{0CCE9215-69AE-11D9-BED3-505054503030} /r";
            var auditpol = WindowsTool.Run("auditpol.exe", logon, TimeSpan.FromSeconds(15));
            var line = auditpol.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault();
            if (line?.Split(',') is not { Length: >= 5 } cells)
            {
                return null;
            }

            var setting = cells[4].Trim();
            return setting is "Success and Failure" or "Success" or "Failure" ? setting : "No auditing";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    // USER_MODALS_INFO_0
    [StructLayout(LayoutKind.Sequential)]
    private struct PasswordModals
    {
        public int MinLength;
        public uint MaxAge;
        public uint MinAge;
        public uint ForceLogoff;
        public int History;
    }

    // USER_MODALS_INFO_3
    [StructLayout(LayoutKind.Sequential)]
    private struct LockoutModals
    {
        public uint Duration;
        public uint Window;
        public int Threshold;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetUserModalsGet(string? server, int level, out IntPtr buffer);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);
}
