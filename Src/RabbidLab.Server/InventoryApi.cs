using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>the inventory clients send in, and what the pages read from it</summary>
public static class InventoryApi
{
    public static void MapInventoryApi(this WebApplication app)
    {
        app.MapPost("/api/clients/inventory", Take);
        app.MapPost("/api/clients/inventory/same", StillTheSame);
        app.MapGet("/api/clients/{id}/inventory", OfComputer);
        app.MapGet("/api/clients/{id}/activity", Activity);
        app.MapGet("/api/devices/software", Software);
        app.MapGet("/api/devices/printers", Printers);
        app.MapGet("/api/devices/printers/supplies", Supplies);
        app.MapGet("/api/devices/updates", Updates);
    }

    /// <summary>the few facts the list shows, the rest is read when a computer is opened</summary>
    public static object? Summary(DeviceInventory? inventory)
    {
        if (inventory is null)
        {
            return null;
        }

        // null until Windows Update has answered once
        int? missing = inventory.MissingChecked is null ? null : inventory.Missing.Count(update => !update.Definition);
        return new
        {
            manufacturer = inventory.Manufacturer,
            model = inventory.Model,
            serial = inventory.Serial,
            processor = inventory.Processor,
            memory = inventory.Memory,
            started = inventory.Started,
            restartNeeded = inventory.RestartNeeded,
            antivirus = inventory.Antivirus,
            bitLocker = inventory.BitLocker,
            disk = FreeOnC(inventory),
            missing,
            missingChecked = inventory.MissingChecked,
            lastUpdate = LastUpdate(inventory),
            software = inventory.Software.Count,
            mac = inventory.Nics?.FirstOrDefault()?.Mac, // wired ones come first
            gp = GroupPolicy(inventory.GroupPolicy),
            received = inventory.Received,
        };
    }

    private static IResult Take(
        DeviceInventory inventory,
        HttpContext context,
        Clients clients,
        Inventories inventories,
        Workflows workflows,
        DeviceActivity activity)
    {
        if (ClientAuth.Caller(context, clients) is not { } client)
        {
            return ClientAuth.Unknown();
        }

        if (client.Approved is null)
        {
            return ClientAuth.Pending();
        }

        var before = inventories.Get(client.Id);
        inventories.Set(client.Id, inventory);
        workflows.InventoryChanged(client, before, inventory);
        activity.Inventory(client, before, inventory);
        return Results.Ok();
    }

    // 404 when we have none, then the client sends all of it
    private static IResult StillTheSame(HttpContext context, Clients clients, Inventories inventories)
    {
        if (ClientAuth.Caller(context, clients) is not { } client)
        {
            return ClientAuth.Unknown();
        }

        if (client.Approved is null)
        {
            return ClientAuth.Pending();
        }
        return inventories.Same(client.Id) ? Results.Ok() : Results.NotFound();
    }

    private static IResult OfComputer(string id, HttpContext context, Clients clients, Inventories inventories)
    {
        if (RefuseToShow(context, clients, id) is { } refused)
        {
            return refused;
        }

        var inventory = inventories.Get(id);
        var canSeeAccounts = Access.Can(context, Permissions.WindowsView);
        return Results.Ok(new { inventory = canSeeAccounts ? (object?) inventory : WithoutAccounts(inventory) });
    }

    // what ran on it is only for people who can see jobs
    private static IResult Activity(
        string id, string? since, string? until, HttpContext context, Clients clients, DeviceActivity activity)
    {
        if (RefuseToShow(context, clients, id) is { } refused)
        {
            return refused;
        }

        var from = SentTime.Read(since) ?? DateTime.MinValue;
        var to = SentTime.Read(until) ?? DateTime.MaxValue;
        var tasks = DeviceAccess.SeesJobs(context);
        var entries = activity.Read(id, from, to, tasks);
        return Results.Ok(new { entries, days = DeviceActivity.Days, tasks });
    }

    private static IResult Software(HttpContext context, Clients clients, Inventories inventories)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var installs = Visible(context, clients)
            .SelectMany(client => (inventories.Get(client.Id)?.Software ?? []).Select(program => (Client: client, Program: program)));
        var programs = installs
            .GroupBy(x => $"{x.Program.Name}\n{x.Program.Publisher}".ToUpperInvariant())
            .Select(same => new
            {
                name = same.First().Program.Name,
                publisher = same.First().Program.Publisher,
                versions = same
                    .Select(x => x.Program.Version ?? "")
                    .Where(version => version.Length > 0)
                    .Distinct()
                    .OrderBy(version => version, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                computers = same
                    .Select(x => new
                    {
                        id = x.Client.Id,
                        computer = x.Client.Computer,
                        version = x.Program.Version,
                        installed = x.Program.Installed,
                    })
                    .DistinctBy(x => x.id)
                    .OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
            })
            .OrderBy(program => program.name, StringComparer.OrdinalIgnoreCase);
        return Results.Ok(programs);
    }

