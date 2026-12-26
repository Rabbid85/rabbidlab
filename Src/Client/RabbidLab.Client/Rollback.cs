using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace RabbidLab.Client;

/// <summary>
/// Goes back to the previous client when an update doesn't work. Before an update the client copies its own program to Previous and registers a Windows task that runs that copy every 5 minutes.
/// The new client removes both once it has checked in. If it doesn't, the previous client's copy puts itself back. Nothing here depends on the new client, Windows Installer or PowerShell.
/// </summary>
internal static class Rollback
{
    public const string Argument = "--rollback";
    public const string Try = "--try";
    private const string TaskName = "Rabbid Lab Client Rollback";
    private const string Program = "RabbidLab-Client.exe";

    // Beside the program, where only administrators can write and where application control allows it to run.
    private const string PreviousName = "Previous";

    // The computer's secret among them, so in the folder only SYSTEM and administrators can open.
    private static string StateFile => Folder.Kept("rollback.txt");
    private static string IdentityFile => Folder.Kept("identity.previous");
    private static string FailedFile => Folder.Kept("update-failed.txt");
    private static string Identity => Folder.File("identity.dat");

    private static readonly CheckInProof Proof = new();
    private static readonly Stopwatch Up = Stopwatch.StartNew();

    /// <summary>The version this computer went back from; it isn't installed again unless someone runs Update the client.</summary>
    public static string? Failed
    {
        get
        {
            try
            {
                return File.Exists(FailedFile) ? File.ReadAllText(FailedFile).Trim() : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>Before an update: keeps this client and checks that the kept copy runs and reaches the server. Returns why it can't be kept, and then the update must not start.</summary>
    public static string? Prepare(string to)
    {
        if (Folder.TryingOut)
        {
            return null;
        }
        try
        {
            using var one = Hold(TimeSpan.FromSeconds(30));
            if (one is null)
            {
                return "another update is being checked";
            }
            var folder = Path.GetDirectoryName(typeof(Rollback).Assembly.Location)!;
            var previous = Path.Combine(folder, PreviousName);
            // This client was never confirmed: the one kept before it is still the way back.
            if (Read() is { Back: false } pending && pending.To == Agent.Version && File.Exists(Path.Combine(previous, Program)))
            {
                (pending.To, pending.Made, pending.Looks, pending.Looked) = (to, DateTime.UtcNow, 0, null);
                Write(pending);
                return Register(previous) ? null : "the Windows task could not be created";
            }
            Copy(folder, previous);
            File.Copy(Identity, IdentityFile, overwrite: true);
            var settings = Settings.Read();
            Write(new RollbackState { From = Agent.Version, To = to, Folder = folder, Server = settings.Server, Fingerprint = settings.Fingerprint, Made = DateTime.UtcNow });
            var why = !Runs(previous) ? "the kept copy did not run or could not reach the server" : !Register(previous) ? "the Windows task could not be created" : null;
            if (why is not null)
            {
                Remove(folder);
            }
            return why;
        }
        catch (Exception e) when (Expected(e))
        {
            return e.Message.Trim().TrimEnd('.');
        }
    }

    /// <summary>After each round: once this client has checked in for a few minutes the update is confirmed and the previous client is removed.</summary>
    public static void Confirm(Status status)
    {
        try
        {
            var works = Proof.Add(status.State is Status.Connected or Status.Waiting, Up.Elapsed) || status.State == Status.Rejected;
            if (!works || !File.Exists(StateFile))
            {
                return;
            }
            using var one = Hold(TimeSpan.FromSeconds(5));
            if (one is null)
            {
                return; // the task is running: next round
            }
            if (Read() is { } state && !RollbackPlan.Settles(state, Agent.Version, DateTime.UtcNow))
            {
                return;
            }
            Remove(Path.GetDirectoryName(typeof(Rollback).Assembly.Location)!);
            if (Version.TryParse(Failed, out var failed) && Version.TryParse(Agent.Version, out var mine) && mine >= failed)
            {
                File.Delete(FailedFile);
            }
        }
        catch (Exception)
        {
            // Next round.
        }
    }

    /// <summary>Before an uninstall the server ordered: nothing puts this client back.</summary>
    public static void Cancel()
    {
        try
        {
            using var one = Hold(TimeSpan.FromSeconds(30));
            Remove(Path.GetDirectoryName(typeof(Rollback).Assembly.Location)!);
        }
        catch (Exception e) when (Expected(e))
        {
            // The task sees that uninstalling was allowed and stops by itself.
        }
    }

    /// <summary>What the task runs, from the kept copy. With --try: only whether this copy runs and reaches the server.</summary>
    public static int Run(bool trying)
    {
        try
        {
            var state = Read();
            if (trying)
            {
                return state is not null && Reaches(state) ? 0 : 1;
            }
            using var one = Hold(TimeSpan.Zero);
            if (one is null)
            {
                return 0;
            }
            if (state is null)
            {
                Unregister();
                return 0;
            }
            var program = Path.Combine(state.Folder, Program);
            var service = Keeper.StateOf(ClientService.Name);
            switch (RollbackPlan.Next(state, new RollbackView
            {
                Now = DateTime.UtcNow, Installed = VersionOf(program), Service = service is not null, Running = service is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending,
                Unlocked = Removal.Allowed, Installing = Keeper.Installing(), Reachable = () => Reaches(state),
            }))
            {
                case RollbackStep.Count:
                    state.Looks++;
                    state.Looked = DateTime.UtcNow;
                    Write(state);
                    break;
                case RollbackStep.RollBack:
                    PutBack(state);
                    break;
                case RollbackStep.Done:
                    Remove(state.Folder);
                    break;
            }
            return 0;
        }
        catch (Exception e) when (Expected(e))
        {
            Journal.Write($"The Rabbid Lab client could not be rolled back: {e.Message} It is tried again in {RollbackPlan.EveryMinutes} minutes.");
            return 1;
        }
    }

    // Every step can be done twice: a rollback cut short by a restart is done again from the start.
    private static void PutBack(RollbackState state)
    {
        var again = state.Back;
        state.Back = true;
        Write(state);
        // Written first, so the previous client doesn't install the same update again.
        File.WriteAllText(FailedFile, state.To);
        if (!again)
        {
            Journal.Write($"Client {state.To} did not check in with the server after it was installed. The Rabbid Lab client is going back to {state.From}.");
            Problems.Note("update", $"Client {state.To} did not check in after it was installed, so this computer went back to {state.From}. It installs the next version. To try {state.To} again, use Update the client under Actions.");
        }
        var services = new[] { GuardService.Name, ClientService.Name };
        foreach (var name in services.Where(n => Keeper.StateOf(n) is not null))
        {
            // Off first: Windows starts a service again seconds after its process ends.
            Sc($"config {name} start= disabled");
            Stop(name);
        }
        End(state.Folder);
        Directory.CreateDirectory(state.Folder);
        foreach (var file in Directory.GetFiles(Path.Combine(state.Folder, PreviousName)))
        {
            Put(file, Path.Combine(state.Folder, Path.GetFileName(file)));
        }
        if (File.Exists(IdentityFile))
        {
            File.Copy(IdentityFile, Identity, overwrite: true);
        }
        KeepServer(state);
        var program = Path.Combine(state.Folder, Program);
        Service(ClientService.Name, "Rabbid Lab Client", "Connects this computer to the Rabbid Lab server for management.", program, "--service");
        Service(GuardService.Name, "Rabbid Lab Client Guard", "Keeps the Rabbid Lab Client service running on this computer.", program, "--guard");
        foreach (var name in services.Reverse())
        {
            using var service = new ServiceController(name);
            if (service.Status == ServiceControllerStatus.Stopped)
            {
                service.Start();
            }
        }
    }

    // The address and key the previous client used, when the new one lost or changed them. Group Policy's own are never touched.
    private static void KeepServer(RollbackState state)
    {
        var now = Settings.Read();
        if (state.Server is null || now.PolicyServer is not null || (now.Server == state.Server && now.Fingerprint == state.Fingerprint) || (now.Server is not null && Answers(now.Server, now.Fingerprint)))
        {
            return;
        }
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.CreateSubKey(Settings.InstalledKey);
        key.SetValue("Server", state.Server);
        key.SetValue("CertificateFingerprint", state.Fingerprint ?? "");
    }

    // As the client reached it before the update, or as it is set now (the server's key may have changed since).
    private static bool Reaches(RollbackState state)
    {
        if (state.Server is not null && Answers(state.Server, state.Fingerprint))
        {
            return true;
        }
        var now = Settings.Read();
        return now.Server is not null && (now.Server != state.Server || now.Fingerprint != state.Fingerprint) && Answers(now.Server, now.Fingerprint);
    }

    private static bool Answers(string server, string? fingerprint)
    {
        try
        {
            using var api = new ServerApi(server, fingerprint, TimeSpan.FromSeconds(20));
            return api.Get<Said>("api/health", null, CancellationToken.None).GetAwaiter().GetResult().Code == System.Net.HttpStatusCode.OK;
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or OperationCanceledException or UriFormatException or IOException)
        {
            return false;
        }
    }

    // --- Files ---

    // The files beside the program, into a new folder that then takes Previous' place, each compared with the original.
    private static void Copy(string from, string to)
    {
        var fresh = to + ".new";
        foreach (var old in new[] { fresh, to })
        {
            if (Directory.Exists(old))
            {
                Directory.Delete(old, recursive: true);
            }
        }
        Directory.CreateDirectory(fresh);
        foreach (var file in Directory.GetFiles(from))
        {
            var copy = Path.Combine(fresh, Path.GetFileName(file));
            File.Copy(file, copy);
            if (!Hash(file).SequenceEqual(Hash(copy)))
            {
                throw new IOException($"{Path.GetFileName(file)} was not copied correctly");
            }
        }
        Directory.Move(fresh, to);
    }

    private static byte[] Hash(string file)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(file);
        return sha.ComputeHash(stream);
    }

    // A file in use can be renamed but not written over.
    private static void Put(string from, string to)
    {
        var aside = to + ".failed";
        if (File.Exists(to))
        {
            File.Delete(aside);
            File.Move(to, aside);
        }
        File.Copy(from, to, overwrite: true);
        try
        {
            File.Delete(aside);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still open somewhere: nothing starts it.
        }
    }

    private static string? VersionOf(string file)
    {
        if (!File.Exists(file))
        {
            return null;
        }
        var v = FileVersionInfo.GetVersionInfo(file);
        return $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}";
    }

    private static RollbackState? Read() => File.Exists(StateFile) ? RollbackState.Parse(File.ReadAllText(StateFile)) : null;

    private static void Write(RollbackState state)
    {
        var temp = StateFile + ".tmp";
        File.WriteAllText(temp, state.ToString());
        if (File.Exists(StateFile))
        {
            File.Replace(temp, StateFile, null);
        }
        else
        {
            File.Move(temp, StateFile);
        }
    }

    // The task first: without its state file it removes itself anyway.
    private static void Remove(string folder)
    {
        Unregister();
        File.Delete(StateFile);
        File.Delete(IdentityFile);
        foreach (var name in new[] { PreviousName, PreviousName + ".new" })
        {
            var kept = Path.Combine(folder, name);
            if (!Directory.Exists(kept))
            {
                continue;
            }
            try
            {
                Directory.Delete(kept, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The task's own program, still running: Windows deletes it at the next restart, or the next update does.
                foreach (var file in Directory.GetFiles(kept))
                {
                    MoveFileEx(file, null, DelayUntilReboot);
                }
                MoveFileEx(kept, null, DelayUntilReboot);
            }
        }
    }

    // --- Services and processes ---

    private static void Stop(string name)
    {
        try
        {
            using var service = new ServiceController(name);
            if (service.Status != ServiceControllerStatus.Stopped)
            {
                service.Stop();
                service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ServiceProcess.TimeoutException or System.ComponentModel.Win32Exception)
        {
            // Its process is ended next.
        }
    }

    // Everything running from the client's own folder: the services that didn't stop, and the tray icons. Not the kept copy, which is this one.
    private static void End(string folder)
    {
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Program)))
        {
            using (process)
            {
                try
                {
                    if (string.Equals(TrayStarter.Where(process.Id), Path.Combine(folder, Program), StringComparison.OrdinalIgnoreCase))
                    {
                        process.Kill();
                        process.WaitForExit(10000);
                    }
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // Gone already.
                }
            }
        }
    }

