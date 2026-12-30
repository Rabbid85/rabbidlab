using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;

namespace RabbidLab.Setup;

/// <summary>unpacks the console from this exe into the program folder</summary>
internal static class ProgramFiles
{
    private const string Copying = "Copying program files";

    public static void Install(string folder, SetupLog log)
    {
        using var payload = Payload.Program()
            ?? throw new InvalidOperationException("This copy of Setup does not contain the Rabbid Lab program files, and might be incomplete or damaged. Download Setup again from the Rabbid Lab releases on GitHub.");

        var swap = new FileSwap(folder, log.Write);
        try
        {
            AddProgram(swap, payload, log);
            AddDocument(swap, "LICENSE.txt", ProgramFolder.License(folder));
            AddDocument(swap, "notice.txt", ProgramFolder.Notice(folder));
            AddSetup(swap, folder);
        }
        catch (Exception)
        {
            swap.Cancel();
            throw;
        }

        swap.Commit();
        log.Write($"Copied {payload.Entries.Count(IsFile)} files to {folder}.");
    }

    /// <summary>ends an old Setup window or shortcut opener still running from the folder, it would lock its files</summary>
    public static void EndRunningCopies(string folder, SetupLog log)
    {
        var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var self = Process.GetCurrentProcess().Id;
        foreach (var process in Process.GetProcessesByName("RabbidLab.Server").Concat(Process.GetProcessesByName("RabbidLab-Setup")))
        {
            try
            {
                if (process.Id != self && process.MainModule.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    log.Write($"Ending {process.ProcessName} (process {process.Id}), which was still running from {folder}.");
                    process.Kill();
                    process.WaitForExit(10000);
                }
            }
            catch (Exception)
            {
                // closed by itself, or not ours to look at
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    private static void AddProgram(FileSwap swap, ZipArchive payload, SetupLog log)
    {
        var files = payload.Entries.Where(IsFile).ToList();
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            swap.Add(file.FullName, path => file.ExtractToFile(path, overwrite: true));
            if (i % 10 == 0)
            {
                log.Progress(Copying, 0.05 + 0.65 * i / files.Count);
            }
        }
    }

    private static bool IsFile(ZipArchiveEntry entry) => entry.Name.Length > 0;

    private static void AddDocument(FileSwap swap, string name, string target)
    {
        swap.Add(Path.GetFileName(target), path =>
        {
            using var document = Payload.Open(name);
            using var file = File.Create(path);
            document.CopyTo(file);
        });
    }

    private static void AddSetup(FileSwap swap, string folder)
    {
        var running = Assembly.GetExecutingAssembly().Location;
        var kept = ProgramFolder.Setup(folder);
        if (!string.Equals(Path.GetFullPath(running), Path.GetFullPath(kept), StringComparison.OrdinalIgnoreCase))
        {
            swap.Add(@"Setup\RabbidLab-Setup.exe", path => File.Copy(running, path, overwrite: true));
        }
    }
}
