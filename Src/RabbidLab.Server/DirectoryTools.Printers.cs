using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    private const string PrintQueues = "(objectCategory=printQueue)";

    // no point waiting on a server nobody has seen for this long
    private static readonly TimeSpan ServerGone = TimeSpan.FromDays(60);

    public async Task<(List<AdPrinter> Printers, bool More)> Printers(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var rows = await ad.FindAll(
            PrintQueues,
            "printerName",
            "shortServerName",
            "serverName",
            "uNCName",
            "driverName",
            "location",
            "description",
            "portName");

        var printers = rows
            .Select(ToPrinter)
            .Where(printer => printer.Name.Length > 0)
            .OrderBy(printer => printer.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return (printers, rows.Count >= Limit);
    }

    private static AdPrinter ToPrinter(LdapRow row) =>
        new(
            row.Text("printerName") ?? "",
            row.Text("shortServerName") ?? row.Text("serverName"),
            row.Text("uNCName"),
            row.Text("driverName"),
            row.Text("location"),
            row.Text("description"),
            row.Text("portName"));

    public async Task<List<AdServer>> PrintServerCandidates(CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var found = new Dictionary<string, AdServer>(StringComparer.OrdinalIgnoreCase);
        var servers = await ad.Connection.Find(
            ad.BaseDn,
            "(&(objectCategory=computer)(operatingSystem=*Server*))",
            true,
            ["name", "dNSHostName", "userAccountControl", "lastLogonTimestamp"],
            Ldap.WholeDomain,
            stop);

        foreach (var server in servers.Where(IsInUse))
        {
            if (server.Text("name") is { Length: > 0 } name && server.Text("dNSHostName") is { Length: > 0 } host)
            {
                found[name] = new AdServer(name, host);
            }
        }

        // anything that published a printer shares printers, even if it's a desktop
        var queues = await ad.Connection.Find(
            ad.BaseDn,
            PrintQueues,
            true,
            ["shortServerName", "serverName"],
            Ldap.WholeDomain,
            stop);
        foreach (var queue in queues)
        {
            if (queue.Text("serverName") is { Length: > 0 } host)
            {
                var name = queue.Text("shortServerName") is { Length: > 0 } shortName ? shortName : host.Split('.')[0];
                found.TryAdd(name, new AdServer(name, host));
            }
        }

        return [.. found.Values.OrderBy(server => server.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static bool IsInUse(LdapRow computer)
    {
        if (((computer.Number("userAccountControl") ?? 0) & Disabled) != 0)
        {
            return false;
        }

        // never signed in could just be brand new
        return ReadFileTime(computer.Number("lastLogonTimestamp")) is not { } seen || DateTime.UtcNow - seen <= ServerGone;
    }
}