    private static IResult Printers(HttpContext context, Clients clients, Inventories inventories)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var computers = Visible(context, clients)
            .Select(client => (Client: client, Inventory: inventories.Get(client.Id)))
            .ToList();
        var printers = computers
            .SelectMany(x => (x.Inventory?.Printers ?? []).Select(printer => (x.Client, Printer: printer)))
            .GroupBy(x => $"{x.Printer.Name}\n{x.Printer.Address}".ToUpperInvariant())
            .Select(same => new
            {
                name = same.First().Printer.Name,
                kind = same.First().Printer.Kind,
                address = same.First().Printer.Address,
                ip = same.Select(x => PrinterDevices.IpOf(x.Printer)).FirstOrDefault(ip => ip is not null),
                drivers = same
                    .Select(x => x.Printer.Driver ?? "")
                    .Where(driver => driver.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                computers = same
                    .Select(x => new
                    {
                        id = x.Client.Id,
                        computer = x.Client.Computer,
                        driver = x.Printer.Driver,
                        port = x.Printer.Port,
                        offline = x.Printer.Offline,
                        shared = x.Printer.Shared,
                    })
                    .DistinctBy(x => x.id)
                    .OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
            })
            .OrderBy(printer => printer.name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Add a printer picks from these drivers
        var drivers = computers
            .Select(x => new
            {
                id = x.Client.Id,
                computer = x.Client.Computer,
                read = x.Inventory?.Printers is not null,
                drivers = x.Inventory?.PrinterDrivers ?? [],
            })
            .ToList();
        return Results.Ok(new { printers, computers = drivers });
    }

    // asks the printers over SNMP, what they said is kept for 6 hours
    private static async Task<IResult> Supplies(
        bool? again,
        HttpContext context,
        Clients clients,
        Inventories inventories,
        PrintServers servers,
        PrinterDevices devices)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var onComputers = Visible(context, clients)
            .SelectMany(client => inventories.Get(client.Id)?.Printers ?? [])
            .Select(PrinterDevices.IpOf)
            .OfType<string>();
        var onServers = Access.Can(context, Permissions.AdView) ? servers.Addresses().Where(PrinterDevices.Private) : [];
        var (answers, asking) = await devices.Read(onComputers.Concat(onServers), again == true, context.RequestAborted);
        return Results.Ok(new { devices = answers, asking });
    }

    private static IResult Updates(HttpContext context, Clients clients, Inventories inventories)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var found = new List<(Client Client, DeviceUpdate Update, bool IsMissing)>();
        foreach (var client in Visible(context, clients))
        {
            if (inventories.Get(client.Id) is { } inventory)
            {
                found.AddRange(inventory.Missing.Select(update => (client, update, true)));
                found.AddRange(inventory.Updates.Select(update => (client, update, false)));
            }
        }

        // no KB number on some of them, then it goes by title
        var updates = found
            .GroupBy(x => (x.Update.Kb.Length > 0 ? x.Update.Kb : x.Update.Title ?? "").ToUpperInvariant())
            .Select(same => new
            {
                kb = same.First().Update.Kb,
                title = same.Select(x => x.Update.Title).FirstOrDefault(title => !string.IsNullOrEmpty(title)),
                kind = same.Select(x => x.Update.Kind).FirstOrDefault(kind => !string.IsNullOrEmpty(kind)),
                missing = same
                    .Where(x => x.IsMissing)
                    .Select(x => new { id = x.Client.Id, computer = x.Client.Computer })
                    .DistinctBy(x => x.id)
                    .OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                installed = same
                    .Where(x => !x.IsMissing)
                    .Select(x => new { id = x.Client.Id, computer = x.Client.Computer, on = x.Update.Installed })
                    .DistinctBy(x => x.id)
                    .OrderBy(x => x.computer, StringComparer.OrdinalIgnoreCase)
                    .ToList(),
            })
            .OrderByDescending(update => update.missing.Count)
            .ThenByDescending(update => update.kb, StringComparer.OrdinalIgnoreCase);
        return Results.Ok(updates);
    }

    // decommissioned ones can still be opened
    private static IResult? RefuseToShow(HttpContext context, Clients clients, string id)
    {
        if (!Access.Can(context, Permissions.SeatsView))
        {
            return Access.NotAllowed();
        }

        var client = clients.Find(id) ?? clients.FindGone(id);
        return client is not null && DeviceGroups.Can(context, Permissions.SeatsView, client) ? null : DeviceGroups.Gone();
    }

    private static IEnumerable<Client> Visible(HttpContext context, Clients clients) =>
        clients.All().Where(client => client.Approved is not null && DeviceGroups.Can(context, Permissions.SeatsView, client));

    private static JsonObject? WithoutAccounts(DeviceInventory? inventory)
    {
        if (JsonSerializer.SerializeToNode(inventory, JsonStyle.Compact) is not JsonObject fields)
        {
            return null;
        }

        fields.Remove("admins");
        fields.Remove("locals");
        fields.Remove("adminsChecked");
        return fields;
    }

    // percent
    private static int? FreeOnC(DeviceInventory inventory)
    {
        var disk = inventory.Disks.FirstOrDefault(d => d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase));
        return disk is { Total: > 0 } ? (int) Math.Round(100.0 * disk.Free / disk.Total) : null;
    }

    private static object? LastUpdate(DeviceInventory inventory) => inventory.Updates
        .Where(update => !string.IsNullOrEmpty(update.Installed))
        .OrderByDescending(update => update.Installed, StringComparer.Ordinal)
        .Select(update => new { kb = update.Kb, installed = update.Installed })
        .FirstOrDefault();

    private static object? GroupPolicy(DeviceGroupPolicy? policy)
    {
        if (policy is null)
        {
            return null;
        }

        var computer = policy.Computer;
        var user = policy.User;
        var gpos = new[] { computer?.Applied, computer?.Denied, user?.Applied, user?.Denied }.SelectMany(list => list ?? []);
        return new
        {
            refreshed = computer?.Refreshed,
            took = computer?.Took,
            som = computer?.Som,
            computer = computer?.Applied.Count,
            user = user?.Applied.Count,
            who = user?.Who,
            errors = policy.Errors.Count(error => !error.Warning),
            warnings = policy.Errors.Count(error => error.Warning),
            gpos = gpos.Select(gpo => gpo.Id).Distinct(),
            minLength = policy.Local?.MinLength,
            firewall = policy.Local?.Firewall,
            rdp = policy.Local?.Rdp,
        };
    }
}
