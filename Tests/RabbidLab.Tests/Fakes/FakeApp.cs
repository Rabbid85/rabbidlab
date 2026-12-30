using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeApp : IAppConnector
{
    public List<AppAccount> Accounts { get; } = [];
    public List<AppGroup> Groups { get; } = [];
    public List<string> Calls { get; } = [];
    public List<string?> Secrets { get; } = [];

    public Action? Before { get; set; }

    public string? Fail { get; set; }

    public string Kind => "fake";
    public string Name => "Fake app";
    public string About => "For tests.";
    public string Account => "user";
    public string Group => "role";
    public bool CanCreate => true;
    public IReadOnlyList<ConnectorField> Fields { get; } = [new("url", "URL"), new("token", "Token", Secret: true)];

    public string? Bad(AppLink link) => link["url"].Length == 0 ? "Enter the URL." : null;

    private void Check(AppLink link)
    {
        Secrets.Add(link.Secret);
        Before?.Invoke();
        if (Fail is { } why)
        {
            throw new AppProblem(why);
        }
    }

    public Task<AppSnapshot> Read(AppLink link, CancellationToken stop)
    {
        Check(link);
        return Task.FromResult(new AppSnapshot(
            [.. Accounts.Select(a => new AppAccount { Id = a.Id, Name = a.Name, Email = a.Email, Login = a.Login, Active = a.Active })],
            [.. Groups.Select(g => new AppGroup { Id = g.Id, Name = g.Name, Type = g.Type, Members = [.. g.Members] })]));
    }

    public Task<string> Create(AppLink link, AppPerson who, CancellationToken stop)
    {
        Check(link);
        Calls.Add($"create {who.Username}");
        Accounts.Add(new AppAccount { Id = $"new-{who.Username}", Name = who.Name, Email = who.Email, Login = who.Username });
        return Task.FromResult($"new-{who.Username}");
    }

    public Task AddMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop)
    {
        Check(link);
        Calls.Add($"add {group.Id} {account.Id}");
        Groups.First(g => g.Id == group.Id).Members.Add(account.Id);
        return Task.CompletedTask;
    }

    public Task RemoveMember(AppLink link, AppGroup group, AppAccount account, CancellationToken stop)
    {
        Check(link);
        Calls.Add($"remove {group.Id} {account.Id}");
        Groups.First(g => g.Id == group.Id).Members.Remove(account.Id);
        return Task.CompletedTask;
    }

    public Task Disable(AppLink link, AppAccount account, CancellationToken stop)
    {
        Check(link);
        Calls.Add($"disable {account.Id}");
        Accounts.First(a => a.Id == account.Id).Active = false;
        return Task.CompletedTask;
    }
}
