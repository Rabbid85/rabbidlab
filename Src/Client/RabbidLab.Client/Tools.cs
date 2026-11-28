using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>
/// The live tools in Devices, as SYSTEM: this computer's processes and services as they are now, ending a process, and
/// starting, stopping or restarting a service. Each is asked for down the client's open request and answered at once;
/// nothing here listens. What would stop Windows, or this client, is refused.
/// </summary>
internal static class Tools
{
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    // Ending one of these stops Windows.
    private static readonly string[] Vital = { "system", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "memory compression", "secure system" };

    // Processor use is the processor time since the last look, so the last look is kept.
    private static readonly object gate = new();
    private static Dictionary<int, TimeSpan> lastUsed = new();
    private static DateTime lastAt;
    private static readonly Dictionary<string, string> owners = new(); // by SID

    public static bool Is(AccountOrder order) =>
        order.Action is AccountOrder.Processes or AccountOrder.EndProcess or AccountOrder.Services or AccountOrder.ServiceDo;

    public static AccountAnswer Do(AccountOrder order)
    {
        try
        {
            return order.Action switch
            {
                AccountOrder.Processes => Processes(),
                AccountOrder.EndProcess => End(order),
                AccountOrder.Services => Services(),
                _ => Service(order),
            };
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} returned an error: {(e.InnerException ?? e).Message.Trim().TrimEnd('.')}.");
        }
    }

    // --- Processes ---------------------------------------------------------------------------------------------------

    /// <summary>Every process: its name, PID, who it runs as, its share of the processors since the last look, its memory and its path.</summary>
    private static AccountAnswer Processes()
    {
        lock (gate)
        {
            // Nothing recent to measure from: one look now, and half a second for the numbers to mean something.
            if (DateTime.UtcNow - lastAt > TimeSpan.FromSeconds(30))
            {
                (lastUsed, lastAt) = (Look(null), DateTime.UtcNow);
                Thread.Sleep(500);
            }
            var rows = new List<List<string>>();
            var now = DateTime.UtcNow;
            var used = Look(rows, lastUsed, Math.Max(0.1, (now - lastAt).TotalSeconds));
            (lastUsed, lastAt) = (used, now);
            return new AccountAnswer { Ok = true, Columns = new List<string> { "name", "pid", "user", "cpu", "memory", "path" }, Rows = rows };
        }
    }

    // The processor time each process has used so far; with rows, also a row for each.
    private static Dictionary<int, TimeSpan> Look(List<List<string>>? rows, Dictionary<int, TimeSpan>? before = null, double seconds = 1)
    {
        var used = new Dictionary<int, TimeSpan>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id == 0)
                {
                    continue; // System Idle Process
                }
                TimeSpan? time = null;
                long memory = 0;
                try
                {
                    time = p.TotalProcessorTime;
                    memory = p.WorkingSet64;
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Gone since it was listed, or one Windows keeps even from SYSTEM.
                }
                if (time is { } t)
                {
                    used[p.Id] = t;
                }
                if (rows is null)
                {
                    continue;
                }
                var share = time is { } now && before is not null && before.TryGetValue(p.Id, out var was) && now >= was
                    ? Math.Min(100, (now - was).TotalSeconds / seconds / Environment.ProcessorCount * 100) : 0;
                var path = Where(p.Id);
                rows.Add(new List<string> { path is null ? Image(p) : Path.GetFileName(path), p.Id.ToString(Plain), Owner(p.Id) ?? "", share.ToString("0.0", Plain), memory.ToString(Plain), path ?? "" });
            }
        }
        return used;
    }

    private static string Image(Process p)
    {
        try
        {
            return p.Id == 4 ? "System" : p.ProcessName + ".exe";
        }
        catch (InvalidOperationException)
        {
            return "";
        }
    }

    /// <summary>Ends one process, when the PID is still the program that was asked about.</summary>
    private static AccountAnswer End(AccountOrder order)
    {
        if (!int.TryParse(order.Name, NumberStyles.None, Plain, out var pid) || pid <= 4)
        {
            return AccountAnswer.Failed(order.Id, "That process cannot be ended.");
        }
        Process p;
        try
        {
            p = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            return AccountAnswer.Failed(order.Id, $"The process is no longer running on {Machine.Name}.");
        }
        using (p)
        {
            var name = Where(pid) is { } path ? Path.GetFileName(path) : Image(p);
            // Windows gives a PID to another program once one ends: only what was asked about is ended.
            if (!string.Equals(name, order.Query, StringComparison.OrdinalIgnoreCase))
            {
                return AccountAnswer.Failed(order.Id, $"Process {pid} on {Machine.Name} is now {name}, not {order.Query}. Nothing was ended.");
            }
            using var me = Process.GetCurrentProcess();
            if (pid == me.Id)
            {
                return AccountAnswer.Failed(order.Id, "The client cannot end itself.");
            }
            if (Vital.Contains(Path.GetFileNameWithoutExtension(name).ToLowerInvariant()))
            {
                return AccountAnswer.Failed(order.Id, $"Ending {name} would stop Windows on {Machine.Name}.");
            }
            p.Kill();
            p.WaitForExit(5000);
            return new AccountAnswer { Ok = true, Detail = name };
        }
    }

    // Who a process runs as: SYSTEM, AMW\megan. Null when Windows won't say.
    private static string? Owner(int pid)
    {
        const int queryLimited = 0x1000;
        const int tokenQuery = 0x8;
        var process = OpenProcess(queryLimited, false, pid);
        if (process == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            if (!OpenProcessToken(process, tokenQuery, out var token))
            {
                return null;
            }
            try
            {
                using var who = new WindowsIdentity(token);
                if (who.User?.Value is not { } sid)
                {
                    return null;
                }
                if (!owners.TryGetValue(sid, out var name))
                {
                    try
                    {
                        name = who.Name;
                    }
                    catch (Exception e) when (e is IdentityNotMappedException or SystemException)
                    {
                        name = sid; // an account that's gone, or a domain that can't be asked now
                    }
                    owners[sid] = name = name.StartsWith(@"NT AUTHORITY\", StringComparison.OrdinalIgnoreCase) ? name.Substring(13) : name;
                }
                return name;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        catch (Exception e) when (e is ArgumentException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static string? Where(int pid)
    {
        const int queryLimited = 0x1000;
        var process = OpenProcess(queryLimited, false, pid);
        if (process == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            var path = new StringBuilder(1024);
            var size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    // --- Services ----------------------------------------------------------------------------------------------------

    /// <summary>Every service: its display name, its name, its status, how it starts, and whether it takes a stop.</summary>
    private static AccountAnswer Services()
    {
        var rows = new List<List<string>>();
        foreach (var s in ServiceController.GetServices())
        {
            using (s)
            {
                try
                {
                    var status = s.Status;
                    rows.Add(new List<string> { s.DisplayName, s.ServiceName, status.ToString(), Starts(s), status == ServiceControllerStatus.Running && s.CanStop ? "1" : "0" });
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                    // Removed since it was listed.
                }
            }
        }
        return new AccountAnswer { Ok = true, Columns = new List<string> { "display", "name", "status", "start", "canStop" }, Rows = rows };
    }

    private static string Starts(ServiceController s)
    {
        try
        {
            return s.StartType switch
            {
                ServiceStartMode.Automatic => Delayed(s.ServiceName) ? "Automatic (delayed)" : "Automatic",
                ServiceStartMode.Manual => "Manual",
                ServiceStartMode.Disabled => "Disabled",
                var other => other.ToString(),
            };
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            return "";
        }
    }

    private static bool Delayed(string service)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{service}");
            return key?.GetValue("DelayedAutostart") is int on && on == 1;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>Starts, stops or restarts one service. What depends on it stops first, and for a restart starts again after it.</summary>
    private static AccountAnswer Service(AccountOrder order)
    {
        var what = order.Query;
        if (what is not ("start" or "stop" or "restart"))
        {
            return AccountAnswer.Failed(order.Id, "Select Start, Stop or Restart.");
        }
        var s = ServiceController.GetServices().FirstOrDefault(x => string.Equals(x.ServiceName, order.Name, StringComparison.OrdinalIgnoreCase));
        if (s is null)
        {
            return AccountAnswer.Failed(order.Id, $"The service {order.Name} was not found on {Machine.Name}.");
        }
        using (s)
        {
            if (what != "start" && string.Equals(s.ServiceName, ClientService.Name, StringComparison.OrdinalIgnoreCase))
            {
                return AccountAnswer.Failed(order.Id, "The client cannot stop or restart its own service. Restart the computer, or update the client from Actions.");
            }
            var doing = "stop";
            try
            {
                var again = new List<ServiceController>();
                if (what != "start" && s.Status != ServiceControllerStatus.Stopped)
                {
                    if (!s.CanStop)
                    {
                        return AccountAnswer.Failed(order.Id, $"{s.DisplayName} does not accept a stop request.");
                    }
                    foreach (var d in s.DependentServices.Where(d => d.Status != ServiceControllerStatus.Stopped))
                    {
                        if (what == "restart")
                        {
                            again.Add(d);
                        }
                        d.Stop();
                        d.WaitForStatus(ServiceControllerStatus.Stopped, Wait);
                    }
                    s.Stop();
                    s.WaitForStatus(ServiceControllerStatus.Stopped, Wait);
                }
                if (what != "stop")
                {
                    doing = "start";
                    foreach (var x in new[] { s }.Concat(again))
                    {
                        x.Refresh();
                        if (x.Status == ServiceControllerStatus.Stopped)
                        {
                            x.Start();
                            x.WaitForStatus(ServiceControllerStatus.Running, Wait);
                        }
                    }
                }
            }
            catch (System.ServiceProcess.TimeoutException)
            {
                return AccountAnswer.Failed(order.Id, $"{s.DisplayName} did not {doing} within {Wait.TotalSeconds:0} seconds on {Machine.Name}. It may still be {(doing == "stop" ? "stopping" : "starting")}.");
            }
            s.Refresh();
            return new AccountAnswer { Ok = true, State = s.Status.ToString(), Detail = s.DisplayName };
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int id);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
