using System.Text.RegularExpressions;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>who is in each computer's Administrators group</summary>
public static partial class LocalAdminsApi
{
    private const int MaxChanges = 20;
    private const int LongestName = 256;

    // older clients don't know this order
    private static readonly Version FirstClient = new(1, 1, 183);

    public static void MapLocalAdminsApi(this WebApplication app)
    {
        app.MapGet("/api/devices/admins", GetAdmins);
        app.MapPost("/api/windows/{id}/admins", ChangeAdmins);
    }

    private static async Task<IResult> GetAdmins(
        HttpContext context,
        Clients clients,
        Inventories inventories,
        IWindowsAccounts windows,
        IAdminGroups groups,
        TimeProvider clock)
    {
        if (!Access.Can(context, Permissions.WindowsView))
        {
            return Access.NotAllowed();
        }

        var computers = new List<object>();
        var members = new List<WindowsMember>();
        if (await windows.ReadAdmins(context.RequestAborted) is { } here)
        {
            computers.Add(new
            {
                id = WindowsOrders.ThisServer,
                computer = Environment.MachineName,
                server = true,
                online = true,
                version = Product.Version,
                @checked = clock.GetUtcNow().UtcDateTime,
                admins = here.Admins,
                locals = here.Locals,
            });
            members.AddRange(here.Admins);
        }

        var allowed = clients
            .All()
            .Where(client => client.Approved is not null && DeviceGroups.Can(context, Permissions.WindowsView, client));
        foreach (var client in allowed)
        {
            var inventory = inventories.Get(client.Id);
            computers.Add(new
            {
                id = client.Id,
                computer = client.Computer,
                server = false,
                online = clients.IsOnline(client),
                version = client.Version,
                @checked = inventory?.AdminsChecked,
                admins = inventory?.Admins,
                locals = inventory?.Locals,
            });
            members.AddRange(inventory?.Admins ?? []);
        }

        return Results.Ok(new { computers, groups = await OpenGroups(members, groups, context.RequestAborted) });
    }

    // null when AD can't be read from here
    private static async Task<Dictionary<string, AdminGroup>?> OpenGroups(
        List<WindowsMember> members,
        IAdminGroups groups,
        CancellationToken stop)
    {
        var sids = members
            .Where(member => member.Kind == "group")
            .Select(member => member.Sid)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return sids.Count == 0 ? [] : await groups.People(sids, stop);
    }

    private static async Task<IResult> ChangeAdmins(
        string id,
        AdminsForm form,
        HttpContext context,
        WindowsOrders orders,
        Clients clients,
        IWindowsAccounts windows,
        Inventories inventories,
        ActivityLog log)
    {
        var add = Clean(form.Add);
        var remove = Clean(form.Remove);
        if (FindProblem(add, remove) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var isHere = id == WindowsOrders.ThisServer;
        if (!isHere && DescribeTooOld(clients.Find(id)) is { } tooOld)
        {
            return Results.Conflict(new { error = tooOld });
        }

        // names for the log, the page only sends SIDs
        var before = isHere ? (await windows.ReadAdmins(context.RequestAborted))?.Admins : inventories.Get(id)?.Admins;
        var removed = remove.Select(sid => NameOf(sid, before)).ToList();
        var order = new AccountOrder { Action = AccountOrder.Admins, Add = add, Remove = remove };
        return await orders.Run(context, new WindowsOrder(id, Permissions.WindowsChange, order, Confirm: true), (computer, answer) =>
        {
            if (!isHere && answer.Admins is { } admins)
            {
                inventories.SetAdmins(id, admins, null);
            }

            var title = $"Changed Administrators group membership on {computer}{MembershipWords.Members(add, removed)}";
            log.Record(context, "users", "windows.admins", title, DirectoryApi.ResultOf(answer.Warning), answer.Warning, target: computer);
            return Results.Ok(new { warning = answer.Warning, admins = answer.Admins });
        });
    }

    private static List<string> Clean(List<string>? names) =>
        [
            .. (names ?? [])
                .Select(name => name?.Trim() ?? "")
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];

    private static string? FindProblem(List<string> add, List<string> remove)
    {
        if (add.Count + remove.Count is 0 or > MaxChanges)
        {
            return $"Add or remove between 1 and {MaxChanges} members at a time.";
        }

        if (add.Find(name => !IsAccountName(name)) is { } bad)
        {
            return $"{bad} is not a valid account name. Use DOMAIN\\name for a domain user or group, or the name of a local account.";
        }

        return remove.TrueForAll(sid => SidShape().IsMatch(sid)) ? null : "Specify the members to remove by SID.";
    }

    // name or DOMAIN\name
    private static bool IsAccountName(string name) =>
        name.Length <= LongestName
        && !name.Any(char.IsControl)
        && name.Count(letter => letter == '\\') <= 1
        && !name.StartsWith('\\')
        && !name.EndsWith('\\');

    private static string? DescribeTooOld(Client? client)
    {
        if (!Version.TryParse(client?.Version, out var version) || version >= FirstClient)
        {
            return null;
        }

        return $"The client on {client!.Computer} is version {client.Version}, which cannot change the Administrators group. "
            + $"It updates to {Product.ClientVersion} automatically within a few minutes.";
    }

    private static string NameOf(string sid, List<WindowsMember>? members) =>
        members?.Find(member => string.Equals(member.Sid, sid, StringComparison.OrdinalIgnoreCase))?.Name ?? sid;

    [GeneratedRegex(@"^S-1-\d+(-\d+){1,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex SidShape();
}
