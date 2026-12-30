using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;

namespace RabbidLab.Client;

/// <summary>while the computer is locked or its network is blocked, administrators can't stop our two services</summary>
internal static class Guard
{
    // what Windows gives every service, and the same where administrators can only look at it and start it
    private const string Usual =
        "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";
    private const string Guarded =
        "D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCLCSWRPLOCRRC;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";

    private const int Connect = 0x0001;
    private const int ReadAndChangePermissions = 0x00020000 | 0x00040000;
    private const int Permissions = 0x4;

    private static readonly string[] Services = { ClientService.Name, GuardService.Name };

    public static void Set(bool locked)
    {
        var descriptor = new RawSecurityDescriptor(locked ? Guarded : Usual);
        var permissions = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(permissions, 0);

        foreach (var name in Services)
        {
            SetPermissions(name, permissions);
        }
    }

    /// <summary>Windows starts them again when they end without being stopped</summary>
    public static void StartAgainWhenEnded()
    {
        foreach (var name in Services)
        {
            try
            {
                const string actions = "reset= 86400 actions= restart/5000/restart/5000/restart/30000";
                WindowsTool.Run("sc.exe", $"failure {name} {actions}", TimeSpan.FromSeconds(10));
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
            {
                // stays as it was
            }
        }
    }

    // --check-in by hand gets no handle, then nothing changes
    private static void SetPermissions(string name, byte[] permissions)
    {
        var manager = OpenSCManager(null, null, Connect);
        if (manager == IntPtr.Zero)
        {
            return;
        }

        var service = OpenService(manager, name, ReadAndChangePermissions);
        if (service != IntPtr.Zero)
        {
            SetServiceObjectSecurity(service, Permissions, permissions);
            CloseServiceHandle(service);
        }

        CloseServiceHandle(manager);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machine, string? database, int access);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string name, int access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetServiceObjectSecurity(IntPtr service, int information, byte[] descriptor);

    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
