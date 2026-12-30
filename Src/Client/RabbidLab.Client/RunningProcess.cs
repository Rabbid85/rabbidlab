using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Client;

/// <summary>a running program, opened once so nobody else can turn up under the same id halfway</summary>
internal sealed class RunningProcess : IDisposable
{
    private const int ToTerminate = 0x0001;
    private const int ToQuery = 0x1000;
    private const int NoSuchProcess = 87;
    private const int CommandLineInformation = 60;
    private const int ToReadToken = 8;
    private const int LongestPath = 1024;
    private const int LongestCommandLine = 1024 * 1024;

    // Windows stops without these
    private static readonly HashSet<string> NeededNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "csrss.exe", "wininit.exe", "smss.exe", "services.exe", "lsass.exe", "winlogon.exe",
    };

    private readonly SafeProcessHandle handle;
    private readonly bool canEnd;
    private readonly bool isGone;

    private RunningProcess(SafeProcessHandle handle, bool canEnd, bool isGone)
    {
        this.handle = handle;
        this.canEnd = canEnd;
        this.isGone = isGone;
    }

    /// <summary>null when Windows won't say</summary>
    public string? Path
    {
        get
        {
            if (handle.IsInvalid)
            {
                return null;
            }

            var path = new StringBuilder(LongestPath);
            var length = path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString(0, length) : null;
        }
    }

    /// <summary>null before Windows 8.1, that doesn't tell</summary>
    public string? CommandLine
    {
        get
        {
            if (handle.IsInvalid)
            {
                return null;
            }

            NtQueryInformationProcess(handle, CommandLineInformation, IntPtr.Zero, 0, out var size);
            return size is > 0 and <= LongestCommandLine ? ReadCommandLine(size) : null;
        }
    }

    /// <summary>DOMAIN\name</summary>
    public string? Owner
    {
        get
        {
            if (handle.IsInvalid || !OpenProcessToken(handle, ToReadToken, out var token))
            {
                return null;
            }

            try
            {
                using var identity = new WindowsIdentity(token);
                return identity.User is { } sid ? AccountNames.Of(sid) : null;
            }
            catch (Exception e) when (e is ArgumentException or SecurityException or UnauthorizedAccessException)
            {
                return null;
            }
            finally
            {
                CloseHandle(token);
            }
        }
    }

    public static RunningProcess Open(int id, bool toEnd = false)
    {
        if (toEnd)
        {
            var withEnd = OpenProcess(ToQuery | ToTerminate, false, id);
            if (!withEnd.IsInvalid)
            {
                return new RunningProcess(withEnd, canEnd: true, isGone: false);
            }

            withEnd.Dispose();
        }

        var handle = OpenProcess(ToQuery, false, id);
        var error = Marshal.GetLastWin32Error();
        return new RunningProcess(handle, canEnd: false, isGone: handle.IsInvalid && error == NoSuchProcess);
    }

    public static bool IsNeeded(string name) => NeededNames.Contains(name);

    /// <summary>null when it ended, or why it didn't</summary>
    public string? End(string name)
    {
        if (IsNeeded(name) || IsCritical())
        {
            return "Windows needs this process to keep running.";
        }
        if (isGone)
        {
            return "It had already ended.";
        }
        if (!canEnd)
        {
            return "Windows protects this process.";
        }

        return TerminateProcess(handle, 1) ? null : new Win32Exception(Marshal.GetLastWin32Error()).Message;
    }

    public void Dispose() => handle.Dispose();

    private bool IsCritical()
    {
        try
        {
            return !handle.IsInvalid && IsProcessCritical(handle, out var isCritical) && isCritical;
        }
        catch (EntryPointNotFoundException)
        {
            // before Windows 8.1, only the names say it there
            return false;
        }
    }

    private string? ReadCommandLine(int size)
    {
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQueryInformationProcess(handle, CommandLineInformation, buffer, size, out _) != 0)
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

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle process, int code);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessCritical(SafeProcessHandle process, [MarshalAs(UnmanagedType.Bool)] out bool critical);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, int access, out IntPtr token);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        SafeProcessHandle process, int what, IntPtr buffer, int size, out int needed);
}
