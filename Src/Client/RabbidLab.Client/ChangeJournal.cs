using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Client;

/// <summary>what changed on one NTFS disk, Windows writes that down itself</summary>
internal sealed class ChangeJournal : IDisposable
{
    private const int BufferSize = 64 * 1024;

    // where things are in one entry, and in front of all of them
    private const int FirstEntry = 8;
    private const int SmallestEntry = 60;
    private const int VersionAt = 4;
    private const int FileAt = 8;
    private const int ReasonAt = 40;
    private const int AttributesAt = 52;
    private const int NameLengthAt = 56;
    private const int NameStartAt = 58;
    private const int NtfsVersion = 2;
    private const uint IsFolder = 0x10;

    private const uint Overwritten = 0x00000001;
    private const uint Extended = 0x00000002;
    private const uint Truncated = 0x00000004;
    private const uint Created = 0x00000100;
    private const uint RenamedTo = 0x00002000;
    private const uint Closed = 0x80000000;
    private const uint Changed = Created | RenamedTo | Overwritten | Extended | Truncated;

    private const uint QueryJournalCode = 0x000900f4;
    private const uint ReadJournalCode = 0x000900bb;
    private const uint AlsoFolders = 0x02000000;

    private readonly SafeFileHandle disk;
    private readonly ulong id;
    private readonly IntPtr buffer = Marshal.AllocHGlobal(BufferSize);
    private long next;
    private bool isDisposed;

    private ChangeJournal(string root, SafeFileHandle disk, JournalData journal)
    {
        Root = root;
        this.disk = disk;
        id = journal.Id;
        next = journal.NextEntry;
    }

    /// <summary>like C:\</summary>
    public string Root { get; }

    /// <summary>from now on, what changed before isn't read. Null when this disk has none</summary>
    public static ChangeJournal? Open(string root)
    {
        if (NativeFile.Open(@"\\.\" + root.TrimEnd('\\'), NativeFile.Read) is not { } disk)
        {
            return null;
        }
        if (!DeviceIoControl(
            disk, QueryJournalCode, IntPtr.Zero, 0, out JournalData journal, Marshal.SizeOf<JournalData>(), out _, IntPtr.Zero))
        {
            disk.Dispose();
            return null;
        }

        return new ChangeJournal(root, disk, journal);
    }

    /// <summary>adds the files with a name we want that changed since the last time. False when it has to be opened again</summary>
    public bool Read(Func<string, bool> isWanted, List<string> found)
    {
        while (true)
        {
            // only once a file is closed again
            var ask = new ReadJournal { Start = next, Reasons = Changed | Closed, OnlyOnClose = 1, Journal = id };
            if (!DeviceIoControl(
                disk, ReadJournalCode, ref ask, Marshal.SizeOf<ReadJournal>(), buffer, BufferSize, out var length, IntPtr.Zero))
            {
                return false;
            }
            if (length <= FirstEntry)
            {
                return true;
            }

            next = Marshal.ReadInt64(buffer);
            ReadEntries(length, isWanted, found);
        }
    }

    public void Dispose()
    {
        if (!isDisposed)
        {
            isDisposed = true;
            disk.Dispose();
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void ReadEntries(int length, Func<string, bool> isWanted, List<string> found)
    {
        var at = FirstEntry;
        while (at + SmallestEntry <= length)
        {
            var entry = buffer + at;
            var size = Marshal.ReadInt32(entry);
            if (size <= 0 || at + size > length)
            {
                return;
            }

            if (NameIn(entry, size) is { } name && isWanted(name) && PathOf(Marshal.ReadInt64(entry, FileAt)) is { } path)
            {
                found.Add(path);
            }

            at += size;
        }
    }

    // null for a folder, or when only something like its rights changed
    private static string? NameIn(IntPtr entry, int size)
    {
        var reason = (uint) Marshal.ReadInt32(entry, ReasonAt);
        var attributes = (uint) Marshal.ReadInt32(entry, AttributesAt);
        if (Marshal.ReadInt16(entry, VersionAt) != NtfsVersion || (attributes & IsFolder) != 0 || (reason & Changed) == 0)
        {
            return null;
        }

        var length = Marshal.ReadInt16(entry, NameLengthAt);
        var start = Marshal.ReadInt16(entry, NameStartAt);
        return length > 0 && start + length <= size ? Marshal.PtrToStringUni(entry + start, length / 2) : null;
    }

    // where it is now, null when it's gone again
    private string? PathOf(long file)
    {
        const int everything = 1 | 2 | 4;
        var number = new FileNumber { Size = Marshal.SizeOf<FileNumber>(), Number = file };
        using var opened = OpenFileById(disk, ref number, 0, everything, IntPtr.Zero, AlsoFolders);
        return opened.IsInvalid ? null : NativeFile.PathOf(opened);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JournalData
    {
        public ulong Id;
        public long FirstEntry;
        public long NextEntry;
        public long LowestValidEntry;
        public long LargestEntry;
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

    // Windows has room for a GUID there, a file's number takes half
    [StructLayout(LayoutKind.Sequential)]
    private struct FileNumber
    {
        public int Size;
        public int Type;
        public long Number;
        public long Rest;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint code,
        IntPtr input,
        int inputSize,
        out JournalData output,
        int outputSize,
        out int length,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint code,
        ref ReadJournal input,
        int inputSize,
        IntPtr output,
        int outputSize,
        out int length,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenFileById(
        SafeFileHandle disk, ref FileNumber file, uint access, int share, IntPtr security, uint flags);
}
