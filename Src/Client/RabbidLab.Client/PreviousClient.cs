using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.ServiceProcess;

namespace RabbidLab.Client;

/// <summary>the client from before an update, kept next to the installed one: application control lets it run there</summary>
internal static class PreviousClient
{
    private const string Program = "RabbidLab-Client.exe";
    private const string FolderName = "Previous";
    private const int DelayUntilReboot = 0x4;
    private static readonly string[] Programs = { Program, GuardService.Program };
    private static readonly string[] Services = { GuardService.Name, ClientService.Name };

    /// <summary>the kept program of a client installed in this folder</summary>
    public static string ProgramIn(string folder) => Path.Combine(folder, FolderName, Program);

    public static bool IsKept(string folder) => File.Exists(ProgramIn(folder));

    public static bool Runs(string folder)
    {
        using var copy = WindowsTool.Start(ProgramIn(folder), $"{Rollback.Argument} {Rollback.Try}");
        if (copy.WaitForExit(60000))
        {
            return copy.ExitCode == 0;
        }

        // or it holds the folder that gets deleted next
        WindowsTool.Kill(copy);
        copy.WaitForExit(5000);
        return false;
    }

    /// <summary>version of the client installed there now, null when it's gone</summary>
    public static string? VersionIn(string folder)
    {
        var program = Path.Combine(folder, Program);
        if (!File.Exists(program))
        {
            return null;
        }

        var version = FileVersionInfo.GetVersionInfo(program);
        return $"{version.FileMajorPart}.{version.FileMinorPart}.{version.FileBuildPart}";
    }

    /// <summary>copies the installed client and compares every file, throws when one came out different</summary>
    public static void Keep(string folder)
    {
        var kept = Path.Combine(folder, FolderName);
        var copy = kept + ".new";
        foreach (var old in new[] { copy, kept })
        {
            if (Directory.Exists(old))
            {
                Directory.Delete(old, recursive: true);
            }
        }

        Directory.CreateDirectory(copy);
        foreach (var file in Directory.GetFiles(folder))
        {
            var to = Path.Combine(copy, Path.GetFileName(file));
            File.Copy(file, to);
            if (!Hash(file).SequenceEqual(Hash(to)))
            {
                throw new IOException($"{Path.GetFileName(file)} was not copied correctly");
            }
        }

        Directory.Move(copy, kept);
    }

    private static byte[] Hash(string file)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(file);
        return sha.ComputeHash(stream);
    }

    public static void Delete(string folder)
    {
        foreach (var name in new[] { FolderName, FolderName + ".new" })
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
            catch (Exception e) when (Errors.IsNoAccess(e))
            {
                // the task runs from in there. Gone after a restart, or with the next update
                foreach (var file in Directory.GetFiles(kept))
                {
                    MoveFileEx(file, null, DelayUntilReboot);
                }

                MoveFileEx(kept, null, DelayUntilReboot);
            }
        }
    }

    public static void StopCurrent(string folder)
    {
        foreach (var name in Services.Where(name => Keeper.StateOf(name) is not null))
        {
            // Windows starts a service again seconds after its process ends
            Sc($"config {name} start= disabled");
            Stop(name);
        }

        EndProcesses(folder);
    }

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
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or System.ServiceProcess.TimeoutException)
        {
            // its process is ended next
        }
    }

    // services that didn't stop, and the tray icons. Not the kept copy, that's the one running this
    private static void EndProcesses(string folder)
    {
        foreach (var process in Programs.SelectMany(program => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(program))))
        {
            using (process)
            {
                try
                {
                    var path = TrayStarter.Where(process.Id);
                    if (Programs.Any(program => string.Equals(path, Path.Combine(folder, program), StringComparison.OrdinalIgnoreCase)))
                    {
                        process.Kill();
                        process.WaitForExit(10000);
                    }
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                    // gone already
                }
            }
        }
    }

    public static void PutBack(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(Path.Combine(folder, FolderName)))
        {
            Replace(file, Path.Combine(folder, Path.GetFileName(file)));
        }
    }

    // a file in use can be renamed, but not written over
    private static void Replace(string from, string to)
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
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // still open somewhere, but nothing starts it anymore
        }
    }

    public static void StartServices(string folder)
    {
        var program = Path.Combine(folder, Program);
        var guard = Path.Combine(folder, GuardService.Program);
        SetUp(
            ClientService.Name,
            "Rabbid Lab Client",
            "Connects this computer to the Rabbid Lab server for management.",
            program,
            "--service");
        SetUp(
            GuardService.Name,
            "Rabbid Lab Client Guard",
            "Keeps the Rabbid Lab Client service running on this computer.",
            guard,
            "--guard");
        foreach (var name in Services.Reverse())
        {
            using var service = new ServiceController(name);
            if (service.Status == ServiceControllerStatus.Stopped)
            {
                service.Start();
            }
        }
    }

    // the update could have removed it
    private static void SetUp(string name, string displayName, string description, string program, string argument)
    {
        if (Keeper.StateOf(name) is null)
        {
            Sc($"create {name} binPath= \"\\\"{program}\\\" {argument}\" start= auto DisplayName= \"{displayName}\"");
            Sc($"description {name} \"{description}\"");
        }
        else
        {
            Sc($"config {name} start= auto");
        }
    }

    private static void Sc(string arguments)
    {
        WindowsTool.Run("sc.exe", arguments, TimeSpan.FromSeconds(30));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string from, string? to, int flags);
}
