using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Threading;

namespace RabbidLab.Client;

/// <summary>keeps a tray icon up for everybody who's signed in</summary>
internal static class TrayStarter
{
    private const int LongestKill = 3000;

    private static readonly TimeSpan LongestLeave = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan UpdateTakes = TimeSpan.FromMinutes(2);

    // an icon from before an update starts the new one and leaves by itself
    private static readonly TimeSpan OldMayStay = TimeSpan.FromSeconds(20);
    private static readonly Dictionary<int, DateTime> OldSince = new();

    private static DateTime holdUntil = DateTime.MinValue;

    /// <summary>before an update, or the installer waits for the icons and then wants a restart</summary>
    public static void StepAside()
    {
        holdUntil = DateTime.UtcNow + UpdateTakes;
        var name = Path.GetFileNameWithoutExtension(typeof(TrayStarter).Assembly.Location);
        foreach (var session in SessionsWith(name))
        {
            AskToLeave(session);
        }

        // the update goes ahead either way
        var until = DateTime.UtcNow + LongestLeave;
        while (DateTime.UtcNow < until && SessionsWith(name).Count > 0)
        {
            Thread.Sleep(100);
        }
    }

    public static void Ensure()
    {
        if (Settings.Read().Quiet || DateTime.UtcNow < holdUntil)
        {
            return;
        }

        string program;
        string installed;
        using (var service = Process.GetCurrentProcess())
        {
            program = service.MainModule.FileName;

            // an installer can move the file while it runs, Windows knows where it is now
            installed = Where(service.Id) ?? program;
        }

        var sessions = Machine.Sessions();
        var withIcon = FindIcons(sessions, Path.GetFileNameWithoutExtension(program), installed);
        foreach (var session in sessions.Where(session => !withIcon.Contains(session)))
        {
            Start(session, program);
        }
    }

    /// <summary>where the program of this process is now, null when Windows won't say</summary>
    internal static string? Where(int id)
    {
        using var process = RunningProcess.Open(id);
        return process.Path;
    }

    // not the service's own
    private static HashSet<int> SessionsWith(string name)
    {
        var sessions = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                if (process.SessionId != 0)
                {
                    sessions.Add(process.SessionId);
                }
            }
        }

        return sessions;
    }

    private static void AskToLeave(int session)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting($@"Session\{session}\{Tray.LeaveName}", EventWaitHandleRights.Modify, out var leave))
            {
                leave.Set();
                leave.Dispose();
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // it stays, and the installer waits for the file
        }
    }

    private static HashSet<int> FindIcons(List<int> sessions, string name, string installed)
    {
        var withIcon = new HashSet<int>();
        var old = new HashSet<int>();
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                if (!sessions.Contains(process.SessionId))
                {
                    continue;
                }

                var isOld = Where(process.Id) is { } path && !string.Equals(path, installed, StringComparison.OrdinalIgnoreCase);
                if (isOld)
                {
                    old.Add(process.Id);
                }
                if (!isOld || MayStay(process.Id))
                {
                    withIcon.Add(process.SessionId);
                }
                else
                {
                    End(process);
                }
            }
        }

        // another program can get the same id later
        foreach (var id in OldSince.Keys.Where(id => !old.Contains(id)).ToList())
        {
            OldSince.Remove(id);
        }

        return withIcon;
    }

    private static bool MayStay(int id)
    {
        if (!OldSince.TryGetValue(id, out var since))
        {
            since = DateTime.UtcNow;
            OldSince[id] = since;
        }

        return DateTime.UtcNow - since < OldMayStay;
    }

    private static void End(Process process)
    {
        try
        {
            process.Kill();
            process.WaitForExit(LongestKill);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // it's gone already, or the next round tries again
        }
    }

    private static void Start(int session, string program)
    {
        using var person = AsUser.Open(session, out _);
        if (person is not null)
        {
            AsUser.Start(person, $"\"{program}\" --tray", Path.GetDirectoryName(program)!);
        }
    }
}
