using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace RabbidLab.Client;

/// <summary>checks the installed apps, each one is told once until it's gone</summary>
internal static class WatchInstalls
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly RegistryView[] BothViews = { RegistryView.Registry64, RegistryView.Registry32 };

    // Windows doesn't tell about an install for one person, so those are looked up
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromMinutes(5);

    // an installer writes its entry in pieces
    private static readonly TimeSpan InstallerWrites = TimeSpan.FromSeconds(20);

    private static readonly AutoResetEvent Changed = new(false);

    private static string ToldFile => Folder.Kept("watch-installed.json");

    public static void LookAgain() => Changed.Set();

    public static void Listen(CancellationToken stop)
    {
        var keys = new List<FollowedKey>();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var now = Watch.Now;
                if (!now.LooksAtInstalls)
                {
                    Close(keys);
                    WaitHandle.WaitAny(new[] { stop.WaitHandle, Changed });
                    continue;
                }

                if (keys.Count == 0)
                {
                    keys.AddRange(OpenKeys());
                }

                // before the look, so nothing falls in between
                keys.ForEach(key => key.Follow());
                Look(now);
                if (WaitForChange(keys, stop))
                {
                    stop.WaitHandle.WaitOne(InstallerWrites);
                }
            }
        }
        finally
        {
            Close(keys);
        }
    }

    // true when something was installed or removed
    private static bool WaitForChange(List<FollowedKey> keys, CancellationToken stop)
    {
        var events = new List<WaitHandle> { stop.WaitHandle, Changed };
        var firstKey = events.Count;
        events.AddRange(keys.Select(key => key.HasChanged));
        var woken = WaitHandle.WaitAny(events.ToArray(), BetweenLooks);
        return woken != WaitHandle.WaitTimeout && woken >= firstKey;
    }

    private static void Close(List<FollowedKey> keys)
    {
        keys.ForEach(key => key.Dispose());
        keys.Clear();
    }

    private static IEnumerable<FollowedKey> OpenKeys()
    {
        foreach (var view in BothViews)
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            if (machine.OpenSubKey(UninstallKey) is { } key)
            {
                yield return new FollowedKey(key);
            }
        }
    }

    private static void Look(WatchPlan now)
    {
        if (ReadInstalled() is not { } installed)
        {
            return;
        }

        var toldBefore = JsonFile.TryRead<List<string>>(ToldFile) ?? new List<string>();
        var told = new HashSet<string>(toldBefore, StringComparer.OrdinalIgnoreCase);
        var before = told.Count;

        // when it's gone or off the list it's forgotten, so it's told again when it comes back
        var forgotten = told.RemoveWhere(entry => entry.Split('\n') is not { Length: 2 } parts
            || !installed.ContainsKey(parts[1])
            || now.AtInstall.All(program => program.Id != parts[0]));
        foreach (var program in now.AtInstall)
        {
            foreach (var app in installed)
            {
                if (Find(program, app.Key, app.Value) is { } way
                    && !program.Allows(app.Key, () => null, null)
                    && told.Add(program.Id + "\n" + app.Key))
                {
                    WatchReports.Add(new SeenReport
                    {
                        Program = program.Id,
                        How = SeenReport.Installed,
                        Path = app.Key,
                        User = Machine.Users(),
                        By = way.By,
                        Value = way.Value,
                    });
                }
            }
        }

        if (forgotten > 0 || told.Count != before)
        {
            JsonFile.TryWrite(ToldFile, told.ToList());
        }
    }

    private static WatchWay? Find(WatchProgram program, string product, string? publisher) => program.Matches.FirstOrDefault(way =>
        (way.By == WatchWay.Product && WatchFiles.Like(way.Value, product))
        || (way.By == WatchWay.Publisher && WatchFiles.Like(way.Value, publisher)));

    // names with their publisher, null when not all of it could be read
    private static Dictionary<string, string?>? ReadInstalled()
    {
        var installed = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var view in BothViews)
            {
                using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                AddFrom(machine, UninstallKey, installed);
            }

            using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
            foreach (var person in users.GetSubKeyNames().Where(IsPerson))
            {
                AddFrom(users, person + "\\" + UninstallKey, installed);
            }

            return installed;
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            return null;
        }
    }

    private static bool IsPerson(string sid) =>
        sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !sid.EndsWith("_Classes", StringComparison.Ordinal);

    private static void AddFrom(RegistryKey root, string path, Dictionary<string, string?> installed)
    {
        using var list = root.OpenSubKey(path);
        foreach (var name in list?.GetSubKeyNames() ?? Array.Empty<string>())
        {
            try
            {
                using var app = list!.OpenSubKey(name);
                if (app?.GetValue("DisplayName") is string title && !string.IsNullOrWhiteSpace(title))
                {
                    installed[title.Trim()] = app.GetValue("Publisher") as string;
                }
            }
            catch (Exception e) when (IsUnreadable(e))
            {
                // only that one is left out
            }
        }
    }

    private static bool IsUnreadable(Exception e) => e is SecurityException or UnauthorizedAccessException or IOException;

    /// <summary>a registry key Windows tells us about when something below it changes</summary>
    private sealed class FollowedKey : IDisposable
    {
        private const int NamesAndValues = 1 | 4;

        private readonly RegistryKey key;

        public FollowedKey(RegistryKey key)
        {
            this.key = key;
        }

        // set at first, so it's asked for the first time too
        public ManualResetEvent HasChanged { get; } = new(true);

        /// <summary>Windows tells once for every time it's asked</summary>
        public void Follow()
        {
            if (HasChanged.WaitOne(0))
            {
                HasChanged.Reset();
                RegNotifyChangeKeyValue(key.Handle, true, NamesAndValues, HasChanged.SafeWaitHandle, true);
            }
        }

        public void Dispose()
        {
            // closing the key signals the event, so that one goes last
            key.Dispose();
            HasChanged.Dispose();
        }

        [DllImport("advapi32.dll")]
        private static extern int RegNotifyChangeKeyValue(
            SafeRegistryHandle key,
            [MarshalAs(UnmanagedType.Bool)] bool withSubkeys,
            int what,
            SafeWaitHandle changed,
            [MarshalAs(UnmanagedType.Bool)] bool isAsynchronous);
    }
}
