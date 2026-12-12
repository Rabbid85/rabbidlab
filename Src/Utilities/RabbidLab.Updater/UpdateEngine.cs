using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace RabbidLab.Updater;

/// <summary>Self-update. A newer version from the source (GitHub) installs automatically once nobody has used the console for a couple of minutes; otherwise it is offered. It is verified against the release signature and installed silently. Never downgrades; a failed version waits 6 hours. In Docker it is only offered.</summary>
public sealed class UpdateEngine(UpdateOptions options, IUpdateSource source, IUpdateHost host, IInstallerRunner runner, ILogger<UpdateEngine> log)
{
    private readonly string current = host.Version;
    private readonly string updates = Path.Combine(host.Folder, "Updates");
    private readonly DateTime started = DateTime.UtcNow;
    private readonly SemaphoreSlim gate = new(1, 1); // one decision at a time
    private readonly Lock installLock = new();
    private readonly HashSet<string> refused = []; // versions offered without a valid release signature (logged once each)
    private Task? install; // Install now, going on in the background
    private CancellationToken stopping = CancellationToken.None;
    private long lastUsed; // when someone last used the console (UTC ticks)
    private int checking; // 1 while a check a page asked for is under way
    private string? installingVersion; // the installer was started for this version, at installingAt
    private DateTime installingAt;
    private (string Version, string Why)? notStarted; // Windows wouldn't run this version's installer, and why

    private UpdateState state = new(host.Version, null, UpdateStatus.Current, "Rabbid Lab is up to date.");
    private TaskCompletionSource stepped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Where updating stands now.</summary>
    public UpdateState State
    {
        get => state;
        private set
        {
            var step = state.Status != value.Status;
            state = value;
            if (step)
            {
                Interlocked.Exchange(ref stepped, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
            }
        }
    }

    /// <summary>Completes when the update moves to another step (downloading, installing, failed), for a page waiting on it.</summary>
    public Task Stepped => Volatile.Read(ref stepped).Task;

    /// <summary>How long the installer has been running, while it is: every page counts from the same moment with it.</summary>
    public TimeSpan? InstallingFor => State.Status == UpdateStatus.Installing && installingVersion is not null ? DateTime.UtcNow - installingAt : null;

    /// <summary>Whether the last update started was someone choosing Install now, not installing by itself.</summary>
    public bool Chosen { get; private set; }

    /// <summary>The version this one replaced, on the first run after updating itself ("earlier" if unknown, for an update from before version.txt existed). Null otherwise.</summary>
    public string? UpdatedFrom { get; } = Replaced(host.Folder, host.Version);

    /// <summary>Marks the console as in use (a request from a signed-in person, not background polling). For InUseFor a new version is only offered and waits.</summary>
    public void InUse() => Interlocked.Exchange(ref lastUsed, DateTime.UtcNow.Ticks);

    /// <summary>True if anyone used the console within InUseFor; a new version then waits. A session whose tab is gone (closed without signing out) doesn't count.</summary>
    public bool InUseNow => DateTime.UtcNow.Ticks - Interlocked.Read(ref lastUsed) < options.InUseFor.Ticks;

    /// <summary>Whether a check a page asked for (Watch) is under way.</summary>
    public bool Checking => Volatile.Read(ref checking) == 1;

    private bool UnderWay => State.Status is UpdateStatus.Downloading or UpdateStatus.Installing;

    /// <summary>Looks at what the source offered every Every (a minute) until stopped, and decides each time.</summary>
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
            try
            {
                await Task.Delay(options.Every, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Acts on what the source last offered: install, offer or wait, per Decide. Callers during a download get its progress at once.</summary>
    public Task<UpdateState> TryNow(CancellationToken stop) => Attempt(stop, chosen: false);

    /// <summary>Check for updates (an administrator asking): asks the source now, unless something asked within AskAgainAfter, then decides. During a download or install it returns the progress.</summary>
    public async Task<UpdateState> CheckNow(CancellationToken stop)
    {
        if (UnderWay)
        {
            return State;
        }
        if (source.CheckedAt is not { } at || DateTime.UtcNow - at >= options.AskAgainAfter)
        {
            await source.Check(stop);
        }
        return await TryNow(stop);
    }

    /// <summary>A page is showing update status (the sign-in page): opened, or polling while open. If the last check is older than CheckWhenOpened (opened) or CheckWhileOpen, the source is asked again in the background. Returns the current state immediately.</summary>
    public UpdateState Watch(bool opened)
    {
        var due = opened ? options.CheckWhenOpened : options.CheckWhileOpen;
        var ask = source.CheckedAt is not { } at || DateTime.UtcNow - at >= due;
        var install = State.Status == UpdateStatus.Available && host.Automatic && !InUseNow;
        if (!UnderWay && (ask || install) && Interlocked.Exchange(ref checking, 1) == 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    if (ask)
                    {
                        await source.Check(stopping);
                    }
                    await TryNow(stopping);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    log.LogWarning(e, "The check for a newer version a page asked for could not be made");
                }
                catch (OperationCanceledException)
                {
                    // Stopping.
                }
                finally
                {
                    Interlocked.Exchange(ref checking, 0);
                }
            });
        }
        return State;
    }

