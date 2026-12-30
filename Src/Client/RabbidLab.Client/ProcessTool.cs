using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using RabbidLab.Shared;

namespace RabbidLab.Client;

/// <summary>lists the processes and ends one</summary>
internal static class ProcessTool
{
    private const int IdleId = 0;
    private const int SystemId = 4;
    private const string WindowsAccounts = @"NT AUTHORITY\";
    private static readonly CultureInfo Plain = CultureInfo.InvariantCulture;

    // Windows stops without these
    private static readonly string[] Vital =
    {
        "system",
        "registry",
        "smss",
        "csrss",
        "wininit",
        "winlogon",
        "services",
        "lsass",
        "memory compression",
        "secure system",
    };

    // CPU use is what a process used since the last list
    private static readonly object Gate = new();
    private static Dictionary<int, TimeSpan> lastTimes = new();
    private static DateTime lastRead;

    public static AccountAnswer List()
    {
        lock (Gate)
        {
            if (DateTime.UtcNow - lastRead > TimeSpan.FromSeconds(30))
            {
                lastTimes = ProcessorTimes();
                lastRead = DateTime.UtcNow;
                Thread.Sleep(500);
            }

            var now = DateTime.UtcNow;
            var seconds = Math.Max(0.1, (now - lastRead).TotalSeconds);
            var times = new Dictionary<int, TimeSpan>();
            var rows = new List<List<string>>();
            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    if (process.Id != IdleId)
                    {
                        rows.Add(Row(process, seconds, times));
                    }
                }
            }

            lastTimes = times;
            lastRead = now;
            return new AccountAnswer
            {
                Ok = true,
                Columns = new List<string> { "name", "pid", "user", "cpu", "memory", "path" },
                Rows = rows,
            };
        }
    }

    private static List<string> Row(Process process, double seconds, Dictionary<int, TimeSpan> times)
    {
        var used = 0.0;
        var memory = 0L;
        try
        {
            var time = process.TotalProcessorTime;
            times[process.Id] = time;
            if (lastTimes.TryGetValue(process.Id, out var before) && time >= before)
            {
                used = Math.Min(100, (time - before).TotalSeconds / seconds / Environment.ProcessorCount * 100);
            }

            memory = process.WorkingSet64;
        }
        catch (Exception e) when (IsGone(e))
        {
            // or one Windows keeps even from SYSTEM
        }

        using var running = RunningProcess.Open(process.Id);
        var path = running.Path;
        return new List<string>
        {
            NameOf(process, path),
            process.Id.ToString(Plain),
            OwnerOf(running),
            used.ToString("0.0", Plain),
            memory.ToString(Plain),
            path ?? "",
        };
    }

    private static Dictionary<int, TimeSpan> ProcessorTimes()
    {
        var times = new Dictionary<int, TimeSpan>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    times[process.Id] = process.TotalProcessorTime;
                }
                catch (Exception e) when (IsGone(e))
                {
                    // it doesn't get a number, then
                }
            }
        }

        return times;
    }

    private static bool IsGone(Exception e) => e is Win32Exception or InvalidOperationException or NotSupportedException;

    private static string NameOf(Process process, string? path)
    {
        if (path is not null)
        {
            return Path.GetFileName(path);
        }

        try
        {
            return process.Id == SystemId ? "System" : process.ProcessName + ".exe";
        }
        catch (InvalidOperationException)
        {
            return "";
        }
    }

    /// <summary>Name has the PID, Query the program and Started the time it has to match, Windows uses a PID again</summary>
    public static AccountAnswer End(AccountOrder order)
    {
        if (!int.TryParse(order.Name, NumberStyles.None, Plain, out var id) || id <= SystemId)
        {
            return AccountAnswer.Failed(order.Id, "That process cannot be ended.");
        }

        Process process;
        try
        {
            process = Process.GetProcessById(id);
        }
        catch (ArgumentException)
        {
            return NotRunning(order);
        }

        using (process)
        {
            if (!string.IsNullOrEmpty(order.Started) && Watch.StartedAt(process) != order.Started)
            {
                return NotRunning(order);
            }

            var name = NameOf(process, TrayStarter.Where(id));
            if (WhyNot(id, name, order.Query) is { } problem)
            {
                return AccountAnswer.Failed(order.Id, problem);
            }

            process.Kill();
            process.WaitForExit(5000);
            return new AccountAnswer { Ok = true, Detail = name };
        }
    }

    // null when it can be ended
    private static string? WhyNot(int id, string name, string? asked)
    {
        if (!string.Equals(name, asked, StringComparison.OrdinalIgnoreCase))
        {
            return $"Process {id} on {Machine.Name} is now {name}, not {asked}. Nothing was ended.";
        }

        using var client = Process.GetCurrentProcess();
        if (id == client.Id)
        {
            return "The client cannot end itself.";
        }

        var isVital = Vital.Contains(Path.GetFileNameWithoutExtension(name).ToLowerInvariant());
        return isVital ? $"Ending {name} would stop Windows on {Machine.Name}." : null;
    }

    private static AccountAnswer NotRunning(AccountOrder order)
    {
        if (order.Started is null)
        {
            return AccountAnswer.Failed(order.Id, $"The process is no longer running on {Machine.Name}.");
        }

        return new AccountAnswer { Ok = true, State = AccountAnswer.Gone };
    }

    // such as SYSTEM or CONTOSO\jsmith, empty when Windows won't say
    private static string OwnerOf(RunningProcess running)
    {
        var owner = running.Owner ?? "";
        var isWindows = owner.StartsWith(WindowsAccounts, StringComparison.OrdinalIgnoreCase);
        return isWindows ? owner.Substring(WindowsAccounts.Length) : owner;
    }
}
