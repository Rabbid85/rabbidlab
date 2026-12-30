using System.Collections.Concurrent;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

/// <summary>the Windows accounts of the computer Rabbid Lab is on</summary>
public sealed class FakeWindowsAccounts : IWindowsAccounts
{
    public List<WindowsAccount> Accounts { get; } =
    [
        new() { Name = "Administrator", Enabled = false, BuiltIn = true, Groups = ["Administrators"] },
        new() { Name = "localadmin", Enabled = true, Groups = ["Administrators", "Users"] },
    ];

    public List<WindowsMember> Admins { get; } =
    [
        new() { Name = @"SERVER\Administrator", Sid = "S-1-5-21-1-2-3-500", Kind = "local" },
        new() { Name = @"SERVER\localadmin", Sid = "S-1-5-21-1-2-3-1001", Kind = "local" },
        new() { Name = @"CONTOSO\Domain Admins", Sid = "S-1-5-21-9-8-7-512", Kind = "group" },
    ];

    public Dictionary<string, long> PasswordSet { get; } = new(StringComparer.OrdinalIgnoreCase) { ["localadmin"] = 100 };

    public List<AccountOrder> Orders { get; } = [];

    public ConcurrentQueue<string> Rechecked { get; } = [];

    public Task<(List<WindowsMember> Admins, List<WindowsAccount> Locals)?> ReadAdmins(CancellationToken stop) =>
        Task.FromResult<(List<WindowsMember>, List<WindowsAccount>)?>((Admins, Accounts));

    public Task<string?> Administrator(string name, string password, CancellationToken stop) =>
        Task.FromResult(name == "localadmin" && password == "windows pass" ? "localadmin" : null);

    public Task<WindowsAdminCheck?> Recheck(string name, CancellationToken stop)
    {
        Rechecked.Enqueue(name);
        if (Find(name) is not { } account)
        {
            return Task.FromResult<WindowsAdminCheck?>(new WindowsAdminCheck(false, false, false, null));
        }

        return Task.FromResult<WindowsAdminCheck?>(new WindowsAdminCheck(
            true,
            account.Enabled,
            account.Groups!.Contains("Administrators"),
            PasswordSet.TryGetValue(name, out var set) ? set : null));
    }

    public Task<AccountAnswer> Do(AccountOrder order, CancellationToken stop)
    {
        Orders.Add(order);
        return Task.FromResult(order.Action switch
        {
            AccountOrder.List => List(order),
            AccountOrder.Admins => ChangeAdmins(order),
            AccountOrder.Create => Create(order),
            _ => Change(order),
        });
    }

    private AccountAnswer List(AccountOrder order) => new()
    {
        Id = order.Id,
        Ok = true,
        Accounts = Accounts,
        Groups = [new() { Name = "Administrators", Sid = "S-1-5-32-544" }, new() { Name = "Users" }],
        Admins = Admins,
    };

    private AccountAnswer ChangeAdmins(AccountOrder order)
    {
        Admins.RemoveAll(member => (order.Remove ?? []).Contains(member.Sid!));
        Admins.AddRange((order.Add ?? []).Select(name => new WindowsMember
        {
            Name = name,
            Sid = $"S-1-5-21-9-8-7-{2000 + Admins.Count}",
            Kind = "user",
        }));
        return new() { Id = order.Id, Ok = true, Admins = Admins };
    }

    private AccountAnswer Create(AccountOrder order)
    {
        if (Find(order.Name) is not null)
        {
            return AccountAnswer.Failed(order.Id, $"There's already an account called {order.Name}.");
        }

        Accounts.Add(new WindowsAccount { Name = order.Name!, FullName = order.FullName, Enabled = true, Groups = order.Add ?? [] });
        return new() { Id = order.Id, Ok = true };
    }

    private AccountAnswer Change(AccountOrder order)
    {
        if (Find(order.Name) is not { } account)
        {
            return AccountAnswer.Failed(order.Id, $"There's no account called {order.Name}.");
        }

        switch (order.Action)
        {
            case AccountOrder.Enable or AccountOrder.Disable:
                account.Enabled = order.Action == AccountOrder.Enable;
                break;

            case AccountOrder.Groups:
                account.Groups = [.. account.Groups!.Concat(order.Add ?? []).Except(order.Remove ?? [])];
                break;

            case AccountOrder.Delete:
                Accounts.Remove(account);
                break;
        }

        return new() { Id = order.Id, Ok = true };
    }

    private WindowsAccount? Find(string? name) =>
        Accounts.FirstOrDefault(account => string.Equals(account.Name, name, StringComparison.OrdinalIgnoreCase));
}
