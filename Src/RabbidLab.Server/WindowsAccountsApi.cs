using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>local accounts on this server and on the computers in Devices</summary>
public static class WindowsAccountsApi
{
    public static void MapWindowsAccountsApi(this WebApplication app)
    {
        app.MapGet("/api/windows/computers", GetComputers);
        app.MapGet("/api/windows/{id}/accounts", GetAccounts);
        app.MapPost("/api/windows/{id}/accounts", CreateAccount);
        MapChanges(app);
    }

    private static IResult GetComputers(HttpContext context, Clients clients, WindowsOrders orders)
    {
        if (!Access.Can(context, Permissions.WindowsView))
        {
            return Access.NotAllowed();
        }

        var address = Addresses.Normal(ActivityLog.Address(context));
        var computers = new List<object>();
        if (OperatingSystem.IsWindows())
        {
            computers.Add(DescribeServer(address));
        }

        var allowed = clients
            .All()
            .Where(client => client.Approved is not null && DeviceGroups.Can(context, Permissions.WindowsView, client));
        computers.AddRange(allowed.Select(client => Describe(client, address, clients, orders)));
        return Results.Ok(computers);
    }

    private static object DescribeServer(string? address) => new
    {
        id = WindowsOrders.ThisServer,
        name = Environment.MachineName,
        server = true,
        os = WindowsVersion.Name(),
        online = true,
        ready = true,
        why = (string?)null,
        user = (string?)null,
        here = address is "127.0.0.1" or "::1",
        lastSeen = (DateTime?)null,
        version = Product.Version,
    };

    private static object Describe(Client client, string? address, Clients clients, WindowsOrders orders)
    {
        var why = orders.WhyNot(client);
        return new
        {
            id = client.Id,
            name = client.Computer,
            server = false,
            os = client.Os,
            online = clients.IsOnline(client),
            ready = why is null,
            why,
            user = client.User,
            here = address is not null && Addresses.Normal(client.Address) == address,
            lastSeen = client.LastSeen,
            version = client.Version,
        };
    }

    private static Task<IResult> GetAccounts(string id, HttpContext context, WindowsOrders orders, Inventories inventories)
    {
        var order = new WindowsOrder(id, Permissions.WindowsView, new AccountOrder { Action = AccountOrder.List });
        return orders.Run(context, order, (_, answer) =>
        {
            // fresher than the last inventory, so Local admins gets it too
            if (id != WindowsOrders.ThisServer && answer.Admins is { } admins)
            {
                inventories.SetAdmins(id, admins, answer.Accounts);
            }

            return Results.Ok(new
            {
                accounts = answer.Accounts ?? [],
                groups = answer.Groups ?? [],
                admins = answer.Admins,
            });
        });
    }

    private static async Task<IResult> CreateAccount(
        string id,
        WindowsAccountForm form,
        HttpContext context,
        WindowsOrders orders,
        ActivityLog log)
    {
        if (AccountOrder.BadName(form.Name) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        var made = DirectoryApi.MakePassword(form.Password);
        var order = new AccountOrder
        {
            Action = AccountOrder.Create,
            Name = form.Name!.Trim(),
            FullName = form.FullName,
            Description = form.Description,
            NewPassword = made ?? form.Password,
            MustChange = form.MustChange,
            NeverExpires = form.NeverExpires,
            Add = form.Groups ?? [],
        };
        return await orders.Run(context, new WindowsOrder(id, Permissions.WindowsCreate, order, Confirm: true), (computer, answer) =>
        {
            var title = $"Created the local account {order.Name} on {computer}{MembershipWords.Groups(order.Add, [])}";
            log.Record(context, "users", "windows.create", title, DirectoryApi.ResultOf(answer.Warning), answer.Warning, target: computer);
            return Results.Ok(new { warning = answer.Warning, password = made });
        });
    }

    private static void MapChanges(WebApplication app)
    {
        app.MapPost("/api/windows/{id}/accounts/{name}/password", (
            string id,
            string name,
            PasswordReset form,
            HttpContext context,
            WindowsOrders orders,
            ActivityLog log) =>
        {
            var made = DirectoryApi.MakePassword(form.Password);
            var order = new AccountOrder
            {
                Action = AccountOrder.Password,
                Name = name,
                NewPassword = made ?? form.Password,
                MustChange = form.MustChange,
            };
            return orders.Run(context, new WindowsOrder(id, Permissions.WindowsChange, order, Confirm: true), (computer, _) =>
            {
                var title = $"Reset the password for {name} on {computer}{DirectoryApi.MustChangeNote(form)}";
                log.Record(context, "users", "windows.password", title, target: computer);
                return Results.Ok(new { password = made });
            });
        });

        app.MapPost("/api/windows/{id}/accounts/{name}/enable", (
            string id,
            string name,
            OnForm form,
            HttpContext context,
            WindowsOrders orders,
            ActivityLog log) =>
        {
            var order = new AccountOrder { Action = form.On ? AccountOrder.Enable : AccountOrder.Disable, Name = name };
            return orders.Run(context, new WindowsOrder(id, Permissions.WindowsChange, order), (computer, _) =>
            {
                var action = form.On ? "windows.enable" : "windows.disable";
                log.Record(context, "users", action, $"{(form.On ? "Enabled" : "Disabled")} {name} on {computer}", target: computer);
                return Results.Ok();
            });
        });

        app.MapPost("/api/windows/{id}/accounts/{name}/groups", (
            string id,
            string name,
            GroupsForm form,
            HttpContext context,
            WindowsOrders orders,
            ActivityLog log) =>
        {
            var order = new AccountOrder
            {
                Action = AccountOrder.Groups,
                Name = name,
                Add = form.Add ?? [],
                Remove = form.Remove ?? [],
            };
            return orders.Run(context, new WindowsOrder(id, Permissions.WindowsChange, order, Confirm: true), (computer, answer) =>
            {
                var groups = MembershipWords.Groups(order.Add, order.Remove);
                var title = $"Changed group membership for {name} on {computer}{groups}";
                log.Record(
                    context,
                    "users",
                    "windows.groups",
                    title,
                    DirectoryApi.ResultOf(answer.Warning),
                    answer.Warning,
                    target: computer);
                return Results.Ok(new { warning = answer.Warning });
            });
        });

        app.MapPost("/api/windows/{id}/accounts/{name}/delete", (
            string id,
            string name,
            HttpContext context,
            WindowsOrders orders,
            ActivityLog log) =>
        {
            var order = new AccountOrder { Action = AccountOrder.Delete, Name = name };
            return orders.Run(context, new WindowsOrder(id, Permissions.WindowsDelete, order), (computer, _) =>
            {
                log.Record(context, "users", "windows.delete", $"Deleted the local account {name} on {computer}", target: computer);
                return Results.Ok();
            });
        });
    }
}
