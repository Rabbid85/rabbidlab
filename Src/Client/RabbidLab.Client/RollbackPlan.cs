using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RabbidLab.Client;

/// <summary>What the rollback task does when it runs.</summary>
internal enum RollbackStep
{
    /// <summary>Nothing yet.</summary>
    Wait,

    /// <summary>The new client could have checked in by now and hasn't: one more look counted.</summary>
    Count,

    /// <summary>Put the previous client back.</summary>
    RollBack,

    /// <summary>No rollback is needed any more: the task and the kept client are removed.</summary>
    Done,
}

/// <summary>An update that hasn't been confirmed: the version before it and what is needed to go back to it. Kept as key=value lines.</summary>
internal sealed class RollbackState
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";

    /// <summary>The folder the client is installed in.</summary>
    public string Folder { get; set; } = "";

    /// <summary>The server's address and key as they were, so a client that lost them can't stop the rollback.</summary>
    public string? Server { get; set; }
    public string? Fingerprint { get; set; }

    public DateTime Made { get; set; }

    /// <summary>How many times the new client could have checked in and hadn't, and when that was last counted.</summary>
    public int Looks { get; set; }
    public DateTime? Looked { get; set; }

    /// <summary>The rollback has started. Stays set until the previous client has checked in, so one cut short is done again.</summary>
    public bool Back { get; set; }

    public override string ToString() => string.Join("\r\n", new[]
    {
        $"from={From}", $"to={To}", $"folder={Folder}", $"server={Server}", $"fingerprint={Fingerprint}", $"made={When(Made)}", $"looks={Looks.ToString(CultureInfo.InvariantCulture)}",
        $"looked={(Looked is { } at ? When(at) : "")}", $"back={(Back ? "yes" : "no")}",
    });

    /// <summary>Null when it isn't whole: the versions and the folder have to be there.</summary>
    public static RollbackState? Parse(string text)
    {
        var values = new Dictionary<string, string>();
        foreach (var line in text.Split('\n'))
        {
            var at = line.IndexOf('=');
            if (at > 0)
            {
                values[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
            }
        }
        string? Of(string key) => values.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
        DateTime? Time(string key) => DateTime.TryParse(Of(key), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToUniversalTime() : (DateTime?) null;
        if (Of("from") is not { } from || Of("to") is not { } to || Of("folder") is not { } folder || !Version.TryParse(from, out _) || !Version.TryParse(to, out _))
        {
            return null;
        }
        return new RollbackState
        {
            From = from, To = to, Folder = folder, Server = Of("server"), Fingerprint = Of("fingerprint"), Made = Time("made") ?? DateTime.MinValue,
            Looks = int.TryParse(Of("looks"), NumberStyles.None, CultureInfo.InvariantCulture, out var looks) ? looks : 0, Looked = Time("looked"), Back = Of("back") == "yes",
        };
    }

    private static string When(DateTime at) => at.ToString("o", CultureInfo.InvariantCulture);
}

/// <summary>How the computer looks when the rollback task runs.</summary>
internal sealed class RollbackView
{
    public DateTime Now { get; set; }

    /// <summary>The version of the client's program file, or null when it is gone.</summary>
    public string? Installed { get; set; }

    /// <summary>The client's service is there, and running.</summary>
    public bool Service { get; set; }
    public bool Running { get; set; }

    /// <summary>Uninstalling the client is allowed now.</summary>
    public bool Unlocked { get; set; }

    /// <summary>Windows Installer is installing something.</summary>
    public bool Installing { get; set; }

    /// <summary>Whether the server answers the previous client. Asked only when it matters.</summary>
    public Func<bool> Reachable { get; set; } = () => false;
}

/// <summary>Decides when an update is rolled back. No Windows calls here, so the server's tests run it.</summary>
internal static class RollbackPlan
{
    /// <summary>How often the task runs, and how many looks without a check-in it takes.</summary>
    public const int EveryMinutes = 5;
    public const int Looks = 4;

    // Two runs close together (the computer woke up) are one look.
    private static readonly TimeSpan Apart = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan Install = TimeSpan.FromHours(1);
    private static readonly TimeSpan Restart = TimeSpan.FromMinutes(10);

    public static RollbackStep Next(RollbackState state, RollbackView view)
    {
        if (!view.Service && view.Installed is null && view.Unlocked)
        {
            return RollbackStep.Done; // uninstalled on purpose
        }
        // An installer that hangs doesn't hold it for longer than this.
        if (view.Installing && !Passed(state.Made, view.Now, Install))
        {
            return RollbackStep.Wait;
        }
        var previous = Same(view.Installed, state.From);
        if (state.Back)
        {
            // The previous client confirms itself once it has checked in (Rollback.Confirm).
            return previous && view.Running ? RollbackStep.Wait : RollbackStep.RollBack;
        }
        if (previous)
        {
            // The install failed or hasn't started, and Windows Installer kept the previous client.
            return view.Running ? Passed(state.Made, view.Now, Install) ? RollbackStep.Done : RollbackStep.Wait
                : Passed(state.Made, view.Now, Restart) ? RollbackStep.RollBack : RollbackStep.Wait;
        }
        if (Version.TryParse(view.Installed, out var installed) && Version.TryParse(state.To, out var to) && Three(installed) > Three(to))
        {
            return RollbackStep.Done; // a newer one was installed since
        }
        if (state.Looked is { } looked && !Passed(looked, view.Now, Apart))
        {
            return RollbackStep.Wait;
        }
        // A running client that can't check in because the server is off is not a bad client. One that isn't there or won't run is, whatever the server does.
        if (view.Running && view.Installed is not null && !view.Reachable())
        {
            return RollbackStep.Wait;
        }
        return state.Looks + 1 >= Looks ? RollbackStep.RollBack : RollbackStep.Count;
    }

    /// <summary>Whether the client running now settles it: the new one, one newer still, or the previous one after a rollback or a failed install.</summary>
    public static bool Settles(RollbackState state, string running, DateTime now) =>
        Same(running, state.From) ? state.Back || Passed(state.Made, now, Install)
            : Version.TryParse(running, out var v) && Version.TryParse(state.To, out var to) && Three(v) >= Three(to);

    // A clock that was set back counts as passed.
    private static bool Passed(DateTime since, DateTime now, TimeSpan time) => now < since || now - since >= time;

    private static bool Same(string? a, string b) => Version.TryParse(a, out var x) && Version.TryParse(b, out var y) && Three(x) == Three(y);

    // 1.1.570.0 in a file is 1.1.570.
    private static Version Three(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}

/// <summary>Whether this client works: it has checked in, and still does a few minutes later.</summary>
internal sealed class CheckInProof
{
    private static readonly TimeSpan Steady = TimeSpan.FromMinutes(4);
    private TimeSpan? first;

    /// <summary>Called after each round with whether the server answered it, and how long this process has run.</summary>
    public bool Add(bool answered, TimeSpan up)
    {
        if (!answered)
        {
            first = null;
            return false;
        }
        first ??= up;
        return up - first >= Steady;
    }
}
