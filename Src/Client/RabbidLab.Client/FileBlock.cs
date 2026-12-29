using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

// the tests compile this too, and warn about Windows-only calls
#pragma warning disable CA1416

namespace RabbidLab.Client;

/// <summary>stops a file from being opened as a program, by anyone. It can still be read, moved and deleted</summary>
internal static class FileBlock
{
    private const uint ReadAttributes = 0x80;
    private const uint ReadPermissions = 0x20000;
    private const uint ChangePermissions = 0x40000;
    private const uint ShareAll = 1 | 2 | 4;
    private const uint OpenExisting = 3;
    private const uint DontFollowLinks = 0x200000;

    private static readonly FileSystemAccessRule NobodyStarts =
        new(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.ExecuteFile, AccessControlType.Deny);

    /// <summary>false when it's Windows' own, on a network share, or Windows refuses</summary>
    public static bool Block(string path) => !WatchFiles.WindowsOwn(path) && Change(path, security => security.AddAccessRule(NobodyStarts));

    public static bool Unblock(string path) => Change(path, security => security.RemoveAccessRuleSpecific(NobodyStarts));

    // everything goes through one handle, or somebody could swap the file for a link to another one in between
    private static bool Change(string path, Action<FileSecurity> change)
    {
        // as SYSTEM, opening a share signs this computer in to it
        if (path.StartsWith(@"\", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var handle = CreateFile(
                path, ReadAttributes | ReadPermissions | ChangePermissions, ShareAll, IntPtr.Zero, OpenExisting, DontFollowLinks, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                return false;
            }

            using var stream = new FileStream(handle, FileAccess.Read, 1);
            if (!IsThatFile(handle, path))
            {
                return false;
            }
            var security = stream.GetAccessControl();
            change(security);
            stream.SetAccessControl(security);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or PrivilegeNotHeldException)
        {
            return false;
        }
    }

    // a file with a second name could be a Windows file somebody linked to
    private static bool IsThatFile(SafeFileHandle handle, string path)
    {
        if (!GetFileInformationByHandle(handle, out var facts) || facts.Links != 1)
        {
            return false;
        }

        var name = new StringBuilder(1024);
        var length = GetFinalPathNameByHandle(handle, name, name.Capacity, 0);
        return length > 0
            && length < name.Capacity
            && string.Equals(name.ToString(), @"\\?\" + Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FileInformation
    {
        public uint Attributes;
        public long Created;
        public long Read;
        public long Written;
        public uint Volume;
        public uint SizeHigh;
        public uint SizeLow;
        public uint Links;
        public uint IndexHigh;
        public uint IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation facts);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder name, int size, uint flags);
}
