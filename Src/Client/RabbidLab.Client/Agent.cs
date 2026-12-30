using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace RabbidLab.Client;

/// <summary>one round with the server: join when this computer hasn't yet, then check in. How it went goes to the tray in Status</summary>
internal sealed class Agent
{
    private const HttpStatusCode TooManyRequests = (HttpStatusCode) 429;

    // it belongs to a server already, so it stays locked when that one can't be reached
    private bool isHeld;

    public static string Version { get; } = ThreeNumbers(typeof(Agent).Assembly.GetName().Version);

    private static string ThreeNumbers(Version version) => $"{version.Major}.{version.Minor}.{version.Build}";

    public Task<Status> Round(CancellationToken stop) => Round(isVouched: false, stop);

    // vouched means the server just proved itself with a new key, that's not asked twice
    private async Task<Status> Round(bool isVouched, CancellationToken stop)
    {
        var settings = Settings.Read();
        var status = new Status
        {
            Server = settings.Server ?? settings.Plain,
            ServerVersion = Status.Read()?.ServerVersion,
            User = Machine.Users(),
        };
        isHeld = Removal.Enrolled;
        if (settings.Plain is not null)
        {
            return Unreachable(status, Settings.PlainNote);
        }

        if (settings.Server is null)
        {
            TryWrite(Removal.Left);
            return LetGo(status, Status.NoServer);
        }

        using var api = new ServerApi(settings.Server, settings.Fingerprint);
        try
        {
            return await Visit(api, settings, status, stop).ConfigureAwait(false);
        }
        catch (IdentityUnreadableException e)
        {
            // joining again would cut off the identity the service has
            status.State = Status.IdentityUnreadable;
            status.Problem = e.Message;
            return status.Save();
        }
        catch (HttpRequestException e)
        {
            if (api.Untrusted && !isVouched
                && await Vouch.Ask(settings.Server, stop).ConfigureAwait(false) is { } key
                && settings.Repin(key))
            {
                return await Round(isVouched: true, stop).ConfigureAwait(false);
            }

            return Unreachable(status, WhyNot(api, settings, e));
        }
        catch (TaskCanceledException) when (!stop.IsCancellationRequested)
        {
            return Unreachable(status, "The connection to the server timed out.");
        }
    }

    private static string WhyNot(ServerApi api, Settings settings, HttpRequestException e)
    {
        if (!api.Untrusted)
        {
            return (e.InnerException ?? e).Message;
        }

        return settings.Fingerprint is null
            ? "Windows doesn't trust the server's certificate."
            : "The server's certificate does not match the fingerprint stored on this computer. If the certificate was replaced on purpose, an administrator can connect this computer again: RabbidLab-Client.exe --join <address> <fingerprint>.";
    }

    private async Task<Status> Visit(ServerApi api, Settings settings, Status status, CancellationToken stop)
    {
        var identity = Identity.Load();
        isHeld |= identity is not null;
        if (identity is null || identity.Server != settings.Server)
        {
            var (code, joined) = await Join(api, stop).ConfigureAwait(false);
            if (code == HttpStatusCode.Forbidden)
            {
                return LetGo(status, Status.Rejected);
            }

            if (code == TooManyRequests)
            {
                status.State = Status.Refused;
                status.Problem = "The server is busy with other connection requests. This computer will retry in a few minutes.";
                return status.Save();
            }

            if (joined is null)
            {
                return Unreachable(status, $"The server returned an error (HTTP {(int) code}).");
            }

            identity = Identity.Save(joined.Id, joined.Secret, settings.Server!);
            InstallTicket.Forget();
        }

        isHeld = true;
        status.Id = identity.Id;
        return await CheckIn(api, settings, identity, status, stop).ConfigureAwait(false);
    }

    private static async Task<(HttpStatusCode Code, JoinAnswer? Answer)> Join(ServerApi api, CancellationToken stop)
    {
        try
        {
            var request = new JoinRequest
            {
                Computer = Machine.Name,
                Os = Machine.Os,
                Version = Version,
                Proof = JoinProof.Make(),
                Ticket = InstallTicket.Read(),
            };
            return await api.Post<JoinAnswer>("api/clients/join", request, null, stop).ConfigureAwait(false);
        }
        finally
        {
            JoinProof.Forget();
        }
    }

