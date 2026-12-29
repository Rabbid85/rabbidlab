using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>The watched programs as the server sends them with a check-in, and a stamp that changes when they do.</summary>
[DataContract]
internal sealed class WatchList
{
    [DataMember(Name = "stamp")] public string Stamp { get; set; } = "";
    [DataMember(Name = "programs")] public List<WatchProgram> Programs { get; set; } = new();
}

[DataContract]
internal sealed class WatchProgram
{
    [DataMember(Name = "id")] public string Id { get; set; } = "";
    [DataMember(Name = "name")] public string Name { get; set; } = "";
    [DataMember(Name = "start")] public bool Start { get; set; }
    [DataMember(Name = "install")] public bool Install { get; set; }
    [DataMember(Name = "arrive")] public bool Arrive { get; set; }
    [DataMember(Name = "end")] public bool End { get; set; }

    /// <summary>This computer's network is blocked when it is seen starting or running (NetBlock).</summary>
    [DataMember(Name = "block")] public bool Block { get; set; }
    [DataMember(Name = "matches")] public List<WatchWay> Matches { get; set; } = new();

    /// <summary>false alarms, left alone</summary>
    [DataMember(Name = "allow", EmitDefaultValue = false)] public List<WatchAllowed>? Allow { get; set; }

    public bool Allows(string? path, Func<string?> hash, string? command) => Allow?.Any(one => one.Covers(path, hash, command)) == true;
}

/// <summary>One way a program is recognised: name, inside, publisher, text, hash, cmd or product, and the value.</summary>
[DataContract]
internal sealed class WatchWay
{
    [DataMember(Name = "by")] public string By { get; set; } = "";
    [DataMember(Name = "value")] public string Value { get; set; } = "";
}

/// <summary>One sighting, as the server takes it (api/clients/seen).</summary>
[DataContract]
internal sealed class SeenReport
{
    [DataMember(Name = "program")] public string Program { get; set; } = "";
    [DataMember(Name = "how")] public string How { get; set; } = "";
    [DataMember(Name = "path", EmitDefaultValue = false)] public string? Path { get; set; }
    [DataMember(Name = "user", EmitDefaultValue = false)] public string? User { get; set; }
    [DataMember(Name = "command", EmitDefaultValue = false)] public string? Command { get; set; }
    [DataMember(Name = "hash", EmitDefaultValue = false)] public string? Hash { get; set; }
    [DataMember(Name = "source", EmitDefaultValue = false)] public string? Source { get; set; }
    [DataMember(Name = "by")] public string By { get; set; } = "";
    [DataMember(Name = "value")] public string Value { get; set; } = "";
    [DataMember(Name = "ended")] public bool Ended { get; set; }
    [DataMember(Name = "endProblem", EmitDefaultValue = false)] public string? EndProblem { get; set; }
    [DataMember(Name = "blocked")] public bool Blocked { get; set; }
    [DataMember(Name = "at")] public string At { get; set; } = "";
    [DataMember(Name = "fileBlocked", EmitDefaultValue = false)] public bool FileBlocked { get; set; }
    [DataMember(Name = "pid", EmitDefaultValue = false)] public int Pid { get; set; }
    [DataMember(Name = "started", EmitDefaultValue = false)] public string? Started { get; set; }
}

[DataContract]
internal sealed class SeenAnswer
{
    [DataMember(Name = "known")] public bool Known { get; set; }
}

/// <summary>Watches for the server's watched programs at process start, install and file arrival (WatchArrivals). Matched by file name, version info, publisher, text, hash or command line. A match is ended if the list says so, and reported.</summary>
internal static class Watch
{
    public const string Started = "started";
    public const string Running = "running";
    public const string Installed = "installed";
    public const string Arrived = "arrived";

    /// <summary>The list in force with what it needs worked out once: which watchers run, and what is read from a file.</summary>
    internal sealed class Plan
    {
        public static readonly Plan None = new();
        public string Stamp = "";
        public List<WatchProgram> Programs = new();
        public bool Start;
        public bool Install;
        public bool Arrive;
        public bool Commands;
        public FileNeed Need = new();

