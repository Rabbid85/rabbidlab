using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;

namespace RabbidLab.Client;

/// <summary>
/// Keeps the client's two services from being stopped at the computer while it is locked to its server (Removal) or its
/// network is blocked (NetBlock). Then only Windows itself (SYSTEM, which the installer and the services run as) may
/// stop, pause, reconfigure or delete them; administrators at the computer may still look at them and start them.
/// Unlocked (allowed in Rabbid Lab, the uninstall code, too long without the server, or no server), the permissions are
/// Windows' usual ones again. And whenever a service's process is ended without the service being stopped, Windows
/// starts it again. It stops the ordinary ways (Services, sc stop, net stop, Task Manager); an administrator who takes
/// ownership of a service can still get round it. This was in 1.1.160 and 1.1.161, was taken out in 1.1.162 to be as
/// Datto RMM's agent is, and was asked back with the second service in 1.1.508.
/// </summary>
internal static class Guard
{
    // Windows' usual permissions for a service, and the same with administrators left only reading and starting.
    private const string Usual = "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";
    private const string Guarded = "D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCLCSWRPLOCRRC;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";
    private static readonly string[] Services = { ClientService.Name, GuardService.Name };

    /// <summary>Run by the service each time it works out whether the computer is locked: both services get the permissions for that.</summary>
    public static void Set(bool locked)
    {
        foreach (var name in Services)
        {
            Set(name, locked ? Guarded : Usual);
        }
    }

    private static void Set(string name, string permissions)
    {
        var manager = IntPtr.Zero;
        var service = IntPtr.Zero;
        try
        {
            var descriptor = new RawSecurityDescriptor(permissions);
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            const int connect = 0x0001, readControl = 0x00020000, writeDac = 0x00040000, dacl = 0x4;
            manager = OpenSCManager(null, null, connect);
            service = manager == IntPtr.Zero ? IntPtr.Zero : OpenService(manager, name, readControl | writeDac);
            if (service != IntPtr.Zero)
            {
                SetServiceObjectSecurity(service, dacl, bytes);
            }
        }
        catch (Exception e) when (e is ArgumentException or SystemException)
        {
            // Not the service (--check-in), or Windows refused: tried again at the next round.
        }
        finally
        {
            if (service != IntPtr.Zero)
            {
                CloseServiceHandle(service);
            }
            if (manager != IntPtr.Zero)
            {
                CloseServiceHandle(manager);
            }
        }
    }

    /// <summary>When a service's process ends without the service being stopped, Windows starts it again after five seconds. Set once as the client's service starts, for both.</summary>
    public static void StartAgainWhenEnded()
    {
        foreach (var name in Services)
        {
            try
            {
                var sc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe");
                using var set = Process.Start(new ProcessStartInfo(sc, $"failure {name} reset= 86400 actions= restart/5000/restart/5000/restart/30000") { UseShellExecute = false, CreateNoWindow = true });
                set?.WaitForExit(10000);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                // Left as it was.
            }
        }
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