    private async Task<Status> CheckIn(ServerApi api, Settings settings, Identity identity, Status status, CancellationToken stop)
    {
        var problems = Problems.Waiting();
        var checkIn = NewCheckIn(problems);
        var (code, answer) = await api.Post<CheckInAnswer>("api/clients/checkin", checkIn, identity.Key, stop).ConfigureAwait(false);
        if (code == HttpStatusCode.Unauthorized)
        {
            Identity.Forget();
            status.Id = null;
            TryWrite(Removal.Left);
            return LetGo(status, Status.Removed);
        }

        if (code == HttpStatusCode.OK && problems is not null)
        {
            Problems.Sent(problems);
        }

        if (answer is null)
        {
            return Unreachable(status, $"The server returned an error (HTTP {(int) code}).");
        }

        // we trust it now, so also what proves it's the same server when its key changes
        settings.KeepKey(api.Key, answer.Tls);
        Vouch.Keep(answer.Identity);

        status.State = StateOf(answer);
        status.ServerVersion = answer.Version;
        status.CheckedIn = DateTime.UtcNow;
        await Follow(api, identity, answer, stop).ConfigureAwait(false);

        // a rejected computer isn't this server's to lock
        Lock(status, !answer.Rejected, Removal.Parse(answer.RemovalUntil));
        if (answer.Uninstall)
        {
            Lock(status, true, DateTime.UtcNow.AddMinutes(10));
            status.Save();
            Watch.LetGo();
            Removal.Uninstall(quiet: true);
        }

        return status.Save();
    }

    private static CheckInRequest NewCheckIn(List<ProblemReport>? problems)
    {
        var codeCheck = Removal.CodeCheck;
        var opened = NetBlock.Opened;
        return new CheckInRequest
        {
            Computer = Machine.Name,
            Os = Machine.Os,
            Version = Version,
            User = Machine.Users(),
            Code = codeCheck?.Substring(codeCheck.IndexOf(':') + 1),
            CodeUsed = Removal.CodeUsed,
            Problems = problems,
            Disks = Inventory.Drives(),
            Dc = Machine.DomainController,
            Laptop = Machine.Laptop,
            Failed = Rollback.Failed,
            Blocked = NetBlock.Blocked,
            BlockedSince = NetBlock.Since?.ToString("o", CultureInfo.InvariantCulture),
            BlockedWhy = NetBlock.Why,
            Opened = opened?.How,
            OpenedAt = opened?.At,
        };
    }

    private static string StateOf(CheckInAnswer answer)
    {
        if (answer.Approved)
        {
            return Status.Connected;
        }

        return answer.Rejected ? Status.Rejected : Status.Waiting;
    }

    private static async Task Follow(ServerApi api, Identity identity, CheckInAnswer answer, CancellationToken stop)
    {
        TryWrite(() => Removal.Reached(answer.Code, answer.UnlockAfterDays));
        Logbook.CheckedIn();
        Logbook.From(answer.Lab, answer.Help);
        InstallEntry.Name(answer.Lab?.Entry);
        Watch.Follow(answer.Approved ? answer.Watch : null);
        NetBlock.Follow(answer.Approved ? answer.Block : null, answer.BlockWhy);
        await LabIconFile.Follow(api, identity, answer.Lab?.Icon, stop).ConfigureAwait(false);
    }

    /// <summary>the service stops: the computer shows offline right away instead of after three minutes</summary>
    public static void Bye()
    {
        try
        {
            var settings = Settings.Read();
            var identity = Identity.Load();
            if (settings.Server is null || identity is null || identity.Server != settings.Server)
            {
                return;
            }

            using var api = new ServerApi(settings.Server, settings.Fingerprint, TimeSpan.FromSeconds(3));
            var request = new JoinRequest { Computer = Machine.Name };
            api.Post<CheckInAnswer>("api/clients/bye", request, identity.Key, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // three minutes, then
        }
    }

    // this computer isn't, or not anymore, one of the server's
    private static Status LetGo(Status status, string state)
    {
        status.State = state;
        Watch.Follow(null);
        Lock(status, false, null);
        return status.Save();
    }

    private Status Unreachable(Status status, string problem)
    {
        status.State = Status.Unreachable;
        status.Problem = problem;

        // it hears why this computer was away once it's back
        Problems.Note("connection", $"Could not reach the server: {problem}");
        if (isHeld)
        {
            TryWrite(Removal.Unreached);
        }

        // what the server allowed before is good until its time is up
        Lock(status, isHeld, isHeld ? Removal.Until : null);
        return status.Save();
    }

    // if it may be uninstalled, and until when. The installer reads that from the registry
    private static void Lock(Status status, bool isJoined, DateTime? until)
    {
        TryWrite(() =>
        {
            var why = Removal.Apply(isJoined, until);
            if (why == Unlocked.Offline)
            {
                // or a blocked computer is cut off for good
                NetBlock.LetGo();
                Watch.LetGo();
            }

            status.Locked = why == Unlocked.Locked;
            Guard.Set(status.Locked || NetBlock.Blocked);
            status.RemovalUntil = why switch
            {
                Unlocked.ByServer => until,
                Unlocked.ByCode => Removal.CodeUntil,
                _ => null,
            };
            status.Unlocked = why switch
            {
                Unlocked.ByCode => Status.ByCode,
                Unlocked.Offline => Status.ByOffline,
                _ => null,
            };
        });
    }

    // --check-in without administrator rights can't write to the registry
    private static void TryWrite(Action write)
    {
        try
        {
            write();
        }
        catch (Exception e) when (Errors.IsNoAccess(e))
        {
            // it stays as it was
        }
    }
}