    // Set to start by itself, and made again when the update removed it.
    private static void Service(string name, string shown, string about, string program, string argument)
    {
        if (Keeper.StateOf(name) is null)
        {
            Sc($"create {name} binPath= \"\\\"{program}\\\" {argument}\" start= auto DisplayName= \"{shown}\"");
            Sc($"description {name} \"{about}\"");
        }
        else
        {
            Sc($"config {name} start= auto");
        }
    }

    private static void Sc(string arguments)
    {
        using var sc = Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sc.exe"), arguments);
        sc?.WaitForExit(30000);
    }

    private static bool Runs(string previous)
    {
        using var copy = Start(Path.Combine(previous, Program), $"{Argument} {Try}");
        return copy is not null && copy.WaitForExit(60000) && copy.ExitCode == 0;
    }

    private static Process? Start(string program, string arguments) => Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true });

    // --- The Windows task ---

    /// <summary>The task: as SYSTEM, every 5 minutes and at start-up, on battery too.</summary>
    internal static string TaskXml(string program, DateTime from) => $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo><Description>Puts the previous Rabbid Lab client back if an update does not check in with the server. Removed once the update is confirmed.</Description></RegistrationInfo>
  <Triggers>
    <TimeTrigger><Repetition><Interval>PT{RollbackPlan.EveryMinutes}M</Interval></Repetition><StartBoundary>{from:yyyy-MM-ddTHH:mm:ss}</StartBoundary></TimeTrigger>
    <BootTrigger><Repetition><Interval>PT{RollbackPlan.EveryMinutes}M</Interval></Repetition><Delay>PT5M</Delay></BootTrigger>
  </Triggers>
  <Principals><Principal id=""System""><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <StartWhenAvailable>true</StartWhenAvailable>
    <ExecutionTimeLimit>PT15M</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""System""><Exec><Command>{System.Security.SecurityElement.Escape(program)}</Command><Arguments>{Argument}</Arguments></Exec></Actions>