        public static Plan Of(WatchList? list)
        {
            if (list is null || list.Programs is null || list.Programs.Count == 0)
            {
                return None;
            }
            var programs = list.Programs.Where(p => p is not null && p.Matches is { Count: > 0 }).ToList();
            foreach (var p in programs)
            {
                p.Matches = p.Matches.Where(m => m is not null && !string.IsNullOrWhiteSpace(m.Value)).OrderBy(Cost).ToList();
            }
            // What a file is read for: only by programs seen as they start or as their file arrives.
            var onFiles = programs.Where(p => p.Start || p.Arrive).SelectMany(p => p.Matches).ToList();
            var texts = onFiles.Where(m => m.By == "text").Select(m => m.Value.ToLowerInvariant()).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToArray();
            return new Plan
            {
                Stamp = list.Stamp ?? "", Programs = programs,
                Start = programs.Any(p => p.Start && p.Matches.Any(m => m.By == "cmd" || OnFile(m))), Install = programs.Any(p => p.Install && p.Matches.Any(m => m.By is "product" or "publisher")), Arrive = programs.Any(p => p.Arrive && p.Matches.Any(OnFile)),
                Commands = programs.Any(p => p.Start && p.Matches.Any(m => m.By == "cmd")),
                Need = new FileNeed { Signer = onFiles.Any(m => m.By == "publisher"), Hash = onFiles.Any(m => m.By == "hash"), Texts = texts, TextsKey = string.Join("\n", texts) },
            };
        }

        // What needs nothing read comes first, then what is in the file's properties, then what needs the whole file.
        private static int Cost(WatchWay m) => m.By switch { "name" or "cmd" or "product" => 0, "inside" => 1, "publisher" => 2, _ => 3 };
    }

    private static bool OnFile(WatchWay m) => m.By is "name" or "inside" or "publisher" or "text" or "hash";

    private static volatile Plan plan = Plan.None;
    // A new list: what is running already, and what is installed already, are looked at again.
    private static readonly AutoResetEvent StartsChanged = new(false);
    private static readonly AutoResetEvent InstallsChanged = new(false);
    private static string ListFile => Folder.Kept("watch.json");
    private static string WaitingFile => Folder.Kept("watch-seen.json");
    private static string InstalledFile => Folder.Kept("watch-installed.json");
    private static readonly WatchBlocked BlockedFiles = new(Folder.Kept("watch-blocked.json"));

    /// <summary>The list in force (for WatchArrivals).</summary>
    internal static Plan Now => plan;

