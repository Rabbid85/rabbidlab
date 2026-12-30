using Microsoft.Extensions.Logging;

namespace RabbidLab.Updater;

/// <summary>finds newer releases and installs them, by itself once nobody uses the console or when somebody chooses it</summary>
public sealed partial class UpdateEngine(
    UpdateOptions options,
    IUpdateSource source,
    IUpdateHost host,
    IInstallerRunner runner,
    ILogger<UpdateEngine> log)
{
    private const string Test = "-test";

    private readonly string current = host.Version;
    private readonly UpdateFolder folder = new(Path.Combine(host.Folder, "Updates"));

    // one decision at a time
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock installLock = new();
    private Task? install;
    private CancellationToken stopping = CancellationToken.None;
    private long lastUsed;
    private int checking;
    private UpdateState state = new(host.Version, null, UpdateStatus.Current, UpToDate);
    private TaskCompletionSource stepped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public UpdateState State
    {
        get => state;
        private set
        {
            var isStep = state.Status != value.Status;
            state = value;
            if (isStep)
            {
                var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Interlocked.Exchange(ref stepped, next).TrySetResult();
            }
        }
    }

    /// <summary>completes at the next step, such as downloading or installing</summary>
    public Task Stepped => Volatile.Read(ref stepped).Task;

    /// <summary>every open page counts from the same moment; null when Setup isn't running</summary>
    public TimeSpan? InstallingFor =>
        State.Status == UpdateStatus.Installing && installingVersion is not null ? DateTime.UtcNow - installingAt : null;

    /// <summary>somebody chose Install now, it didn't start by itself</summary>
    public bool Chosen { get; private set; }

    /// <summary>the version this one replaced, only on its first run</summary>
    public string? UpdatedFrom { get; } = UpdateFolder.ReadReplaced(host.Folder, host.Version);

    /// <summary>somebody signed in did something, background polling doesn't count</summary>
    public void InUse() => Interlocked.Exchange(ref lastUsed, DateTime.UtcNow.Ticks);

    public bool InUseNow => DateTime.UtcNow.Ticks - Interlocked.Read(ref lastUsed) < options.InUseFor.Ticks;

    /// <summary>a check that a page asked for is still running</summary>
    public bool Checking => Volatile.Read(ref checking) == 1;

    private bool IsUnderWay => State.Status is UpdateStatus.Downloading or UpdateStatus.Installing;

    /// <summary>a test build is older than the release with its number</summary>
    public static bool Newer(string? offered, string current)
    {
        if (!Version.TryParse(offered, out var theirs) || !Version.TryParse(WithoutTest(current), out var ours))
        {
            return false;
        }

        return theirs > ours || (theirs == ours && IsTest(current));
    }

    /// <summary>looks every minute until the console stops</summary>
    public async Task Run(CancellationToken stop)
    {
        stopping = stop;
        await Task.Yield();
        Tidy();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await TryNow(stop);
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                log.LogError(e, "The automatic update failed");
            }

            await Task.Delay(options.Every, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>deletes old installers and logs</summary>
    public void Tidy() => folder.Tidy(WithoutTest(current));

    /// <summary>installs, offers or waits, depending on what the source has</summary>
    public Task<UpdateState> TryNow(CancellationToken stop) => Attempt(isChosen: false, stop);

    /// <summary>Check for updates: asks the source again, unless it was asked just now</summary>
    public async Task<UpdateState> CheckNow(CancellationToken stop)
    {
        if (IsUnderWay)
        {
            return State;
        }

        if (IsOlderThan(options.AskAgainAfter))
        {
            await source.Check(stop);
        }

        return await TryNow(stop);
    }

    /// <summary>for a page that shows the update; asks again in the background when the last answer is old</summary>
    public UpdateState Watch(bool opened)
    {
        var isDue = IsOlderThan(opened ? options.CheckWhenOpened : options.CheckWhileOpen);
        var canInstall = State.Status == UpdateStatus.Available && host.Automatic && !InUseNow;
        if (!IsUnderWay && (isDue || canInstall) && Interlocked.Exchange(ref checking, 1) == 0)
        {
            _ = Task.Run(() => CheckForPage(isDue));
        }

        return State;
    }

    /// <summary>the same, but waits for the answer; the sign-in page only opens when nothing is about to install under it</summary>
    public async Task<UpdateState> Watch(bool opened, TimeSpan wait, CancellationToken cancel)
    {
        Watch(opened);
        var until = DateTime.UtcNow + wait;
        while (Checking && !IsUnderWay && DateTime.UtcNow < until)
        {
            await Task.Delay(100, cancel);
        }

        return State;
    }

    /// <summary>answers at once and goes on in the background; finished hears how it went</summary>
    public UpdateState InstallNow(Action<UpdateState>? finished = null)
    {
        lock (installLock)
        {
            if (install is { IsCompleted: false })
            {
                return State;
            }

            var offer = source.Offer;
            Chosen = true;
            State = Say(UpdateStatus.Downloading, offer?.Version ?? State.Available, "Preparing the update.") with
            {
                Downloaded = 0,
                Total = offer?.Size,
            };
            install = Task.Run(() => InstallChosen(finished));
            return State;
        }
    }

    private async Task InstallChosen(Action<UpdateState>? finished)
    {
        UpdateState outcome;
        try
        {
            outcome = await Attempt(isChosen: true, stopping);
        }
        catch (Exception e) when (!stopping.IsCancellationRequested)
        {
            log.LogError(e, "The update could not be installed");
            outcome = Say(UpdateStatus.Failed, State.Available, $"Could not install the update ({e.Message.TrimEnd('.')}).");
            State = outcome;
        }

        finished?.Invoke(outcome);
    }

    private async Task CheckForPage(bool isDue)
    {
        try
        {
            if (isDue)
            {
                await source.Check(stopping);
            }

            await TryNow(stopping);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "The check for a newer version a page asked for could not be made");
        }
        finally
        {
            Interlocked.Exchange(ref checking, 0);
        }
    }

    private bool IsOlderThan(TimeSpan age) => source.CheckedAt is not { } checkedAt || DateTime.UtcNow - checkedAt >= age;

    // Install now waits its turn, a regular look doesn't
    private async Task<UpdateState> Attempt(bool isChosen, CancellationToken stop)
    {
        if (!await gate.WaitAsync(isChosen ? Timeout.Infinite : 0, stop))
        {
            return State;
        }

        try
        {
            State = await Decide(isChosen, stop);
            return State;
        }
        finally
        {
            gate.Release();
        }
    }

    private static bool IsTest(string version) => version.EndsWith(Test, StringComparison.Ordinal);

    private static string WithoutTest(string version) => IsTest(version) ? version[..^Test.Length] : version;

    private UpdateState Say(UpdateStatus status, string? available, string message) => new(current, available, status, message);
}
