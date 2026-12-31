using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>looks for the server's watched programs, as they start, get installed or arrive as a file</summary>
internal static class Watch
{
    private static readonly TimeSpan AfterFailure = TimeSpan.FromMinutes(1);
    private static readonly WatchBlocked BlockedFiles = new(Folder.Kept("watch-blocked.json"));

    private static volatile WatchPlan plan = WatchPlan.None;
    private static bool isSaved = true;

    public static WatchPlan Now => plan;

    public static int OwnId { get; } = OwnProcess(process => process.Id);
    private static string OwnProgram { get; } = OwnProcess(process => process.MainModule?.FileName ?? "");
    private static string OwnFolder => Path.GetDirectoryName(OwnProgram) ?? "";

    // kept, so a computer that restarts away from its server still looks
    private static string ListFile => Folder.Kept("watch.json");

    /// <summary>our window, tray icon and guard. By full path, so another program with the same name is still looked at</summary>
    public static bool IsOwnProgram(string? path) =>
        string.Equals(path, OwnProgram, StringComparison.OrdinalIgnoreCase)
        || string.Equals(path, Path.Combine(OwnFolder, GuardService.Program), StringComparison.OrdinalIgnoreCase);

    /// <summary>after a check-in, null when the server sent no list</summary>
    public static void Follow(WatchList? list)
    {
        var next = WatchPlan.Of(list);
        if (!next.IsSameAs(plan))
        {
            Use(next);
            isSaved = false;
            WatchStarts.LookAgain();
            WatchInstalls.LookAgain();
            WatchArrivals.LookAgain();
        }

        // one that couldn't be saved is tried again at the next check-in
        if (!isSaved)
        {
            isSaved = TrySave(next, list);
        }
    }

    /// <summary>runs with the service. Everything that looks has its own thread, and one that fails starts again</summary>
    public static async Task Listen(CancellationToken stop)
    {
        if (JsonFile.TryRead<WatchList>(ListFile) is { } kept)
        {
            Use(WatchPlan.Of(kept));
        }

        WatchReports.Load();
        Start("starts", WatchStarts.Listen, ThreadPriority.Normal, stop);
        Start("started", WatchStarts.Check, ThreadPriority.Normal, stop);
        Start("installs", WatchInstalls.Listen, ThreadPriority.BelowNormal, stop);
        Start("arrivals", WatchArrivals.Listen, ThreadPriority.BelowNormal, stop);
        Start("arrived", WatchArrivals.Check, ThreadPriority.Lowest, stop);
        await WatchReports.Send(stop).ConfigureAwait(false);
    }

    /// <summary>so it can't be started again. Not for a word in a command, that file is PowerShell</summary>
    public static bool BlockFile(WatchProgram program, WatchedFile file)
    {
        if (!program.End || file.Path is not { } path)
        {
            return false;
        }

        var isOurs = path.StartsWith(OwnFolder + @"\", StringComparison.OrdinalIgnoreCase);
        return !isOurs && BlockedFiles.Block(new BlockedFile { Program = program.Id, Path = path, Hash = file.Hash });
    }

    /// <summary>the client is uninstalled, or on its own for too long: nothing stays blocked</summary>
    public static void LetGo() => BlockedFiles.Keep(_ => false);

    /// <summary>tells it from another one that got the same id later</summary>
    public static string? StartedAt(Process process)
    {
        try
        {
            return process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    private static void Use(WatchPlan next)
    {
        plan = next;
        BlockedFiles.Keep(StaysBlocked);
    }

    private static bool TrySave(WatchPlan next, WatchList? list)
    {
        if (!ReferenceEquals(next, WatchPlan.None))
        {
            return JsonFile.TryWrite(ListFile, list!);
        }

        try
        {
            File.Delete(ListFile);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // until it's allowed, off the list, or no longer matched
    private static bool StaysBlocked(BlockedFile blocked)
    {
        var now = plan;
        if (!File.Exists(blocked.Path))
        {
            return false;
        }

        var file = new WatchedFile(Path.GetFileName(blocked.Path), blocked.Path, now.Need);
        return now.Programs.Any(program =>
            program.Id == blocked.Program
            && program.End
            && (program.Start || program.Arrive)
            && !program.Allows(blocked.Path, () => blocked.Hash, null)
            && (file.Find(program) is not null || file.IsClosedToUs));
    }

    private static void Start(string name, Action<CancellationToken> work, ThreadPriority priority, CancellationToken stop)
    {
        var thread = new Thread(() => KeepRunning(name, work, stop))
        {
            IsBackground = true,
            Name = "Watch " + name,
            Priority = priority,
        };
        thread.Start();
    }

    private static void KeepRunning(string name, Action<CancellationToken> work, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                work(stop);
            }
            catch (OperationCanceledException)
            {
                // the service stops
            }
            catch (Exception e)
            {
                // whatever it was, the service goes on
                TryNote($"Watching for programs ({name}) stopped and starts again in a minute: {e.Message}");
            }

            stop.WaitHandle.WaitOne(AfterFailure);
        }
    }

    private static void TryNote(string problem)
    {
        try
        {
            Problems.Note("watch", problem);
        }
        catch (Exception)
        {
            // on a thread of its own this would end the service
        }
    }

    private static T OwnProcess<T>(Func<Process, T> ask)
    {
        using var process = Process.GetCurrentProcess();
        return ask(process);
    }
}
