using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace RabbidLab.Client;

/// <summary>
/// runs programs as somebody signed in, in their session.
/// Their folders are only touched with their rights, a link in there could lead SYSTEM anywhere
/// </summary>
internal static class AsUser
{
    /// <summary>how a program ended</summary>
    public sealed class Ran
    {
        /// <summary>null when it was stopped, or never started</summary>
        public int? Exit { get; set; }

        /// <summary>it took too long and was stopped</summary>
        public bool Late { get; set; }

        /// <summary>why it didn't start</summary>
        public string? Error { get; set; }
    }

    /// <summary>somebody's sign-in, and where their folders are</summary>
    public sealed class Session : IDisposable
    {
        internal Session(IntPtr token)
        {
            Token = token;
            Variables = CreateEnvironmentBlock(out var block, token, inherit: false) ? block : IntPtr.Zero;

            var variables = ReadVariables(Variables);
            Profile = variables.TryGetValue("USERPROFILE", out var profile) ? profile : "";
            if (variables.TryGetValue("TEMP", out var temp) || variables.TryGetValue("TMP", out temp))
            {
                Temp = temp;
            }
        }

        internal IntPtr Token { get; private set; }

        /// <summary>zero when Windows wouldn't give them, a program then gets SYSTEM's</summary>
        internal IntPtr Variables { get; private set; }

        public string Profile { get; } = "";
        public string Temp { get; } = "";

        public void Dispose()
        {
            if (Variables != IntPtr.Zero)
            {
                DestroyEnvironmentBlock(Variables);
                Variables = IntPtr.Zero;
            }

            if (Token != IntPtr.Zero)
            {
                CloseHandle(Token);
                Token = IntPtr.Zero;
            }
        }
    }

    public static Session? Open(int session, out string? problem)
    {
        problem = null;
        if (!WTSQueryUserToken(session, out var token))
        {
            var error = Marshal.GetLastWin32Error();
            if (!OpenOwnToken(out token))
            {
                problem = $"Windows did not let the client act for that session: {Errors.OfWindows(error)}.";
                return null;
            }
        }

        var opened = new Session(token);
        if (opened.Profile.Length == 0 || opened.Temp.Length == 0)
        {
            opened.Dispose();
            problem = "Windows did not say where that person's folders are.";
            return null;
        }

        return opened;
    }

    /// <summary>does work with their rights and not SYSTEM's</summary>
    public static T As<T>(Session session, Func<T> work)
    {
        using var user = new WindowsIdentity(session.Token);
        return WindowsIdentity.RunImpersonated(user.AccessToken, work);
    }

    /// <summary>a file they made, null when it isn't there or is larger than it should be</summary>
    public static byte[]? ReadAtMost(string file, long most)
    {
        if (!File.Exists(file))
        {
            return null;
        }

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (stream.Length > most)
        {
            return null;
        }

        var bytes = new byte[stream.Length];
        var filled = 0;
        while (filled < bytes.Length)
        {
            var count = stream.Read(bytes, filled, bytes.Length - filled);
            if (count == 0)
            {
                return null;
            }

            filled += count;
        }

        return bytes;
    }

    /// <summary>runs a command line hidden and waits. Past the limit it's stopped, with everything it started</summary>
    public static Ran Run(Session session, string line, string folder, TimeSpan limit)
    {
        const int noWindow = 0x08000000;
        const uint timedOut = 0x102;
        const uint stillRunning = 259;

        if (!Create(session, line, folder, noWindow, out var process))
        {
            return new Ran { Error = $"Windows did not start the command as that person: {Errors.OfWindows(Marshal.GetLastWin32Error())}." };
        }

        try
        {
            if (WaitForSingleObject(process.Handle, (uint) limit.TotalMilliseconds) == timedOut)
            {
                WindowsTool.EndTree(process.Id, TimeSpan.FromSeconds(5));
                WaitForSingleObject(process.Handle, 5000);
                return new Ran { Late = true };
            }

            var hasEnded = GetExitCodeProcess(process.Handle, out var code) && code != stillRunning;
            return new Ran { Exit = hasEnded ? (int) code : null };
        }
        finally
        {
            Close(process);
        }
    }

    /// <summary>starts a program and leaves it running. Null when that worked, otherwise why not</summary>
    public static string? Start(Session session, string line, string folder)
    {
        if (!Create(session, line, folder, flags: 0, out var process))
        {
            return $"Windows did not start it as that person: {Errors.OfWindows(Marshal.GetLastWin32Error())}.";
        }

        Close(process);
        return null;
    }

    private static bool Create(Session session, string line, string folder, int flags, out ProcessInformation process)
    {
        const int unicodeVariables = 0x400;
        var startup = new StartupInformation
        {
            Size = Marshal.SizeOf(typeof(StartupInformation)),
            Desktop = @"winsta0\default",
        };
        return CreateProcessAsUser(
            session.Token,
            null,
            new StringBuilder(line),
            IntPtr.Zero,
            IntPtr.Zero,
            false,
            session.Variables == IntPtr.Zero ? flags : flags | unicodeVariables,
            session.Variables,
            folder,
            ref startup,
            out process);
    }

    private static void Close(ProcessInformation process)
    {
        CloseHandle(process.ThreadHandle);
        CloseHandle(process.Handle);
    }

    // NAME=value one after another, with an empty one at the end
    private static Dictionary<string, string> ReadVariables(IntPtr block)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (block == IntPtr.Zero)
        {
            return found;
        }

        var next = block;
        while (Marshal.PtrToStringUni(next) is { Length: > 0 } variable)
        {
            // Windows has a few that start with =, such as =C:=C:\Users
            var equals = variable.IndexOf('=', 1);
            if (equals > 0)
            {
                found[variable.Substring(0, equals)] = variable.Substring(equals + 1);
            }

            next = IntPtr.Add(next, (variable.Length + 1) * sizeof(char));
        }

        return found;
    }

#if DEBUG
    // a debug build isn't SYSTEM, so it acts as whoever runs it
    private static bool OpenOwnToken(out IntPtr token)
    {
        const int assignPrimary = 0x1;
        const int duplicate = 0x2;
        const int query = 0x8;
        const int all = 0xF01FF;
        const int impersonation = 2;
        const int primary = 1;

        token = IntPtr.Zero;
        if (!Folder.TryingOut || !OpenProcessToken(GetCurrentProcess(), duplicate | query | assignPrimary, out var own))
        {
            return false;
        }

        try
        {
            return DuplicateTokenEx(own, all, IntPtr.Zero, impersonation, primary, out token);
        }
        finally
        {
            CloseHandle(own);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(IntPtr token, int access, IntPtr attributes, int level, int type, out IntPtr copy);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
#else
    private static bool OpenOwnToken(out IntPtr token)
    {
        token = IntPtr.Zero;
        return false;
    }
#endif

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInformation
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int ColumnCount;
        public int RowCount;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2Size;
        public IntPtr Reserved2;
        public IntPtr Input;
        public IntPtr Output;
        public IntPtr Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Handle;
        public IntPtr ThreadHandle;
        public int Id;
        public int ThreadId;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQueryUserToken(int session, out IntPtr token);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(out IntPtr block, IntPtr token, [MarshalAs(UnmanagedType.Bool)] bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(IntPtr block);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUser(
        IntPtr token,
        string? application,
        StringBuilder commandLine,
        IntPtr processAttributes,
        IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inherit,
        int flags,
        IntPtr variables,
        string? folder,
        ref StartupInformation startup,
        out ProcessInformation process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint code);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
