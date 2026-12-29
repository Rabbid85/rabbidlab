using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Client;

/// <summary>New files on local disks, from the NTFS change journal, read every 2 seconds. Each program or script file created, renamed or written is checked against the watch list. Skips WinSxS, Windows Update downloads and recycle bins.</summary>
internal static class WatchArrivals
{
    private static readonly HashSet<string> Kinds = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".scr", ".com", ".sys", ".msi", ".ps1", ".psm1", ".bat", ".cmd", ".vbs", ".js", ".hta" };

    // Windows checks these before it runs them. A script is only read, blocking that file does nothing
    private static readonly HashSet<string> Opened = new(StringComparer.OrdinalIgnoreCase) { ".exe", ".dll", ".scr", ".com" };

    private static readonly BlockingCollection<string> Queue = new(new ConcurrentQueue<string>(), 5000);
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
    private static readonly string[] Left =
    {
        Windows + @"\WinSxS\", Windows + @"\servicing\", Windows + @"\SoftwareDistribution\", Windows + @"\assembly\", Windows + @"\Installer\",
        Folder.Data.TrimEnd('\\') + "\\",
    };

    private sealed class Volume : IDisposable
    {
        public string Root = "";
        public SafeFileHandle Handle = new(IntPtr.Zero, false);
        public ulong Journal;
        public long Next;

        public void Dispose() => Handle.Dispose();
    }

    /// <summary>Reads each fixed NTFS disk's change journal from where it stood, and queues the files worth a look.</summary>
    public static void Read(CancellationToken stop)
    {
        var volumes = new List<Volume>();
        var buffer = Marshal.AllocHGlobal(Size);
        try
        {
            var looked = DateTime.MinValue;
            while (!stop.IsCancellationRequested)
            {
                if (!Watch.Now.Arrive)
                {
                    Close(volumes);
                    stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(15));
                    continue;
                }
                // The disks there are, looked for again every five minutes: one that was added is read from then on.
                if (DateTime.UtcNow - looked > TimeSpan.FromMinutes(5))
                {
                    looked = DateTime.UtcNow;
                    Open(volumes);
                }
                foreach (var v in volumes.ToList())
                {
                    if (!Drain(v, buffer, stop))
                    {
                        v.Dispose();
                        volumes.Remove(v); // opened again at the next look
                    }
                }
                stop.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
            }
        }
        finally
        {
            Close(volumes);
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void Close(List<Volume> volumes)
    {
        foreach (var v in volumes)
        {
            v.Dispose();
        }
        volumes.Clear();
    }

    // Each fixed NTFS disk not open yet, from the journal's end: only what changes from now on is read.
    private static void Open(List<Volume> volumes)
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady || drive.DriveFormat != "NTFS" || volumes.Any(v => v.Root.Equals(drive.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                var handle = CreateFile(@"\\.\" + drive.Name.TrimEnd('\\'), 0x80000000, 7, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (handle.IsInvalid)
                {
                    handle.Dispose();
                    continue;
                }
                if (!DeviceIoControl(handle, QueryJournal, IntPtr.Zero, 0, out JournalData data, Marshal.SizeOf<JournalData>(), out _, IntPtr.Zero))
                {
                    handle.Dispose(); // no journal on this disk
                    continue;
                }
                volumes.Add(new Volume { Root = drive.Name, Handle = handle, Journal = data.Id, Next = data.NextUsn });
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // That disk isn't read.
            }
        }
    }

    // Reads everything new in the journal. False if the journal was deleted or recreated: reopen the volume.
    private static bool Drain(Volume v, IntPtr buffer, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            // Only once a file is closed, and only when it was made, renamed to this name, or written.
            var ask = new ReadJournal { Start = v.Next, Reasons = Made | RenamedTo | Written | Extended | Truncated | Closed, OnlyOnClose = 1, Journal = v.Journal };
            if (!DeviceIoControl(v.Handle, ReadJournalCode, ref ask, Marshal.SizeOf<ReadJournal>(), buffer, Size, out var got, IntPtr.Zero))
            {
                return false;
            }
            if (got <= 8)
            {
                return true; // nothing new
            }
            v.Next = Marshal.ReadInt64(buffer);
            var at = 8;
            while (at + 60 <= got)
            {
                var record = buffer + at;
                var length = Marshal.ReadInt32(record);
                if (length <= 0 || at + length > got)
                {
                    break;
                }
                // USN_RECORD_V2 (what NTFS writes): file reference, reason, directory flag, name.
                if (Marshal.ReadInt16(record, 4) == 2)
                {
                    var (reason, attributes) = ((uint) Marshal.ReadInt32(record, 40), (uint) Marshal.ReadInt32(record, 52));
                    var (nameLength, nameAt) = (Marshal.ReadInt16(record, 56), Marshal.ReadInt16(record, 58));
                    if ((attributes & 0x10) == 0 && (reason & (Made | RenamedTo | Written | Extended | Truncated)) != 0 && nameLength > 0 && nameAt + nameLength <= length)
                    {
                        var name = Marshal.PtrToStringUni(record + nameAt, nameLength / 2);
                        if (Kinds.Contains(System.IO.Path.GetExtension(name)) && PathOf(v, Marshal.ReadInt64(record, 8)) is { } path && !Left.Any(l => path.StartsWith(l, StringComparison.OrdinalIgnoreCase))
                            && path.IndexOf(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            Queue.TryAdd(path);
                        }
                    }
                }
                at += length;
            }
        }
        return true;
    }

    // Where a file is now, from its number in the journal; null when it is gone again.
    private static string? PathOf(Volume v, long file)
    {
        var id = new FileId { Size = Marshal.SizeOf<FileId>(), Type = 0, Id = file };
        using var handle = OpenFileById(v.Handle, ref id, 0, 7, IntPtr.Zero, 0x02000000);
        if (handle.IsInvalid)
        {
            return null;
        }
        var text = new StringBuilder(1024);
        var n = GetFinalPathNameByHandle(handle, text, text.Capacity, 0);
        if (n <= 0 || n >= text.Capacity)
        {
            return null;
        }
        var path = text.ToString();
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4) : path;
    }

    /// <summary>Checks each queued file against the list at the lowest thread priority.</summary>
    public static void Check(CancellationToken stop)
    {
        SetThreadPriority(GetCurrentThread(), 0x00010000); // background: its disk reads wait behind everyone else's
        try
        {
            var last = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Queue.GetConsumingEnumerable(stop))
            {
                var now = Watch.Now;
                if (!now.Arrive)
                {
                    continue;
                }
                // A file written in several goes shows up several times: one look every five seconds is enough.
                if (last.TryGetValue(path, out var when) && DateTime.UtcNow - when < TimeSpan.FromSeconds(5))
                {
                    continue;
                }
                if (last.Count > 2000)
                {
                    last.Clear();
                }
                last[path] = DateTime.UtcNow;
                try
                {
                    var name = System.IO.Path.GetFileName(path);
                    foreach (var program in now.Programs.Where(p => p.Arrive))
                    {
                        if (Watch.Hit(program, name, path, null, now, starting: false) is not { } way)
                        {
                            continue;
                        }
                        if (program.Allows(path, () => WatchFiles.HashOf(path, now.Need), null))
                        {
                            continue;
                        }
                        var hash = WatchFiles.HashOf(path, now.Need);
                        Watch.Report(new SeenReport
                        {
                            Program = program.Id, How = Watch.Arrived, Path = path, User = WatchFiles.Owner(path), Source = WatchFiles.Source(path),
                            Hash = hash, By = way.By, Value = way.Value,
                            FileBlocked = Opened.Contains(System.IO.Path.GetExtension(name)) && Watch.BlockFile(program, path, hash),
                        });
                        break;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or Win32Exception)
                {
                    // That one file isn't looked at.
                }
            }
        }
        finally
        {
            SetThreadPriority(GetCurrentThread(), 0x00020000);
        }
    }

    private const int Size = 64 * 1024;
    private const uint QueryJournal = 0x000900f4;
    private const uint ReadJournalCode = 0x000900bb;
    private const uint Written = 0x00000001;
    private const uint Extended = 0x00000002;
    private const uint Truncated = 0x00000004;
    private const uint Made = 0x00000100;
    private const uint RenamedTo = 0x00002000;
    private const uint Closed = 0x80000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct JournalData
    {
        public ulong Id;
        public long FirstUsn;
        public long NextUsn;
        public long LowestValidUsn;
        public long MaxUsn;
        public ulong MaximumSize;
        public ulong AllocationDelta;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReadJournal
    {
        public long Start;
        public uint Reasons;
        public uint OnlyOnClose;
        public ulong Timeout;
        public ulong BytesToWaitFor;
        public ulong Journal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileId
    {
        public int Size;
        public int Type;
        public long Id;
        public long Rest; // the id is as long as a GUID in Windows' own layout; a file's number fills half
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, int share, IntPtr security, int creation, int flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize, out JournalData output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref ReadJournal input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenFileById(SafeFileHandle volume, ref FileId id, uint access, int share, IntPtr security, int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, int size, int flags);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetThreadPriority(IntPtr thread, int priority);
}
