using Microsoft.Extensions.Logging;

namespace RabbidLab.Updater;

// what to do with the release the source has: nothing, offer it, or download and install it
public sealed partial class UpdateEngine
{
    private const string UpToDate = "Rabbid Lab is up to date.";

    private sealed record Failure(string Version, string Text);

    private readonly DateTime started = DateTime.UtcNow;

    // logged once each
    private readonly HashSet<string> unsigned = [];

    // Setup was started for it
    private string? installingVersion;
    private DateTime installingAt;

    // a restart forgets it, then Setup's log says why
    private Failure? failure;

    private async Task<UpdateState> Decide(bool isChosen, CancellationToken stop)
    {
        var offer = source.Offer;
        if (offer is null || !Newer(offer.Version, current))
        {
            return Say(UpdateStatus.Current, null, IsTest(current) ? "This is a test build. No newer release is available." : UpToDate);
        }

        var version = offer.Version;
        if (!host.CanInstall)
        {
            return Say(UpdateStatus.Available, version, $"Version {version} is available. To update in Docker, run docker compose up -d --build. Your data is preserved.");
        }

        if (!Release.Verify(options.ReleasePublicKey, version, offer.Sha256, offer.Size, offer.Signature, host.ProductName))
        {
            if (unsigned.Add(version))
            {
                log.LogWarning("Rabbid Lab {Version} was offered without a valid Rabbid Lab release signature and will not be installed", version);
            }

            return Say(UpdateStatus.Current, null, $"{UpToDate} Version {version} on GitHub is not signed with the Rabbid Lab release key and will not be installed.");
        }

        // Setup is still at it
        if (version == installingVersion && DateTime.UtcNow - installingAt < options.InstallWait)
        {
            return Installing(version);
        }

        if (!isChosen && FindReasonToWait(version) is { } waiting)
        {
            return waiting;
        }

        return await Install(offer, isChosen, stop);
    }

    // null when it can be installed right now
    private UpdateState? FindReasonToWait(string version)
    {
        if (folder.WasTried(version, options.RetryAfter))
        {
            return Failed(version);
        }

        if (!host.Automatic)
        {
            return Say(UpdateStatus.Available, version, $"Version {version} is ready to install. Installation takes about a minute, and Rabbid Lab is unavailable during that time.");
        }

        if (InUseNow)
        {
            return Say(UpdateStatus.Available, version, $"Version {version} is ready to install. It installs automatically when Rabbid Lab is not in use, or click Install now.");
        }

        if (DateTime.UtcNow - started < options.SettleTime)
        {
            return Say(UpdateStatus.Waiting, version, $"Version {version} will install when Rabbid Lab has finished starting.");
        }

        return null;
    }

    private async Task<UpdateState> Install(UpdateOffer offer, bool isChosen, CancellationToken stop)
    {
        var version = offer.Version;
        Chosen = isChosen;
        State = Say(UpdateStatus.Downloading, version, $"Downloading version {version}.") with
        {
            Downloaded = 0,
            Total = offer.Size,
        };
        FileStream installer;
        try
        {
            var download = new ReleaseDownload(source, offer, options, received => State = State with { Downloaded = received });
            installer = await download.Save(folder.Installer(version), stop);
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            log.LogWarning(e, "Could not download Rabbid Lab {Version}", version);
            var why = e.Message.TrimEnd('.');
            Remember(version, $"Could not download version {version} ({why}).", $"Could not download the update ({why}).", isChosen);
            return Failed(version);
        }

        // stays open until Setup runs, so what was checked is what runs
        using (installer)
        {
            return await Start(installer.Name, version, isChosen, stop);
        }
    }

    private async Task<UpdateState> Start(string installer, string version, bool isChosen, CancellationToken stop)
    {
        log.LogWarning("Updating Rabbid Lab from version {From} to {To}. The console will restart shortly.", current, version);

        // said before Setup stops this service, so every open page has heard it
        installingVersion = version;
        installingAt = DateTime.UtcNow;
        State = Installing(version);
        await Task.Delay(options.Announce, stop);

        folder.RememberTry(version);
        try
        {
            runner.Run(installer, folder.Log(version));
        }
        catch (Exception e)
        {
            var why = e is InstallerBlockedException ? e.Message : $"The installer could not be started ({e.Message.TrimEnd('.')}).";
            log.LogError(e, "Rabbid Lab {Version} could not be installed. {Why}", version, why);
            installingVersion = null;
            Remember(version, $"Could not install version {version}. {why}", why, isChosen);
            return Failed(version);
        }

        // if this version is still here in a while, Setup's log says why
        failure = null;
        if (!isChosen)
        {
            host.Record(new UpdateAttempt(version, null));
        }

        return Installing(version);
    }

    private void Remember(string version, string text, string why, bool isChosen)
    {
        failure = new Failure(version, text);
        folder.RememberTry(version);
        folder.WriteFailure(version, why);
        if (!isChosen)
        {
            host.Record(new UpdateAttempt(version, why));
        }
    }

    // word for word the same until the next try, so the alert about it goes out once
    private UpdateState Failed(string version)
    {
        var next = host.Automatic ? "Rabbid Lab will try again later." : "Click Install now to try again.";
        if (failure?.Version == version)
        {
            return Say(UpdateStatus.Failed, version, $"{failure.Text} {next}");
        }

        var why = folder.ReadFailure(version);
        return Say(UpdateStatus.Failed, version, why is null
            ? $"Could not install version {version}. {next} The installation log is in {folder.Location}."
            : $"Could not install version {version}. {why} {next}");
    }

    private UpdateState Installing(string version) =>
        Say(UpdateStatus.Installing, version, $"Installing version {version}. Rabbid Lab will be unavailable for about a minute.");
}
