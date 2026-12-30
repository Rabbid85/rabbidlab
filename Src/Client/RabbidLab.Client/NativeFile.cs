using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Client;

/// <summary>opens what .NET Framework won't, like a disk, a second stream or a link itself</summary>
internal static class NativeFile
{
    public const uint Read = 0x80000000;

    private const string LongPathPrefix = @"\\?\";
    private const int LongestPath = 1024;
    private const int OpenExisting = 3;

    /// <summary>null when Windows says no</summary>
    public static SafeFileHandle? Open(string path, uint access, uint flags = 0)
    {
        const FileShare everything = FileShare.ReadWrite | FileShare.Delete;
        var file = CreateFile(path, access, everything, IntPtr.Zero, OpenExisting, flags, IntPtr.Zero);
        if (!file.IsInvalid)
        {
            return file;
        }

        file.Dispose();
        return null;
    }

    /// <summary>where it really is, links followed</summary>
    public static string? PathOf(SafeFileHandle file)
    {
        var text = new StringBuilder(LongestPath);
        var length = GetFinalPathNameByHandle(file, text, text.Capacity, 0);
        if (length <= 0 || length >= text.Capacity)
        {
            return null;
        }

        var path = text.ToString();
        return path.StartsWith(LongPathPrefix, StringComparison.Ordinal) ? path.Substring(LongPathPrefix.Length) : path;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string path, uint access, FileShare share, IntPtr security, int mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, int size, uint flags);
}
