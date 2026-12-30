using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>checks programs and scripts as they're put on a disk of this computer</summary>
internal static class WatchArrivals
{
    private const int MostWaiting = 5000;
    private const int MostRemembered = 2000;
    private const int BeginBackground = 0x00010000;
    private const int EndBackground = 0x00020000;

    private static readonly TimeSpan BetweenReads = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BetweenDiskLooks = TimeSpan.FromMinutes(5);

    // a file that's written in pieces shows up for every piece
    private static readonly TimeSpan SameAgain = TimeSpan.FromSeconds(5);

    private static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".scr", ".com", ".sys", ".msi", ".ps1", ".psm1", ".bat", ".cmd", ".vbs", ".js", ".hta",
    };

    // Windows checks these before it runs them. A script is only read, blocking that file does nothing
    private static readonly HashSet<string> Blockable = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".scr", ".com" };

    private static readonly AutoResetEvent Changed = new(false);
    private static readonly BlockingCollection<string> Waiting = new(MostWaiting);
    private static readonly string[] SkippedFolders = FindSkippedFolders();

    public static void LookAgain() => Changed.Set();

    public static void Listen(CancellationToken stop)
    {
        var journals = new List<ChangeJournal>();
        var nextDiskLook = DateTime.MinValue;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                if (!Watch.Now.LooksAtArrivals)
                {
                    Close(journals);
                    nextDiskLook = DateTime.MinValue;
                    WaitHandle.WaitAny(new[] { stop.WaitHandle, Changed });
                    continue;
                }

                if (DateTime.UtcNow >= nextDiskLook)
                {
                    nextDiskLook = DateTime.UtcNow + BetweenDiskLooks;
                    OpenNew(journals);
                }

                foreach (var journal in journals.ToList())
                {
                    if (!Read(journal))
                    {
                        journal.Dispose();
                        journals.Remove(journal);
                        nextDiskLook = DateTime.MinValue;
                    }
                }

                stop.WaitHandle.WaitOne(BetweenReads);
            }
        }
        finally
        {
            Close(journals);
        }
    }

    public static void Check(CancellationToken stop)
    {
        // everybody else's disk reads go first
        SetThreadPriority(GetCurrentThread(), BeginBackground);
        try
        {
            var lastChecked = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Waiting.GetConsumingEnumerable(stop))
            {
                if (Watch.Now.LooksAtArrivals && !WasJustChecked(path, lastChecked))
                {
                    TryCheck(path);
                }
            }
        }
        finally
        {
            SetThreadPriority(GetCurrentThread(), EndBackground);
        }
    }

    private static void Close(List<ChangeJournal> journals)
    {
        journals.ForEach(journal => journal.Dispose());
        journals.Clear();
    }

    private static void OpenNew(List<ChangeJournal> journals)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                var isOpen = journals.Any(journal => journal.Root.Equals(drive.Name, StringComparison.OrdinalIgnoreCase));
                if (isOpen || drive.DriveType != DriveType.Fixed || !drive.IsReady || drive.DriveFormat != "NTFS")
                {
                    continue;
                }

                if (ChangeJournal.Open(drive.Name) is { } opened)
                {
                    journals.Add(opened);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // that disk isn't followed
            }
        }
    }

    private static bool Read(ChangeJournal journal)
    {
        var found = new List<string>();
        var isRead = journal.Read(name => Kinds.Contains(Path.GetExtension(name)), found);
        foreach (var path in found.Where(path => !IsSkipped(path)))
        {
            Waiting.TryAdd(path);
        }

        return isRead;
    }

    // Windows' updates and our own files
    private static string[] FindSkippedFolders()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        return new[]
        {
            windows + @"\WinSxS\",
            windows + @"\servicing\",
            windows + @"\SoftwareDistribution\",
            windows + @"\assembly\",
            windows + @"\Installer\",
            Folder.Data.TrimEnd('\\') + "\\",
        };
    }

    private static bool IsSkipped(string path) =>
        path.IndexOf(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) >= 0
        || SkippedFolders.Any(folder => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase));

    private static bool WasJustChecked(string path, Dictionary<string, DateTime> lastChecked)
    {
        if (lastChecked.TryGetValue(path, out var last) && DateTime.UtcNow - last < SameAgain)
        {
            return true;
        }

        if (lastChecked.Count > MostRemembered)
        {
            lastChecked.Clear();
        }

        lastChecked[path] = DateTime.UtcNow;
        return false;
    }

    private static void TryCheck(string path)
    {
        try
        {
            Check(path);
        }
        catch (Exception e) when (e
            is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException
            or Win32Exception)
        {
            // only that one is left out
        }
    }

    private static void Check(string path)
    {
        var now = Watch.Now;
        var file = new WatchedFile(Path.GetFileName(path), path, now.Need);
        foreach (var program in now.AtArrival)
        {
            if (file.Find(program) is not { } way || program.Allows(path, () => file.Hash, null))
            {
                continue;
            }

            WatchReports.Add(new SeenReport
            {
                Program = program.Id,
                How = SeenReport.Arrived,
                Path = path,
                User = FileOrigin.Owner(path),
                Source = FileOrigin.Source(path),
                Hash = file.Hash,
                By = way.By,
                Value = way.Value,
                FileBlocked = Blockable.Contains(Path.GetExtension(path)) && Watch.BlockFile(program, file),
            });
            return;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadPriority(IntPtr thread, int priority);
}
