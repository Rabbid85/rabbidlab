using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace RabbidLab.Client;

/// <summary>Runs a program as a signed-in user in their session, hidden, and waits. The service (SYSTEM) uses the user's token, as for the tray (TrayStarter.cs). Output goes to a file in the user's temp folder, not a pipe, and the service touches that folder only as the user (As).</summary>
internal static class AsUser
{
    /// <summary>How it went: whether it started, its exit code, whether it had to be stopped, and why it did not start.</summary>
    public sealed class Ran
    {
        public int? Exit;
        public bool Late;
        public string? Error;
    }

    /// <summary>What a person's session has of its own: the token to start programs with, and their folders.</summary>
    public sealed class Session : IDisposable
    {
        internal IntPtr Token;
        internal IntPtr Environment;
        public string Profile = "";
        public string Temp = "";

        public void Dispose()
        {
            if (Environment != IntPtr.Zero)
            {
                DestroyEnvironmentBlock(Environment);
                Environment = IntPtr.Zero;
            }
            if (Token != IntPtr.Zero)
            {
                CloseHandle(Token);
                Token = IntPtr.Zero;
            }
        }
    }

    /// <summary>Opens a signed-in person's session to start programs in, or says why it cannot.</summary>
    public static Session? Open(int session, out string? problem)
    {
        problem = null;
        if (!WTSQueryUserToken(session, out var token))
        {
            var error = Marshal.GetLastWin32Error();
            if (!StandIn(out token))
            {
                problem = $"Windows did not let the client act for that session: {new Win32Exception(error).Message.Trim().TrimEnd('.')}.";
                return null;
            }
        }
        var opened = new Session { Token = token };
        if (!CreateEnvironmentBlock(out opened.Environment, token, false))
        {
            opened.Environment = IntPtr.Zero;
        }
        var theirs = Read(opened.Environment);
        opened.Profile = theirs.TryGetValue("USERPROFILE", out var profile) ? profile : "";
        opened.Temp = theirs.TryGetValue("TEMP", out var temp) ? temp : theirs.TryGetValue("TMP", out var tmp) ? tmp : "";
        if (opened.Profile.Length == 0 || opened.Temp.Length == 0)
        {
            opened.Dispose();
            problem = "Windows did not say where that person's folders are.";
            return null;
        }
        return opened;
    }

    /// <summary>File work in that person's folders, done with their rights instead of SYSTEM's: a link they put there leads only where they could go anyway.</summary>
    public static T As<T>(Session session, Func<T> work)
    {
        using var them = new WindowsIdentity(session.Token);
        return WindowsIdentity.RunImpersonated(them.AccessToken, work);
    }

    /// <summary>A file read as that person (As), or null when it is not there or larger than most.</summary>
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
        var read = 0;
        while (read < bytes.Length && stream.Read(bytes, read, bytes.Length - read) is var n and > 0)
        {
            read += n;
        }
        return read == bytes.Length ? bytes : null;
    }

    /// <summary>Runs a command line as the user and waits up to the limit, then kills it and what it started.</summary>
    public static Ran Run(Session session, string line, string folder, TimeSpan limit)
    {
        const int unicodeEnvironment = 0x400;
        const int noWindow = 0x08000000;
        var startup = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfo)), Desktop = @"winsta0\default" };
        if (!CreateProcessAsUser(session.Token, null, new StringBuilder(line), IntPtr.Zero, IntPtr.Zero, false, noWindow | (session.Environment == IntPtr.Zero ? 0 : unicodeEnvironment),
                session.Environment, folder, ref startup, out var made))
        {
            return new Ran { Error = $"Windows did not start the command as that person: {new Win32Exception(Marshal.GetLastWin32Error()).Message.Trim().TrimEnd('.')}." };
        }
        try
        {
            const uint timedOut = 0x102;
            var late = WaitForSingleObject(made.Process, (uint) limit.TotalMilliseconds) == timedOut;
            if (late)
            {
                Stop(made.ProcessId);
                WaitForSingleObject(made.Process, 5000);
            }
            const uint stillActive = 259;
            return new Ran { Late = late, Exit = !late && GetExitCodeProcess(made.Process, out var code) && code != stillActive ? (int) code : null };
        }
        finally
        {
            CloseHandle(made.Thread);
            CloseHandle(made.Process);
        }
    }

    /// <summary>Starts a program as the user and leaves it running. Returns null, or why it failed.</summary>
    public static string? Start(Session session, string line, string folder)
    {
        const int unicodeEnvironment = 0x400;
        var startup = new StartupInfo { Size = Marshal.SizeOf(typeof(StartupInfo)), Desktop = @"winsta0\default" };
        if (!CreateProcessAsUser(session.Token, null, new StringBuilder(line), IntPtr.Zero, IntPtr.Zero, false, session.Environment == IntPtr.Zero ? 0 : unicodeEnvironment,
                session.Environment, folder, ref startup, out var made))
        {
            return $"Windows did not start it as that person: {new Win32Exception(Marshal.GetLastWin32Error()).Message.Trim().TrimEnd('.')}.";
        }
        CloseHandle(made.Thread);
        CloseHandle(made.Process);
        return null;
    }

    // The command and everything it started.
    private static void Stop(int pid)
    {
        try
        {
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            using var kill = Process.Start(new ProcessStartInfo(Path.Combine(system, "taskkill.exe"), $"/PID {pid} /T /F") { UseShellExecute = false, CreateNoWindow = true });
            kill?.WaitForExit(5000);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // Gone already.
        }
    }

    // An environment block as Windows makes it: NAME=value strings one after another, ended by an empty one.
    private static Dictionary<string, string> Read(IntPtr block)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var at = block; at != IntPtr.Zero;)
        {
            var entry = Marshal.PtrToStringUni(at);
            if (string.IsNullOrEmpty(entry))
            {
                break;
            }
            var equals = entry.IndexOf('=', 1);
            if (equals > 0)
            {
                found[entry.Substring(0, equals)] = entry.Substring(equals + 1);
            }
            at = IntPtr.Add(at, (entry.Length + 1) * 2);
        }
        return found;
    }

#if DEBUG
    // A debug build run from a dev folder uses its own token. Never in a release.
    private static bool StandIn(out IntPtr token)
    {
        const int duplicate = 0x2, query = 0x8, assignPrimary = 0x1, all = 0xF01FF;
        token = IntPtr.Zero;
        if (!Folder.TryingOut || !OpenProcessToken(GetCurrentProcess(), duplicate | query | assignPrimary, out var mine))
        {
            return false;
        }
        try
        {
            const int impersonation = 2, primary = 1;
            return DuplicateTokenEx(mine, all, IntPtr.Zero, impersonation, primary, out token);
        }
        finally
        {
            CloseHandle(mine);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(IntPtr token, int access, IntPtr attributes, int level, int type, out IntPtr made);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
#else
    private static bool StandIn(out IntPtr token)
    {
        token = IntPtr.Zero;
        return false;
    }
#endif

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2Size;
        public IntPtr Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQueryUserToken(int session, out IntPtr token);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessAsUser(IntPtr token, string? application, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        bool inherit, int flags, IntPtr environment, string? directory, ref StartupInfo startup, out ProcessInfo made);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint code);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