    /// <summary>After a check-in: the server's list, or null when it sent none (not approved, removed, an older server).</summary>
    public static void Follow(WatchList? list)
    {
        try
        {
            var next = Plan.Of(list);
            if (next.Stamp == plan.Stamp && ReferenceEquals(next, Plan.None) == ReferenceEquals(plan, Plan.None))
            {
                return;
            }
            plan = next;
            BlockedFiles.Keep(StaysBlocked);
            // Kept, so a computer that restarts away from its server goes on looking.
            if (ReferenceEquals(next, Plan.None))
            {
                File.Delete(ListFile);
            }
            else
            {
                Write(ListFile, list!);
            }
            StartsChanged.Set();
            InstallsChanged.Set();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
        {
            // In force until the service restarts; the next check-in keeps it again.
        }
    }

    /// <summary>Service side: load the saved list, then run the watchers the list needs until the service stops. Each watcher has its own thread and restarts a minute after a failure.</summary>
    public static async Task Listen(CancellationToken stop)
    {
        try
        {
            if (Read<WatchList>(ListFile) is { } kept)
            {
                plan = Plan.Of(kept);
                BlockedFiles.Keep(StaysBlocked);
            }
            lock (Waiting)
            {
                Waiting.AddRange(Read<List<SeenReport>>(WaitingFile) ?? new List<SeenReport>());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
        {
            // The next check-in brings the list again.
        }
        void Go(string name, Action<CancellationToken> work, ThreadPriority priority = ThreadPriority.Normal) =>
            new Thread(() => Keep(name, work, stop)) { IsBackground = true, Name = "Watch " + name, Priority = priority }.Start();
        Go("starts", Starts);
        Go("started", CheckStarts);
        Go("installs", Installs, ThreadPriority.BelowNormal);
        Go("arrivals", WatchArrivals.Read, ThreadPriority.BelowNormal);
        Go("arrived", WatchArrivals.Check, ThreadPriority.Lowest);
        await Send(stop).ConfigureAwait(false);
    }

    // Runs one watcher until the service stops. A failure is reported once and the watcher restarts in a minute.
    private static void Keep(string name, Action<CancellationToken> work, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                work(stop);
            }
            catch (OperationCanceledException)
            {
                // Stopping.
            }
            catch (Exception e)
            {
                // Whatever it was, it never takes the service down with it.
                try
                {
                    Problems.Note("watch", $"Watching for programs ({name}) stopped and starts again in a minute: {e.Message}");
                }
                catch (Exception)
                {
                    // Not told, then.
                }
            }
            stop.WaitHandle.WaitOne(TimeSpan.FromMinutes(1));
        }
    }

    // --- Process starts ---

    private sealed class StartSeen
    {
        public int Id;
        public string Name = "";
        public byte[]? Sid;
        public bool Already; // it was running when the list came
    }

    private static readonly BlockingCollection<StartSeen> StartQueue = new(new ConcurrentQueue<StartSeen>(), 4000);

    // Win32_ProcessStartTrace events (admin and SYSTEM only). Not subscribed while no listed program is matched at start.
    private static void Starts(CancellationToken stop)
    {
        ManagementEventWatcher? watcher = null;
        var stamp = "";
        var stopped = false; // Windows stopped telling (its management service restarted): asked again
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var now = plan;
                if (watcher is not null && (!now.Start || stopped))
                {
                    watcher.Stop();
                    watcher.Dispose();
                    watcher = null;
                    stamp = "";
                }
                stopped = false;
                if (now.Start)
                {
                    if (watcher is null)
                    {
                        watcher = new ManagementEventWatcher(new ManagementScope(@"\\.\root\cimv2"), new WqlEventQuery("SELECT * FROM Win32_ProcessStartTrace"));
                        watcher.EventArrived += (_, e) =>
                        {
                            try
                            {
                                using var ev = e.NewEvent;
                                StartQueue.TryAdd(new StartSeen { Id = Convert.ToInt32(ev["ProcessID"], CultureInfo.InvariantCulture), Name = ev["ProcessName"] as string ?? "", Sid = ev["Sid"] as byte[] });
                            }
                            catch (Exception)
                            {
                                // That one start isn't looked at. Nothing leaves here: it is Windows' own thread, and the service's process.
                            }
                        };
                        watcher.Stopped += (_, e) => stopped = e.Status != ManagementStatus.NoError && e.Status != ManagementStatus.OperationCanceled;
                        watcher.Start();
                    }
                    // A new list: what is running already is looked at once.
                    if (stamp != now.Stamp)
                    {
                        stamp = now.Stamp;
                        foreach (var p in Process.GetProcesses())
                        {
                            using (p)
                            {
                                if (p.Id > 4)
                                {
                                    StartQueue.TryAdd(new StartSeen { Id = p.Id, Name = p.ProcessName + ".exe", Already = true });
                                }
                            }
                        }
                    }
                }
                WaitHandle.WaitAny(new[] { stop.WaitHandle, StartsChanged }, TimeSpan.FromSeconds(15));
            }
        }
        finally
        {
            try
            {
                watcher?.Stop();
                watcher?.Dispose();
            }
            catch (Exception e) when (e is ManagementException or COMException)
            {
                // Stopping anyway.
            }
        }
    }

    private static void CheckStarts(CancellationToken stop)
    {
        foreach (var seen in StartQueue.GetConsumingEnumerable(stop))
        {
            try
            {
                Check(seen);
            }
            catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                // That one program isn't looked at: gone already, or Windows won't say.
            }
        }
    }

    private static readonly int Me = Process.GetCurrentProcess().Id;
    private static readonly string Mine = Process.GetCurrentProcess().MainModule?.FileName ?? "";
    private static readonly HashSet<string> Needed = new(StringComparer.OrdinalIgnoreCase) { "csrss.exe", "wininit.exe", "smss.exe", "services.exe", "lsass.exe", "winlogon.exe" };

    // One started process: check its file and command line against every start-matched program on the list.
    private static void Check(StartSeen seen)
    {
        var now = plan;
        if (!now.Start || seen.Id <= 4 || seen.Id == Me)
        {
            return;
        }
        // Opened once, so what is read and what is ended are the same program even if its number is given out again.
        var handle = OpenProcess(Limited | Terminate, false, seen.Id);
        var canEnd = handle != IntPtr.Zero;
        if (!canEnd)
        {
            handle = OpenProcess(Limited, false, seen.Id);
        }
        var gone = handle == IntPtr.Zero && Marshal.GetLastWin32Error() == 87; // no such process any more
        try
        {
            var path = handle == IntPtr.Zero ? null : ImageOf(handle);
            if (path is not null && path.Equals(Mine, StringComparison.OrdinalIgnoreCase))
            {
                return; // the client's own window and tray icon
            }
            var name = path is not null ? Path.GetFileName(path) : seen.Name;
            var command = now.Commands && handle != IntPtr.Zero ? CommandOf(handle) : null;
            foreach (var program in now.Programs.Where(p => p.Start))
            {
                if (Hit(program, name, path, command, now, starting: true) is not { } way)
                {
                    continue;
                }
                if (program.Allows(path ?? name, () => path is null ? null : WatchFiles.HashOf(path, now.Need), Cut(command, 600)))
                {
                    continue;
                }
                var report = new SeenReport { Program = program.Id, How = seen.Already ? Running : Started, Path = path ?? name, Command = Cut(command, 600), By = way.By, Value = way.Value };
                if (program.End)
                {
                    report.EndProblem = End(handle, canEnd, gone, name);
                    report.Ended = report.EndProblem is null;
                }
                report.Blocked = program.Block && NetBlock.BySighting(program.Name);
                // ended already, so there's time to see if the file itself matches too
                if (way.By == "cmd" && Hit(program, name, path, null, now, starting: false) is { } byFile)
                {
                    way = byFile;
                    report.By = way.By;
                    report.Value = way.Value;
                }
                report.Hash = path is null ? null : WatchFiles.HashOf(path, now.Need);
                report.FileBlocked = path is not null && way.By != "cmd" && !Needed.Contains(name) && BlockFile(program, path, report.Hash);
                if (!report.Ended && StartedAt(seen.Id) is { } started)
                {
                    report.Pid = seen.Id;
                    report.Started = started;
                }
                report.User = handle == IntPtr.Zero ? AccountOf(seen.Sid) : OwnerOf(handle) ?? AccountOf(seen.Sid);
                Report(report);
                return; // one program on the list is enough to say it
            }
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                CloseHandle(handle);
            }
        }
    }

    /// <summary>The first way of a program that this file (and, for a start, its command line) matches; null when none does.</summary>
    internal static WatchWay? Hit(WatchProgram program, string? name, string? path, string? command, Plan now, bool starting)
    {
        FileFacts? facts = null;
        var read = false;
        FileFacts? Facts()
        {
            if (!read)
            {
                read = true;
                facts = path is null ? null : WatchFiles.Of(path, now.Need);
            }
            return facts;
        }
        foreach (var way in program.Matches)
        {
            var hit = way.By switch
            {
                "name" => WatchFiles.Like(way.Value, name),
                "cmd" => starting && command is not null && command.IndexOf(way.Value, StringComparison.OrdinalIgnoreCase) >= 0,
                "inside" => Facts() is { } f && f.Names.Any(n => WatchFiles.Like(way.Value, n)),
                "publisher" => Facts() is { } f && (WatchFiles.Like(way.Value, f.Signer) || WatchFiles.Like(way.Value, f.Company)),
                "hash" => Facts() is { Hash: { } hash } && hash.Equals(way.Value, StringComparison.OrdinalIgnoreCase),
                "text" => Facts() is { Texts: { } texts } && texts.Contains(way.Value.ToLowerInvariant()),
                _ => false,
            };
            if (hit)
            {
                return way;
            }
        }
        return null;
    }

    /// <summary>so it can't be started again. Not for a word in a command, that file is PowerShell</summary>
    internal static bool BlockFile(WatchProgram program, string path, string? hash)
    {
        var isOurs = path.StartsWith(Path.GetDirectoryName(Mine) + @"\", StringComparison.OrdinalIgnoreCase);
        return program.End && !isOurs && BlockedFiles.Block(new BlockedFile { Program = program.Id, Path = path, Hash = hash });
    }

    /// <summary>the client is leaving, or on its own for too long: nothing stays blocked</summary>
    internal static void LetGo() => BlockedFiles.Keep(_ => false);

    // until it's allowed, off the list, or no longer matched
    private static bool StaysBlocked(BlockedFile file)
    {
        var now = plan;
        return File.Exists(file.Path) && now.Programs.Any(program =>
            program.Id == file.Program
            && program.End
            && (program.Start || program.Arrive)
            && !program.Allows(file.Path, () => file.Hash, null)
            && Hit(program, Path.GetFileName(file.Path), file.Path, null, now, starting: false) is not null);
    }

    private static string? StartedAt(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return StartedAt(process);
        }
        catch (ArgumentException)
        {
            // closed already
            return null;
        }
    }

    /// <summary>tells it from another one that got the same pid later</summary>
    internal static string? StartedAt(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    // Ends it, and says why not when it can't: Windows needs it running, or Windows protects it.
    private static string? End(IntPtr handle, bool canEnd, bool gone, string name)
    {
        var critical = false;
        try
        {
            if (handle != IntPtr.Zero)
            {
                IsProcessCritical(handle, out critical);
            }
        }
        catch (EntryPointNotFoundException)
        {
            // Before Windows 8.1: the names of the ones Windows needs are gone by instead.
        }
        if (critical || Needed.Contains(name))
        {
            return "Windows needs this process to keep running.";
        }
        if (handle == IntPtr.Zero && gone)
        {
            return "It had already ended.";
        }
        if (!canEnd)
        {
            return "Windows protects this process.";
        }
        return TerminateProcess(handle, 1) ? null : new Win32Exception(Marshal.GetLastWin32Error()).Message;
    }

    private static string? ImageOf(IntPtr handle)
    {
        var text = new StringBuilder(1024);
        var size = text.Capacity;
        return QueryFullProcessImageName(handle, 0, text, ref size) ? text.ToString(0, size) : null;
    }

    // The command line a program was started with, as Windows keeps it for the process (Windows 8.1 and later).
    private static string? CommandOf(IntPtr handle)
    {
        try
        {
            NtQueryInformationProcess(handle, 60, IntPtr.Zero, 0, out var needed);
            if (needed is <= 0 or > 1024 * 1024)
            {
                return null;
            }
            var buffer = Marshal.AllocHGlobal(needed);
            try
            {
                if (NtQueryInformationProcess(handle, 60, buffer, needed, out _) != 0)
                {
                    return null;
                }
                var text = Marshal.PtrToStructure<UnicodeString>(buffer);
                return text.Buffer == IntPtr.Zero || text.Length == 0 ? null : Marshal.PtrToStringUni(text.Buffer, text.Length / 2);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    // Whose program it is, from the program itself.
    private static string? OwnerOf(IntPtr handle)
    {
        if (!OpenProcessToken(handle, 8, out var token))
        {
            return null;
        }
        try
        {
            using var identity = new WindowsIdentity(token);
            return identity.User is { } sid ? WatchFiles.Account(sid) : null;
        }
        catch (Exception e) when (e is ArgumentException or System.Security.SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private static string? AccountOf(byte[]? sid)
    {
        try
        {
            return sid is { Length: > 0 } ? WatchFiles.Account(new SecurityIdentifier(sid, 0)) : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // --- Installs ---

    private const string Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    // Installed apps for all users: checked when the list arrives, when the machine-wide Uninstall key changes, and every 5 minutes for per-user installs. Each is reported once until it is gone.
    private static void Installs(CancellationToken stop)
    {
        using var changed = new AutoResetEvent(false);
        var keys = new List<RegistryKey>();
        var asked = false; // Windows tells once for each asking
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var now = plan;
                if (now.Install)
                {
                    if (keys.Count == 0)
                    {
                        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                        {
                            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                            if (machine.OpenSubKey(Uninstall) is { } key)
                            {
                                keys.Add(key);
                            }
                        }
                    }
                    if (!asked)
                    {
                        asked = true;
                        foreach (var key in keys)
                        {
                            RegNotifyChangeKeyValue(key.Handle, true, 1 | 4, changed.SafeWaitHandle, true);
                        }
                    }
                    LookAtInstalled(now);
                }
                var woke = WaitHandle.WaitAny(new[] { stop.WaitHandle, InstallsChanged, changed }, TimeSpan.FromMinutes(5));
                if (woke == 2)
                {
                    asked = false;
                    stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(20)); // an installer writes its entry in pieces: looked at once it has
                }
            }
        }
        finally
        {
            foreach (var key in keys)
            {
                key.Dispose();
            }
        }
    }

    private static void LookAtInstalled(Plan now)
    {
        var installed = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase); // name -> publisher
        void From(RegistryKey? list)
        {
            if (list is null)
            {
                return;
            }
            foreach (var name in list.GetSubKeyNames())
            {
                try
                {
                    using var k = list.OpenSubKey(name);
                    if (k?.GetValue("DisplayName") is string shown && shown.Trim().Length > 0)
                    {
                        installed[shown.Trim()] = k.GetValue("Publisher") as string;
                    }
                }
                catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
                {
                    // That one can't be read: the rest are looked at.
                }
            }
        }
        try
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var list = machine.OpenSubKey(Uninstall);
                From(list);
            }
            using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
            foreach (var sid in users.GetSubKeyNames().Where(s => s.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !s.EndsWith("_Classes", StringComparison.Ordinal)))
            {
                using var list = users.OpenSubKey(sid + "\\" + Uninstall);
                From(list);
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return; // looked at again next time, whole
        }
        var told = new HashSet<string>(Read<List<string>>(InstalledFile) ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        var was = told.Count;
        // One that is gone, or whose program is off the list, is forgotten: installed again, it is told again.
        var forgotten = told.RemoveWhere(k => k.Split('\n') is not { Length: 2 } parts || !installed.ContainsKey(parts[1]) || !now.Programs.Any(p => p.Install && p.Id == parts[0]));
        foreach (var program in now.Programs.Where(p => p.Install))
        {
            foreach (var entry in installed)
            {
                var way = program.Matches.FirstOrDefault(m => (m.By == "product" && WatchFiles.Like(m.Value, entry.Key)) || (m.By == "publisher" && WatchFiles.Like(m.Value, entry.Value)));
                if (way is not null && !program.Allows(entry.Key, () => null, null) && told.Add(program.Id + "\n" + entry.Key))
                {
                    Report(new SeenReport { Program = program.Id, How = Installed, Path = entry.Key, User = Machine.Users(), By = way.By, Value = way.Value });
                }
            }
        }
        if (forgotten > 0 || told.Count != was)
        {
            try
            {
                Write(InstalledFile, told.ToList());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
            {
                // Told again after a restart, then.
            }
        }
    }

    // --- Reporting to the server ---

    private static readonly List<SeenReport> Waiting = new();
    private static readonly Dictionary<string, DateTime> Said = new(StringComparer.OrdinalIgnoreCase); // program|how|where -> when it was last told
    private static readonly SemaphoreSlim Nudge = new(0);

    /// <summary>Queues a sighting for the server. A repeat within a minute is dropped. Kept on disk until the server has it.</summary>
    internal static void Report(SeenReport report)
    {
        var key = $"{report.Program}|{report.How}|{report.Path}";
        lock (Waiting)
        {
            var at = DateTime.UtcNow;
            if (Said.TryGetValue(key, out var last) && at - last < TimeSpan.FromMinutes(1))
            {
                return;
            }
            if (Said.Count > 2000)
            {
                Said.Clear();
            }
            Said[key] = at;
            report.At = at.ToString("o", CultureInfo.InvariantCulture);
            if (Waiting.Count >= 200)
            {
                Waiting.RemoveAt(0);
            }
            Waiting.Add(report);
            Save();
        }
        Nudge.Release();
    }

    // Under the lock: what waits, written where only SYSTEM and administrators read.
    private static void Save()
    {
        try
        {
            Write(WaitingFile, Waiting);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
        {
            // In memory until it is sent.
        }
    }

    // Sends what waits as it comes, and tries again every minute while the server can't be reached.
    private static async Task Send(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Nudge.WaitAsync(TimeSpan.FromMinutes(1), stop).ConfigureAwait(false);
                List<SeenReport> batch;
                lock (Waiting)
                {
                    batch = Waiting.ToList();
                }
                var settings = Settings.Read();
                var me = Identity.Load();
                if (batch.Count == 0 || settings.Server is null || me is null || me.Server != settings.Server)
                {
                    continue;
                }
                using var api = new ServerApi(settings.Server, settings.Fingerprint, TimeSpan.FromSeconds(40));
                foreach (var report in batch)
                {
                    var (code, _) = await api.Post<SeenAnswer>("api/clients/seen", report, me.Key, stop).ConfigureAwait(false);
                    if (code != HttpStatusCode.OK)
                    {
                        break; // not this server's computer just now, or the server is busy: tried again in a minute
                    }
                    lock (Waiting)
                    {
                        Waiting.Remove(report);
                        Save();
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or IdentityUnreadableException)
            {
                // The server is away: what waits is sent when it is back.
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                Problems.Note("watch", $"Could not tell the server about a watched program: {e.Message}");
            }
        }
    }

    private static string? Cut(string? text, int most) => text is null ? null : text.Length > most ? text.Substring(0, most) : text;

    private static T? Read<T>(string file) where T : class
    {
        try
        {
            if (!File.Exists(file))
            {
                return null;
            }
            using var stream = File.OpenRead(file);
            return new DataContractJsonSerializer(typeof(T)).ReadObject(stream) as T;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SerializationException)
        {
            return null; // cut short by a power cut, say: made again
        }
    }

    private static void Write<T>(string file, T value) where T : class
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var stream = File.Create(file);
        new DataContractJsonSerializer(typeof(T)).WriteObject(stream, value);
    }

    private const int Terminate = 0x0001;
    private const int Limited = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int id);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process, int code);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessCritical(IntPtr process, [MarshalAs(UnmanagedType.Bool)] out bool critical);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr process, int what, IntPtr buffer, int size, out int needed);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern int RegNotifyChangeKeyValue(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, [MarshalAs(UnmanagedType.Bool)] bool subtree, int filter, Microsoft.Win32.SafeHandles.SafeWaitHandle signal, [MarshalAs(UnmanagedType.Bool)] bool later);
}
