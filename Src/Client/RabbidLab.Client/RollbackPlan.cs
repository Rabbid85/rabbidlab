using System;
using System.Collections.Generic;
using System.Globalization;

namespace RabbidLab.Client;

/// <summary>what the rollback task does this time</summary>
internal enum RollbackStep
{
    Wait,

    /// <summary>the new client could have checked in by now and hasn't, one more look counted</summary>
    Count,

    RollBack,

    /// <summary>no rollback needed anymore, the task and the kept client go</summary>
    Done,
}

/// <summary>an update that isn't confirmed yet, and what it takes to go back. Saved as key=value lines</summary>
internal sealed class RollbackState
{
    /// <summary>the version before the update</summary>
    public string From { get; set; } = "";

    public string To { get; set; } = "";

    /// <summary>where the client is installed</summary>
    public string Folder { get; set; } = "";

    /// <summary>the address before the update, a client that lost it can't stop the rollback</summary>
    public string? Server { get; set; }

    public string? Fingerprint { get; set; }
    public DateTime Made { get; set; }

    /// <summary>how many times the new client could have checked in and hadn't</summary>
    public int Looks { get; set; }

    public DateTime? Looked { get; set; }

    /// <summary>the rollback started. Set until the previous client checked in, so one cut short is done again</summary>
    public bool Back { get; set; }

    public override string ToString()
    {
        var lines = new[]
        {
            $"from={From}",
            $"to={To}",
            $"folder={Folder}",
            $"server={Server}",
            $"fingerprint={Fingerprint}",
            $"made={TextOf(Made)}",
            $"looks={Looks.ToString(CultureInfo.InvariantCulture)}",
            $"looked={TextOf(Looked)}",
            $"back={(Back ? "yes" : "no")}",
        };
        return string.Join("\r\n", lines);
    }

    /// <summary>null when a version or the folder is missing</summary>
    public static RollbackState? Parse(string text)
    {
        var values = ValuesIn(text);
        string? Value(string key) => values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

        if (Value("from") is not { } from || Value("to") is not { } to || Value("folder") is not { } folder)
        {
            return null;
        }

        if (!Version.TryParse(from, out _) || !Version.TryParse(to, out _))
        {
            return null;
        }

        int.TryParse(Value("looks"), NumberStyles.None, CultureInfo.InvariantCulture, out var looks);
        return new RollbackState
        {
            From = from,
            To = to,
            Folder = folder,
            Server = Value("server"),
            Fingerprint = Value("fingerprint"),
            Made = TimeOf(Value("made")) ?? DateTime.MinValue,
            Looks = looks,
            Looked = TimeOf(Value("looked")),
            Back = Value("back") == "yes",
        };
    }

    private static Dictionary<string, string> ValuesIn(string text)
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

        return values;
    }

    private static string TextOf(DateTime? at) => at?.ToString("o", CultureInfo.InvariantCulture) ?? "";

    private static DateTime? TimeOf(string? text)
    {
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
        {
            return time.ToUniversalTime();
        }

        return null;
    }
}

/// <summary>how the computer looks when the rollback task runs</summary>
internal sealed class RollbackView
{
    public DateTime Now { get; set; }

    /// <summary>version of the program file, null when it's gone</summary>
    public string? Installed { get; set; }

    /// <summary>if the client's service is there</summary>
    public bool Service { get; set; }

    public bool Running { get; set; }

    /// <summary>if the client may be uninstalled now</summary>
    public bool Unlocked { get; set; }

    /// <summary>if Windows Installer is busy, with anything</summary>
    public bool Installing { get; set; }

    /// <summary>if the server answers the previous client, only asked when it matters</summary>
    public Func<bool> Reachable { get; set; } = () => false;
}

/// <summary>decides when an update is rolled back. No Windows calls in here, the server's tests run it</summary>
internal static class RollbackPlan
{
    public const int EveryMinutes = 5;

    /// <summary>this many looks without a check-in and it goes back</summary>
    public const int Looks = 4;

    // a computer that just woke up can run the task twice in a row
    private static readonly TimeSpan Apart = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan Install = TimeSpan.FromHours(1);
    private static readonly TimeSpan Restart = TimeSpan.FromMinutes(10);

    public static RollbackStep Next(RollbackState state, RollbackView view)
    {
        // uninstalled on purpose
        if (!view.Service && view.Installed is null && view.Unlocked)
        {
            return RollbackStep.Done;
        }

        // an installer that hangs doesn't hold it up for longer than this
        if (view.Installing && !HasPassed(Install, state.Made, view.Now))
        {
            return RollbackStep.Wait;
        }

        var isPrevious = IsSame(view.Installed, state.From);
        if (state.Back)
        {
            // it confirms itself once it checked in
            return isPrevious && view.Running ? RollbackStep.Wait : RollbackStep.RollBack;
        }

        if (isPrevious)
        {
            return WithPrevious(state, view);
        }

        // somebody installed a newer one since
        if (Parsed(view.Installed) > Parsed(state.To))
        {
            return RollbackStep.Done;
        }

        if (state.Looked is { } looked && !HasPassed(Apart, looked, view.Now))
        {
            return RollbackStep.Wait;
        }

        // the server being off doesn't make it a bad client. One that's gone or won't run is
        if (view.Running && view.Installed is not null && !view.Reachable())
        {
            return RollbackStep.Wait;
        }

        return state.Looks + 1 >= Looks ? RollbackStep.RollBack : RollbackStep.Count;
    }

    // the install failed or hasn't started, the previous client is still the one that's there
    private static RollbackStep WithPrevious(RollbackState state, RollbackView view)
    {
        if (view.Running)
        {
            return HasPassed(Install, state.Made, view.Now) ? RollbackStep.Done : RollbackStep.Wait;
        }

        return HasPassed(Restart, state.Made, view.Now) ? RollbackStep.RollBack : RollbackStep.Wait;
    }

    /// <summary>if the client that runs now settles it: the new one, a newer one, or the previous one again</summary>
    public static bool Settles(RollbackState state, string running, DateTime now)
    {
        if (IsSame(running, state.From))
        {
            return state.Back || HasPassed(Install, state.Made, now);
        }

        return Parsed(running) >= Parsed(state.To);
    }

    // a clock that was set back counts as passed
    private static bool HasPassed(TimeSpan time, DateTime since, DateTime now) => now < since || now - since >= time;

    private static bool IsSame(string? one, string? other) => Parsed(one) is { } version && version == Parsed(other);

    // three numbers, a file says 1.1.570.0 for 1.1.570
    private static Version? Parsed(string? text) =>
        Version.TryParse(text, out var version) ? new Version(version.Major, version.Minor, Math.Max(version.Build, 0)) : null;
}

/// <summary>if this client works: it checked in, and still does a few minutes later</summary>
internal sealed class CheckInProof
{
    private static readonly TimeSpan Steady = TimeSpan.FromMinutes(4);
    private TimeSpan? first;

    /// <summary>true once it's proven. Up is how long this process runs</summary>
    public bool Add(bool isAnswered, TimeSpan up)
    {
        if (!isAnswered)
        {
            first = null;
            return false;
        }

        first ??= up;
        return up - first >= Steady;
    }
}