    /// <summary>Same, but returns once the check (the one it started, or one in progress) is done, an update is starting, or the wait is up. The sign-in page shows its form only once it knows nothing is about to install under it.</summary>
    public async Task<UpdateState> Watch(bool opened, TimeSpan wait, CancellationToken cancel)
    {
        Watch(opened);
        var until = DateTime.UtcNow + wait;
        while (Checking && !UnderWay && DateTime.UtcNow < until)
        {
            await Task.Delay(100, cancel);
        }
        return State;
    }

    /// <summary>Install now: returns at once while the download and install continue in the background; State shows progress (the console polls it). finished gets the outcome: installing, or why not. Called again while in progress, it returns the current state.</summary>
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
            State = new(current, offer?.Version ?? State.Available, UpdateStatus.Downloading, "Preparing the update.", 0, offer?.Size);
            install = Task.Run(async () =>
            {
                UpdateState done;
                try
                {
                    done = await Attempt(stopping, chosen: true);
                }
                catch (Exception e) when (!stopping.IsCancellationRequested)
                {
                    log.LogError(e, "The update could not be installed");
                    done = State = new(current, State.Available, UpdateStatus.Failed, $"Could not install the update ({e.Message.TrimEnd('.')}).");
                }
                finished?.Invoke(done);
            });
            return State;
        }
    }

    /// <summary>One decision at a time. Chosen (Install now) waits its turn; a regular look while one is under way doesn't.</summary>
    private async Task<UpdateState> Attempt(CancellationToken stop, bool chosen)
    {
        if (!await gate.WaitAsync(chosen ? Timeout.Infinite : 0, stop))
        {
            return State;
        }
        try
        {
            return State = await Decide(stop, chosen);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>True if the offered version is newer than this one. A test build ("1.2.3-test") is older than release 1.2.3.</summary>
    public static bool Newer(string? offered, string current)
    {
        var test = current.EndsWith("-test", StringComparison.Ordinal);
        return Version.TryParse(offered, out var o) && Version.TryParse(test ? current[..^5] : current, out var mine) && (o > mine || (test && o == mine));
    }

    private async Task<UpdateState> Decide(CancellationToken stop, bool chosen)
    {
        var offer = source.Offer;
        if (offer is null || !Newer(offer.Version, current))
        {
            return Say(UpdateStatus.Current, null, current.EndsWith("-test", StringComparison.Ordinal)
                ? "This is a test build. No newer release is available." : "Rabbid Lab is up to date.");
        }
        var version = offer.Version;
        // Docker: nothing installs here, so there is no signature to check. The new download is on the website.
        if (!host.CanInstall)
        {
            return Say(UpdateStatus.Available, version, $"Version {version} is available. To update in Docker, run docker compose up -d --build. Your data is preserved.");
        }
        // Only a release signed with Rabbid Lab's offline release key is ever installed, whoever offers it.
        if (!Release.Verify(options.ReleasePublicKey, version, offer.Sha256, offer.Size, offer.Signature, host.ProductName))
        {
            if (refused.Add(version))
            {
                log.LogWarning("Rabbid Lab {Version} was offered without a valid Rabbid Lab release signature and will not be installed", version);
            }
            return Say(UpdateStatus.Current, null, $"Rabbid Lab is up to date. Version {version} on GitHub is not signed with the Rabbid Lab release key and will not be installed.");
        }
        // The installer is running: it restarts Rabbid Lab as the new version shortly.
        if (version == installingVersion && DateTime.UtcNow - installingAt < options.InstallWait)
        {
            return Installing(version);
        }
        // Tried recently and still on the old version: the install failed. Report that with the reason first, so the page doesn't offer it again as if nothing happened. Install now retries whenever clicked.
        var tried = Path.Combine(updates, "last-try.txt");
        if (!chosen && File.Exists(tried) && File.ReadAllText(tried).Trim() == version && DateTime.UtcNow - File.GetLastWriteTimeUtc(tried) < options.RetryAfter)
        {
            var why = notStarted is { } n && n.Version == version ? n.Why : LogSaid(version);
            var next = host.Automatic ? "Rabbid Lab will try again later." : "Click Install now to try again.";
            return Say(UpdateStatus.Failed, version, why is null
                ? $"Could not install version {version}. {next} The installation log is in {updates}."
                : $"Could not install version {version}. {why} {next}");
        }
        // Automatic installation turned off: offered, installed only when someone chooses Install now.
        if (!chosen && !host.Automatic)
        {
            return Say(UpdateStatus.Available, version, $"Version {version} is ready to install. Installation takes about a minute, and Rabbid Lab is unavailable during that time.");
        }
        // Someone is using the console: offer only, never install under them. Idle for a couple of minutes: install.
        if (!chosen && InUseNow)
        {
            return Say(UpdateStatus.Available, version, $"Version {version} is ready to install. It installs automatically when Rabbid Lab is not in use, or click Install now.");
        }
        if (!chosen && DateTime.UtcNow - started < options.SettleTime)
        {
            return Say(UpdateStatus.Waiting, version, $"Version {version} will install when Rabbid Lab has finished starting.");
        }
        Directory.CreateDirectory(updates);
        File.WriteAllText(tried, version);
        Chosen = chosen;
        State = Say(UpdateStatus.Downloading, version, $"Downloading version {version}.") with { Downloaded = 0, Total = offer.Size };
        FileStream held;
        try
        {
            held = await ReleaseDownload.Get(source, offer, updates, options, got => State = State with { Downloaded = got }, stop);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException or IOException or InvalidOperationException
            || (e is TaskCanceledException && !stop.IsCancellationRequested))
        {
            log.LogWarning(e, "Could not download Rabbid Lab {Version}", version);
            var why = e.Message.TrimEnd('.');
            if (!chosen)
            {
                host.Record(new UpdateAttempt(version, $"Could not download the update ({why})."));
            }
            return Say(UpdateStatus.Failed, version, $"Could not download version {version} ({why}). Rabbid Lab will try again later.");
        }
        // Held open until the installer has started, so the file that was checked is the file that runs.
        using var keep = held;
        var installer = held.Name;
        log.LogWarning("Updating Rabbid Lab from version {From} to {To}. The console will restart shortly.", current, version);
        // Announced a few seconds before Setup stops this service, so every open page has heard that installing began and when, and they all count from the same moment.
        installingVersion = version;
        installingAt = DateTime.UtcNow;
        State = Installing(version);
        await Task.Delay(options.Announce, stop);
        var setupLog = Path.Combine(updates, $"update-{version}.log");
        try
        {
            runner.Run(installer, setupLog);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Windows wouldn't run it: usually security software (the runner says which, and how to allow it). Written to the service log and to the install log, which Setup never got to write.
            var why = e is InstallerBlockedException ? e.Message : $"The installer could not be started ({e.Message.TrimEnd('.')}).";
            log.LogError(e, "Rabbid Lab {Version} could not be installed. {Why}", version, why);
            try
            {
                File.AppendAllText(setupLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  FAILED: {why}{Environment.NewLine}");
            }
            catch (Exception io) when (io is IOException or UnauthorizedAccessException)
            {
                // The service log and the page still say it.
            }
            notStarted = (version, why);
            installingVersion = null;
            if (!chosen)
            {
                host.Record(new UpdateAttempt(version, why));
            }
            return Say(UpdateStatus.Failed, version, $"Could not install version {version}. {why}");
        }
        if (!chosen)
        {
            host.Record(new UpdateAttempt(version, null));
        }
        return Installing(version);
    }

    private UpdateState Say(UpdateStatus status, string? available, string message) => new(current, available, status, message);

    /// <summary>Why the install failed, from its log (update-version.log): the last FAILED line, written by Setup when it stops, or by the engine if Windows wouldn't run Setup. Null if none.</summary>
    private string? LogSaid(string version)
    {
        try
        {
            var failed = File.ReadLines(Path.Combine(updates, $"update-{version}.log")).LastOrDefault(l => l.Contains("FAILED: ", StringComparison.Ordinal));
            if (failed is null)
            {
                return null;
            }
            // FAILED: and the exception, as Setup writes it: its type first ("System.InvalidOperationException: ").
            var said = Regex.Replace(failed[(failed.IndexOf("FAILED: ", StringComparison.Ordinal) + 8)..], @"^[\w.]+Exception: ", "").Trim().TrimEnd('.');
            return said.Length == 0 ? null : $"{said}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Deletes old installers and their logs from Updates, keeping this version's, the newest and the last one tried.</summary>
    public void Tidy()
    {
        try
        {
            if (!Directory.Exists(updates))
            {
                return;
            }
            var files = Directory.GetFiles(updates).Select(f => (Path: f, Match: Regex.Match(Path.GetFileName(f), @"^(?:RabbidLab-Setup-|update-)(.+?)(\.exe\.part|\.exe|\.log)$")))
                .Where(f => f.Match.Success).Select(f => (f.Path, Version: f.Match.Groups[1].Value, Part: f.Match.Groups[2].Value == ".exe.part")).ToList();
            var tried = Path.Combine(updates, "last-try.txt");
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { current, current.EndsWith("-test", StringComparison.Ordinal) ? current[..^5] : current };
            if (File.Exists(tried))
            {
                kept.Add(File.ReadAllText(tried).Trim());
            }
            if (files.Where(f => !f.Part && Version.TryParse(f.Version, out _)).Select(f => f.Version).MaxBy(Version.Parse) is { } newest)
            {
                kept.Add(newest);
            }
            foreach (var f in files.Where(f => f.Part || !kept.Contains(f.Version)))
            {
                File.Delete(f.Path);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Tried again the next time it starts.
        }
    }

    private UpdateState Installing(string version) =>
        Say(UpdateStatus.Installing, version, $"Installing version {version}. Rabbid Lab will be unavailable for about a minute.");

    /// <summary>Notes the version running now in version.txt, and says which one it replaced, if this is its first run.</summary>
    private static string? Replaced(string folder, string current)
    {
        var file = Path.Combine(folder, "version.txt");
        string? before = null;
        try
        {
            before = File.Exists(file) ? File.ReadAllText(file).Trim() : null;
            // Updated by a version that didn't keep version.txt yet: the update it installed is in last-try.txt.
            var tried = Path.Combine(folder, "Updates", "last-try.txt");
            if (before is null && File.Exists(tried) && File.ReadAllText(tried).Trim() == current)
            {
                before = "earlier";
            }
            File.WriteAllText(file, current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not knowing only means the console doesn't say it was updated.
        }
        return before is not null && before != current ? before : null;
    }
}
