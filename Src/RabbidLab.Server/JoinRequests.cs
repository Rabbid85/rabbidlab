using System.Security;
using Microsoft.Win32;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Proof is only sent by this server's own client. Ticket is from a Windows we just installed</summary>
public sealed record JoinForm(string? Computer, string? Os, string? Version, string? Proof = null, string? Ticket = null);

/// <summary>30 joins in ten minutes from one address, so nobody floods Devices</summary>
public sealed class JoinLimiter(TimeProvider clock) : Limiter(30, clock, byAddress: true);

/// <summary>a new client asking to be let in</summary>
public sealed class JoinRequests(
    Clients clients,
    JoinLimiter limiter,
    Installs installs,
    Workflows workflows,
    ActivityLog log,
    DeviceActivity activity)
{
    public IResult Join(HttpContext context, JoinForm form)
    {
        var address = ActivityLog.Address(context);
        if (!limiter.Take(address))
        {
            return TooMany("Too many connection attempts from this address. Wait a few minutes and try again.");
        }

        var name = form.Computer?.Trim() ?? "";
        if (name.Length is 0 or > 64)
        {
            limiter.GiveBack(address);
            return Results.BadRequest(new { error = "Computer name is required." });
        }

        if (WaitingInstall(form) is { } install)
        {
            return InstallsApi.Joined(context, install, form) is var (installed, itsSecret)
                ? Accepted(installed, itsSecret)
                : TooMany("Devices is full. Remove some computers first.");
        }

        var isBack = clients.Gone().Any(c => string.Equals(c.Computer, name, StringComparison.OrdinalIgnoreCase));
        var joining = new JoiningComputer(name, form.Os, form.Version, address);
        var result = clients.Join(joining, IsThisServer(context, name, form.Proof));
        if (result.Client is not { } client)
        {
            return Refused(result.Problem);
        }

        // one that joins over and over is one line in the log, not hundreds
        if (!result.Again)
        {
            Record(client, address, isBack);
            workflows.Happened(Workflows.Approved, client);
        }
        return Accepted(client, result.Secret);
    }

    // once it's done, only a client that never checked in may use the ticket again
    private Install? WaitingInstall(JoinForm form)
    {
        if (installs.ForJoin(form.Ticket) is not { } install)
        {
            return null;
        }

        var canJoin = install.State != Installs.Done || clients.Find(install.Client!) is { Fresh: true };
        return canJoin ? install : null;
    }

    private void Record(Client client, string? address, bool isBack)
    {
        var isWaiting = client.Approved is null;
        var again = isBack ? " again after it was decommissioned" : "";
        var pending = isWaiting ? " and is pending approval" : "";
        log.Record(
            $"The client on {client.Computer}",
            address,
            "clients",
            "client.join",
            $"{client.Computer} connected{again}{pending}",
            "ok");
        activity.Note(
            client.Id,
            DeviceActivity.Link,
            isBack ? "Client installed again" : "Client connected",
            isWaiting ? "Pending approval." : "Approved automatically.");
    }

    private static IResult Accepted(Client client, string? secret) => Results.Ok(new
    {
        id = client.Id,
        secret,
        approved = client.Approved is not null,
        version = Product.ClientVersion,
    });

    // a rejected client stops asking when it sees rejected
    private static IResult Refused(string? problem) => problem == Clients.RejectedText
        ? Results.Json(new { error = problem, rejected = true }, statusCode: StatusCodes.Status403Forbidden)
        : TooMany(problem);

    private static IResult TooMany(string? error) => Results.Json(new { error }, statusCode: StatusCodes.Status429TooManyRequests);

    private static bool IsThisServer(HttpContext context, string name, string? proof) =>
        Addresses.OnServer(context.Connection.RemoteIpAddress)
        && string.Equals(name, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
        && IsProven(proof);

    // a normal user on this server can't open that key, so can't join as the server
    private static bool IsProven(string? proof)
    {
        if (!OperatingSystem.IsWindows() || proof is not { Length: 64 })
        {
            return false;
        }

        try
        {
            using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = machine.OpenSubKey(@"SOFTWARE\Rabbid Lab\Client\Join");
            return key?.GetValue("Proof") is string kept && SecretText.Same(kept, proof);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException)
        {
            return false;
        }
    }
}
