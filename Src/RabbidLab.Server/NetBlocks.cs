using System.Globalization;
using System.Net;
using RabbidLab.Shared;

namespace RabbidLab.Server;

public sealed record BlockForm(string? Why = null);

/// <summary>blocking a computer's network. The client keeps its own connection to us, so it can always be unblocked from here</summary>
public static class NetBlocks
{
    /// <summary>older clients can't block</summary>
    public const string Since = "1.1.506";
    public const int MostWhy = 200;

    public static bool Can(Client client) => Version.TryParse(client.Version, out var version) && version >= Version.Parse(Since);

    /// <summary>the client on this server. Checks the address too, any computer can lie about its name</summary>
    public static bool ThisServer(Client client) =>
        string.Equals(client.Computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
        && IPAddress.TryParse(client.Address, out var address)
        && Addresses.OnServer(address);

    /// <summary>what the page gets, null when it isn't blocked</summary>
    public static object? View(Client client)
    {
        if (client.Blocked is null)
        {
            return null;
        }
        return new
        {
            since = client.Blocked,
            by = client.BlockedBy,
            why = client.BlockedWhy,
            seen = client.BlockSeen, // the computer said it's really in place
            unblocking = client.UnblockAsked is not null,
        };
    }

    /// <summary>what a client is told when it checks in</summary>
    public static (bool Block, string? Why) Wanted(Client? client) =>
        client is { Blocked: not null, UnblockAsked: null } ? (true, client.BlockedWhy) : (false, null);

    /// <summary>a client checked in, compare its side of the block with ours</summary>
    public static void CheckedIn(Client client, CheckInForm form, Clients clients, ActivityLog log, DeviceActivity activity, string? from)
    {
        var isDate = DateTime.TryParse(form.BlockedSince, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date);
        DateTime? since = isDate ? date.ToUniversalTime() : null;
        var sender = $"The client on {client.Computer}";

        switch (clients.Network(client.Id, form.Blocked == true, since, form.BlockedWhy, form.Opened, form.Dc == true))
        {
            case Clients.NetOpened:
                var opened = $"Unblocked {HowOpened(form.Opened)}.";
                log.Record(
                    sender,
                    from,
                    "clients",
                    "client.unblock.local",
                    $"The network on {client.Computer} was unblocked at the computer",
                    "warning",
                    opened);
                activity.Note(client.Id, DeviceActivity.Task, "Network unblocked at the computer", opened, client.User, bad: true);
                break;

            case Clients.NetAdopted:
                var why = string.IsNullOrWhiteSpace(form.BlockedWhy) ? "Its client blocked it." : form.BlockedWhy.Trim();
                log.Record(sender, from, "clients", "client.block.self", $"{sender} blocked its network", "warning", why);
                activity.Note(client.Id, DeviceActivity.Watch, "Network blocked by the client", why, null, bad: true);
                break;

            case Clients.NetBlocked:
                activity.Note(client.Id, DeviceActivity.Task, "Network blocked", "The block that was waiting is in place.", client.BlockedBy, bad: true);
                break;

            case Clients.NetUnblocked:
                activity.Note(client.Id, DeviceActivity.Task, "Network unblocked", "The unblock that was waiting is done.", null);
                break;
        }
    }

    private static string HowOpened(string? how) => how switch
    {
        "admin" => "by an administrator of the computer, after a day without this server",
        "offline" => "by its client, when its days without this server were up",
        _ => "with its uninstall code",
    };
}