</Task>";

    private static bool Register(string previous) => Scheduler(root =>
    {
        const int createOrUpdate = 6, serviceAccount = 5;
        root.RegisterTask(TaskName, TaskXml(Path.Combine(previous, Program), DateTime.Now.AddMinutes(RollbackPlan.EveryMinutes)), createOrUpdate, null, null, serviceAccount);
        return (bool) root.GetTask(TaskName).Enabled;
    });

    private static void Unregister() => Scheduler(root =>
    {
        root.DeleteTask(TaskName, 0);
        return true;
    });

    private static bool Scheduler(Func<dynamic, bool> work)
    {
        if (Type.GetTypeFromProgID("Schedule.Service") is not { } type)
        {
            return false;
        }
        dynamic scheduler = Activator.CreateInstance(type);
        try
        {
            scheduler.Connect();
            return work(scheduler.GetFolder("\\"));
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false; // no such task to delete, or Windows refused
        }
        finally
        {
            Marshal.FinalReleaseComObject(scheduler);
        }
    }

    // One at a time: the task, and the client confirming or preparing. A file only SYSTEM and administrators can open, so nobody else can hold it. Null when another has it.
    private static IDisposable? Hold(TimeSpan wait)
    {
        var until = DateTime.UtcNow + wait;
        while (true)
        {
            try
            {
                return new FileStream(Folder.Kept("rollback.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                Thread.Sleep(250);
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    private static bool Expected(Exception e) => e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or COMException
        or System.Security.SecurityException or CryptographicException or System.ServiceProcess.TimeoutException;

    private const int DelayUntilReboot = 0x4;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string from, string? to, int flags);
}
