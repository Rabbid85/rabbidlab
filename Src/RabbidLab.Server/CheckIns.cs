using System.Security.Cryptography;
using System.Text;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>what a client sends every 5 minutes. Drives are in it so a disk alert doesn't wait for the daily inventory</summary>
public sealed record CheckInForm(
    string? Computer,
    string? Os,
    string? Version,
    string? User,
    string? Code = null,
    string? CodeUsed = null,
    List<ProblemForm>? Problems = null,
    List<DeviceDisk>? Disks = null,
    bool? Blocked = null,
    string? BlockedSince = null,
    string? BlockedWhy = null,
    string? Opened = null,
    string? OpenedAt = null,
    bool? Dc = null,
    bool? Laptop = null,
    string? Failed = null);

/// <summary>takes a check-in and tells the client what to do next</summary>
public sealed class CheckIns(
    Clients clients,
    ClientRollout rollout,
    DevicePolicies policies,
    Inventories inventories,
    Watching watching,
    HelpRequests help,
    Workflows workflows,
    ServerIdentity identity,
    SettingsStore settings,
    IConfiguration config,
    ActivityLog log,
    DeviceActivity activity)
{
    // how it looked before this check-in
    private sealed record LastTime(bool WasOnline, string? Version, DateTime Seen, bool Stopped);

    public IResult CheckIn(HttpContext context, CheckInForm form)
    {
        if (ClientAuth.Credentials(context) is not var (id, secret))
        {
            return ClientAuth.Unknown();
        }

        var address = ActivityLog.Address(context);
        if (clients.Leaving(id, secret) is var (leaving, isFirst))
        {
            if (isFirst)
            {
                var told = $"The client on {leaving.Computer} was told to uninstall";
                Record(leaving, address, "client.left", told, "ok", "It was decommissioned");
                activity.Note(leaving.Id, DeviceActivity.Link, "Client told to uninstall", "The computer was decommissioned.");
            }
            return TellToUninstall(leaving, form);
        }

        var lastTime = Before(id);
        if (clients.CheckIn(id, secret, form, address) is not { } checkIn)
        {
            return ClientAuth.Unknown();
        }

        var client = checkIn.Client;
        RecordNews(checkIn, address);
        if (lastTime is not null)
        {
            RecordReturn(client, lastTime, form, address);
        }

        var version = NextVersion(client, form);
        if (client.Approved is not null)
        {
            TakeReport(client, form, address);
        }
        return Answer(client, version);
    }

    private LastTime? Before(string id)
    {
        if (clients.Find(id) is not { Approved: not null } client)
        {
            return null;
        }
        return new LastTime(clients.IsOnline(client), client.Version, client.Stopped ?? client.LastSeen, client.Stopped is not null);
    }

    private void RecordNews(CheckInResult checkIn, string? address)
    {
        var client = checkIn.Client;
        if (checkIn.OldName is { } oldName)
        {
            var renamed = $"{oldName} now calls itself {client.Computer}";
            var warning = $"{renamed}, the name of another computer in Devices. Check it is the computer you think before you send it work.";
            var isTaken = checkIn.NameTaken;
            Record(
                client,
                address,
                "client.renamed",
                $"Computer renamed from {oldName} to {client.Computer}",
                isTaken ? "warn" : "ok",
                isTaken ? warning : null);
            activity.Note(client.Id, DeviceActivity.Task, "Computer renamed", isTaken ? warning : renamed + ".", client.User, bad: isTaken);
        }

        if (checkIn.CodeUsed)
        {
            Record(client, address, "client.code.used", $"Uninstall code used on {client.Computer}", "ok");
            activity.Note(
                client.Id,
                DeviceActivity.Task,
                "Uninstall code used",
                "Entered on the computer. Uninstalling is allowed for one hour.",
                client.User);
        }
    }

    private void RecordReturn(Client client, LastTime lastTime, CheckInForm form, string? address)
    {
        if (!lastTime.WasOnline)
        {
            workflows.CameOnline(client);
        }

        var failed = FailedVersion(client, lastTime, form);
        activity.CheckedIn(client, lastTime.Version, lastTime.Seen, lastTime.Stopped, failed);
        if (failed is null)
        {
            return;
        }

        var nobodyElse = $"No other computer gets client {failed}. The next version is installed as usual.";
        Record(
            client,
            address,
            "client.rollback",
            $"Client on {client.Computer} rolled back from {failed} to {client.Version}",
            "warn",
            failed == Product.ClientVersion ? nobodyElse : null);
    }

    // a new client can break before it ever checks in, then only the old one knows
    private string? FailedVersion(Client client, LastTime lastTime, CheckInForm form)
    {
        if (clients.WentBack(client.Id, form.Failed))
        {
            return form.Failed;
        }
        return DeviceActivity.RolledBack(lastTime.Version, client.Version) ? lastTime.Version : null;
    }

    private string? NextVersion(Client client, CheckInForm form)
    {
        var version = rollout.VersionFor(client, form.Failed, out var missing);
        if (missing is not null)
        {
            log.Record(
                Product.Title,
                null,
                "clients",
                "client.stopped",
                $"Client {Product.ClientVersion} stopped after {missing} computers did not check in again",
                "warn",
                "They were given it more than an hour ago. No other computer gets it until they check in.");
        }
        return version;
    }

    private void TakeReport(Client client, CheckInForm form, string? address)
    {
        if (form.Problems is { Count: > 0 } problems)
        {
            clients.AddProblems(client.Id, problems);
        }

        if (form.Disks is { Count: > 0 } disks)
        {
            inventories.SetDisks(client.Id, disks);
        }

        // older clients can't block
        if (form.Blocked is not null)
        {
            NetBlocks.CheckedIn(client, form, clients, log, activity, address);
        }
    }

    private IResult Answer(Client client, string? version)
    {
        var policy = policies.For(client);
        var isApproved = client.Approved is not null;
        var (block, blockWhy) = NetBlocks.Wanted(client);
        return Results.Ok(new
        {
            approved = isApproved,
            rejected = client.Rejected is not null,
            version,
            removalUntil = clients.RemovalUntil(client)?.ToString("o"),
            uninstall = clients.TakeUninstall(client.Id),
            code = client.CodeCheck,
            unlockAfterDays = policy.Unlock,
            identity = PublicKey(),
            tls = ClientFiles.KeyFingerprint(config),
            lab = Look(settings.Current),
            help = help.ForClient(policy),
            watch = isApproved ? watching.ForClient(client, policy.Watch) : null,
            block,
            blockWhy,
        });
    }

    private IResult TellToUninstall(Client client, CheckInForm form)
    {
        var policy = policies.For(client);
        return Results.Ok(new
        {
            approved = false,
            version = form.Version,
            uninstall = true,
            code = client.CodeCheck,
            unlockAfterDays = policy.Unlock,
            identity = PublicKey(),
            tls = ClientFiles.KeyFingerprint(config),
            lab = Look(settings.Current),
            help = help.ForClient(policy),
        });
    }

    private object PublicKey()
    {
        var (modulus, exponent) = identity.Public();
        return new { modulus, exponent };
    }

    // name, color and icon for the client's window. It only fetches the icon when the hash changes
    private static object Look(ConsoleSettings settings)
    {
        var labName = string.IsNullOrWhiteSpace(settings.LabName) ? null : settings.LabName;
        var hasIcon = !string.IsNullOrEmpty(settings.LabIcon);
        return new
        {
            name = settings.ClientName ?? labName,
            entry = InstallEntry.Client(settings.ClientName),
            accent = settings.Accent,
            icon = hasIcon ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(settings.LabIcon!)))[..16] : null,
        };
    }

    private void Record(Client client, string? address, string action, string text, string result, string? detail = null) =>
        log.Record($"The client on {client.Computer}", address, "clients", action, text, result, detail);
}
