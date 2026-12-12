using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;

namespace RabbidLab.Client;

/// <summary>Stops local admins from stopping the client's two services while the computer is locked (Removal) or network-blocked (NetBlock): only SYSTEM can stop or change them. Unlocking restores the default permissions.</summary>
internal static class Guard
{
    // Windows' usual permissions for a service, and the same with administrators left only reading and starting.
    private const string Usual = "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";
    private const string Guarded = "D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCLCSWRPLOCRRC;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";
    private static readonly string[] Services = { ClientService.Name, GuardService.Name };

    /// <summary>Called each time the service works out the lock state: sets both services' permissions to match.</summary>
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

    /// <summary>Service recovery: restart after 5 seconds if the process dies without a stop. Set once at start, for both services.</summary>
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
