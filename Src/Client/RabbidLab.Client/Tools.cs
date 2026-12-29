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

/// <summary>Live tools in Devices, as SYSTEM: processes and services, end a process, start, stop or restart a service, one PowerShell command at a time. Each comes down the open orders request and is answered at once. Refuses to end what Windows or this client needs.</summary>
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
        order.Action is AccountOrder.Processes or AccountOrder.EndProcess or AccountOrder.Services or AccountOrder.ServiceDo or AccountOrder.Shell;

    public static AccountAnswer Do(AccountOrder order)
    {
        try
        {
            return order.Action switch
            {
                AccountOrder.Processes => Processes(),
                AccountOrder.EndProcess => End(order),
                AccountOrder.Services => Services(),
                AccountOrder.Shell => Shell(order),
                _ => Service(order),
            };
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return AccountAnswer.Failed(order.Id, $"Windows on {Machine.Name} returned an error: {(e.InnerException ?? e).Message.Trim().TrimEnd('.')}.");
        }
    }

    // --- Processes ---

    /// <summary>All processes: name, PID, owner, CPU share since the last look, memory, path.</summary>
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
            return NotRunning(order);
        }
        using (p)
        {
            // the pid went to something else since
            if (!string.IsNullOrEmpty(order.Started) && Watch.StartedAt(p) != order.Started)
            {
                return NotRunning(order);
            }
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

    private static AccountAnswer NotRunning(AccountOrder order) => order.Started is null
        ? AccountAnswer.Failed(order.Id, $"The process is no longer running on {Machine.Name}.")
        : new AccountAnswer { Ok = true, State = AccountAnswer.Gone };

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

    // --- Services ---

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

    /// <summary>Starts, stops or restarts a service. Dependents stop first, and on a restart they start again after it.</summary>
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

    // --- Command line ---

    private const int MostCommand = 4000;
    private const int MostOutput = 200_000;
    private const string Ended = "<<rabbidlab-ended-in>>";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>One PowerShell command as SYSTEM, in the folder the last one ended in. Returns output, the final folder (so cd carries over) and the exit code. 30-second limit. Runs as a script file in the jobs folder, like a job (Jobs.cs).</summary>
    private static AccountAnswer Shell(AccountOrder order)
    {
        var command = order.Query ?? "";
        if (command.Trim().Length == 0 || command.Length > MostCommand)
        {
            return AccountAnswer.Failed(order.Id, $"Enter a command of up to {MostCommand:N0} characters.");
        }
        // 64-bit Windows' own PowerShell, also if this process were ever 32-bit.
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var system = Path.Combine(windows, Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32");
        if (string.Equals(order.Space, "user", StringComparison.OrdinalIgnoreCase))
        {
            return ShellAsUser(order, command, system);
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var folder = string.IsNullOrWhiteSpace(order.Name) ? home : order.Name!.Trim();
        var name = Path.Combine(Folder.Jobs, "shell-" + Guid.NewGuid().ToString("N"));
        var (typed, runner) = (name + ".command.ps1", name + ".ps1");
        var lines = new List<string>();
        var kept = 0;
        var cut = false;
        void Line(string? line, ManualResetEventSlim done)
        {
            if (line is null)
            {
                done.Set(); // the end of what it wrote
                return;
            }
            lock (lines)
            {
                if (kept + line.Length > MostOutput)
                {
                    cut = true;
                    return;
                }
                kept += line.Length + 1;
                lines.Add(line.Replace(typed, "command")); // an error says where: At command:1 char:5
            }
        }
        try
        {
            Directory.CreateDirectory(Folder.Jobs);
            // Windows PowerShell only reads a script as UTF-8 with a BOM. The command is its own file, dot-sourced so cd carries to the end, where the folder is printed.
            var mark = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            File.WriteAllText(typed, command, mark);
            File.WriteAllText(runner, string.Join("\r\n",
                "$ProgressPreference = 'SilentlyContinue'",
                "[Console]::OutputEncoding = [Text.Encoding]::UTF8",
                $"try {{ Set-Location -LiteralPath '{Quoted(folder)}' -ErrorAction Stop }} catch {{ Set-Location -LiteralPath '{Quoted(home)}' }}",
                $"try {{ . '{Quoted(typed)}' 2>&1 | Out-String -Width 200 -Stream }} catch {{ ($_ | Out-String -Width 200).TrimEnd() }}",
                $"'{Ended}' + (Get-Location).Path",
                "exit $(if ($LASTEXITCODE) { $LASTEXITCODE } else { 0 })"), mark);
            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = $"-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -OutputFormat Text -File \"{runner}\"",
                WorkingDirectory = home, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            using var p = new Process { StartInfo = start };
            using var outDone = new ManualResetEventSlim();
            using var errDone = new ManualResetEventSlim();
            p.OutputDataReceived += (_, e) => Line(e.Data, outDone);
            p.ErrorDataReceived += (_, e) => Line(e.Data, errDone);
            p.Start();
            p.StandardInput.Close(); // nothing to type into: a command that waits for input ends
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            var late = !p.WaitForExit((int) Limit.TotalMilliseconds);
            if (late)
            {
                Stop(p, system);
                p.WaitForExit(5000);
            }
            // The last of what it wrote. Not waited for long: something it started may still hold the pipe open.
            outDone.Wait(3000);
            errDone.Wait(1000);
            p.CancelOutputRead();
            p.CancelErrorRead();
            string? ended = null;
            string text;
            lock (lines)
            {
                var at = lines.FindLastIndex(l => l.StartsWith(Ended, StringComparison.Ordinal));
                if (at >= 0)
                {
                    ended = lines[at].Substring(Ended.Length);
                    lines.RemoveAt(at);
                }
                text = string.Join("\n", lines).TrimEnd();
            }
            return new AccountAnswer
            {
                Ok = true, Detail = text, State = string.IsNullOrEmpty(ended) ? folder : ended, Exit = late || !p.HasExited ? null : p.ExitCode,
                Warning = late ? $"The command was stopped after {Limit.TotalSeconds:0} seconds." : cut ? $"The output was cut at {MostOutput:N0} characters." : null,
            };
        }
        catch (IOException e)
        {
            return AccountAnswer.Failed(order.Id, $"Could not run the command on {Machine.Name}: {e.Message.Trim()}");
        }
        finally
        {
            foreach (var file in new[] { typed, runner })
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // File still locked by the killed process: the folder is SYSTEM and admins only, and is swept at service start.
                }
            }
        }
    }

    /// <summary>The same command as a signed-in user (FullName, or the first signed-in user), in their session with their rights. Script and output use a folder in their temp folder.</summary>
    private static AccountAnswer ShellAsUser(AccountOrder order, string command, string system)
    {
        if (Machine.SessionOf(order.FullName) is not { } session)
        {
            return AccountAnswer.Failed(order.Id, string.IsNullOrWhiteSpace(order.FullName) ? $"Nobody is signed in to {Machine.Name}." : $"{order.FullName} is not signed in to {Machine.Name} now.");
        }
        using var theirs = AsUser.Open(session, out var problem);
        if (theirs is null)
        {
            return AccountAnswer.Failed(order.Id, problem ?? $"Could not run the command on {Machine.Name}.");
        }
        var folder = string.IsNullOrWhiteSpace(order.Name) ? theirs.Profile : order.Name!.Trim();
        // Their temp folder is theirs: everything in it is done as them (AsUser.As), never as SYSTEM.
        var work = Path.Combine(theirs.Temp, "RabbidLab-" + Guid.NewGuid().ToString("N"));
        var (typed, runner, wrote) = (Path.Combine(work, "command.ps1"), Path.Combine(work, "run.ps1"), Path.Combine(work, "out.txt"));
        try
        {
            var mark = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            AsUser.As(theirs, () =>
            {
                Directory.CreateDirectory(work);
                File.WriteAllText(typed, command, mark);
                File.WriteAllText(runner, string.Join("\r\n",
                    "$ProgressPreference = 'SilentlyContinue'",
                    $"try {{ Set-Location -LiteralPath '{Quoted(folder)}' -ErrorAction Stop }} catch {{ Set-Location -LiteralPath '{Quoted(theirs.Profile)}' }}",
                    $"& {{ try {{ . '{Quoted(typed)}' 2>&1 | Out-String -Width 200 -Stream }} catch {{ ($_ | Out-String -Width 200).TrimEnd() }}; '{Ended}' + (Get-Location).Path }} | Out-File -LiteralPath '{Quoted(wrote)}' -Encoding UTF8",
                    "exit $(if ($LASTEXITCODE) { $LASTEXITCODE } else { 0 })"), mark);
                return true;
            });
            var powershell = Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe");
            var ran = AsUser.Run(theirs, $"\"{powershell}\" -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{runner}\"", theirs.Profile, Limit);
            if (ran.Error is not null)
            {
                return AccountAnswer.Failed(order.Id, ran.Error);
            }
            var lines = new List<string>();
            var cut = AsUser.As(theirs, () =>
            {
                var kept = 0;
                if (!File.Exists(wrote))
                {
                    return false;
                }
                foreach (var line in File.ReadLines(wrote, Encoding.UTF8))
                {
                    if (kept + line.Length > MostOutput)
                    {
                        return true;
                    }
                    kept += line.Length + 1;
                    lines.Add(line.Replace(typed, "command"));
                }
                return false;
            });
            string? ended = null;
            var at = lines.FindLastIndex(l => l.StartsWith(Ended, StringComparison.Ordinal));
            if (at >= 0)
            {
                ended = lines[at].Substring(Ended.Length);
                lines.RemoveAt(at);
            }
            return new AccountAnswer
            {
                Ok = true, Detail = string.Join("\n", lines).TrimEnd(), State = string.IsNullOrEmpty(ended) ? folder : ended, Exit = ran.Exit,
                Warning = ran.Late ? $"The command was stopped after {Limit.TotalSeconds:0} seconds." : cut ? $"The output was cut at {MostOutput:N0} characters." : null,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return AccountAnswer.Failed(order.Id, $"Could not run the command on {Machine.Name}: {e.Message.Trim()}");
        }
        finally
        {
            AsUser.As(theirs, () =>
            {
                try
                {
                    Directory.Delete(work, recursive: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Still held by what was stopped: it is in that person's own temp folder.
                }
                return true;
            });
        }
    }

    // The inside of a PowerShell single-quoted string: PowerShell ends one at the curly quotes too (‘ ’ ‚ ‛), so each is doubled, like '.
    private static string Quoted(string text)
    {
        var safe = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            safe.Append(ch);
            if (ch is '\'' or '‘' or '’' or '‚' or '‛')
            {
                safe.Append(ch);
            }
        }
        return safe.ToString();
    }

    // The command and everything it started.
    private static void Stop(Process p, string system)
    {
        try
        {
            using var kill = Process.Start(new ProcessStartInfo(Path.Combine(system, "taskkill.exe"), $"/PID {p.Id} /T /F") { UseShellExecute = false, CreateNoWindow = true });
            kill?.WaitForExit(5000);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // Gone already.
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
