using Microsoft.AspNetCore.Http;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>contoso.com with one person, one group and one computer, there once an account is set up</summary>
public sealed class FakeDirectoryTools : IDirectoryTools
{
    private DirectoryToolsState? state;

    public string? Domain => "contoso.com";

    public bool CanReadHere => false;

    /// <summary>say that there is more than was sent</summary>
    public bool More { get; set; }

    public Exception? PlaceProblem { get; set; }

    public List<AdUser> People { get; } = [Person("jreyes", "Jordan Reyes")];

    public Dictionary<string, string> Passwords { get; } = [];

    public Dictionary<string, string> Settings { get; } = [];

    public Dictionary<string, List<string>> GroupMembers { get; } = new() { ["CN=Lab Admins,DC=contoso,DC=com"] = [] };

    public List<AdComputer> Machines { get; } =
    [
        new(
            "CONTOSO-LT-022",
            "CN=CONTOSO-LT-022,CN=Computers,DC=contoso,DC=com",
            "Computers",
            "contoso-lt-022.contoso.com",
            "Windows 11 Pro",
            null,
            null,
            true,
            false,
            null,
            null),
    ];

    public DirectoryToolsState? State() => state;

    public DirectoryToolsState? Reading() => null;

    public void ReadHere(bool on, string by)
    {
    }

    public Task<SetupLook> Look(string? domain, string username, string password, CancellationToken stop)
    {
        CheckPassword(password);
        return Task.FromResult(new SetupLook(
            "contoso.com",
            "DC=contoso,DC=com",
            [new("OU=Lab,DC=contoso,DC=com", "Lab", "Lab")],
            "CN=Users,DC=contoso,DC=com",
            "svc-rabbidlab"));
    }

    public Task<string?> Connect(SetupForm form, string by, CancellationToken stop)
    {
        CheckPassword(form.Password);
        state = new DirectoryToolsState(
            "contoso.com",
            form.Existing ? form.Username! : form.Account ?? "svc-rabbidlab",
            "DC=contoso,DC=com",
            "all of contoso.com",
            "CN=Users,DC=contoso,DC=com",
            "Users",
            !form.Existing,
            by,
            DateTime.UtcNow);
        return Task.FromResult<string?>(null);
    }

    public void Disconnect() => state = null;

    public Task SetNewPlace(string kind, string dn, CancellationToken stop)
    {
        if (PlaceProblem is not null)
        {
            return Task.FromException(PlaceProblem);
        }

        Settings[kind] = dn;
        return Task.CompletedTask;
    }

    public Task SetNewUserGroups(IReadOnlyList<string> groups, CancellationToken stop)
    {
        Settings["groups every new user joins"] = string.Join(";", groups);
        return Task.CompletedTask;
    }

    public void SetArchiveShare(string share) => Settings["archive"] = share;

    public Task<List<AdOu>> Places(CancellationToken stop) =>
        Task.FromResult<List<AdOu>>([new("CN=Users,DC=contoso,DC=com", "Users", "Users")]);

    public Task<(List<AdUser> Users, bool More)> Users(CancellationToken stop) => Task.FromResult((Everybody(), false));

    public Task<AdUser> User(string username, CancellationToken stop) => Task.FromResult(Get(username));

    public Task<List<AccountToHelp>> ToHelp(int days, CancellationToken stop)
    {
        var locked = Everybody().Where(user => user.Locked);
        return Task.FromResult<List<AccountToHelp>>([.. locked.Select(user => new AccountToHelp(user.Username, user.Name, true, null))]);
    }

    public Task<(AdUser User, string? Warning)> Create(NewAdUser form, string password, CancellationToken stop)
    {
        if (Everybody().Any(user => user.Username == form.Username))
        {
            throw new ToolProblem($"An account named {form.Username} already exists in contoso.com.");
        }

        var user = Person(form.Username!, form.Display ?? $"{form.First} {form.Last}");
        People.Add(user);
        Passwords[user.Username] = password;
        return Task.FromResult<(AdUser, string?)>((user, null));
    }

    public Task Password(string username, string password, bool mustChange, CancellationToken stop)
    {
        Get(username);
        Passwords[username] = password;
        return Task.CompletedTask;
    }

    public Task Unlock(string username, CancellationToken stop)
    {
        Get(username);
        return Task.CompletedTask;
    }

    public Task Enable(string username, bool on, CancellationToken stop)
    {
        var user = Get(username);
        People[People.IndexOf(user)] = user with { Enabled = on };
        return Task.CompletedTask;
    }

    public Task<string?> ChangeGroups(string username, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop) =>
        Task.FromResult<string?>(null);

    public Task Delete(string username, CancellationToken stop)
    {
        People.Remove(Get(username));
        return Task.CompletedTask;
    }

    public Task<(List<AdGroup> Groups, bool More)> Groups(string? search, CancellationToken stop) =>
        Task.FromResult<(List<AdGroup>, bool)>(([new("CN=Lab Admins,DC=contoso,DC=com", "Lab Admins", null, "")], More));

    public Task<(List<AdMember> Members, bool More)> Members(string group, CancellationToken stop)
    {
        CheckSetUp();
        if (!GroupMembers.TryGetValue(group, out var members))
        {
            throw new ToolProblem("The group no longer exists in Active Directory.", StatusCodes.Status404NotFound);
        }

        List<AdMember> found = [.. members.Select(dn => new AdMember(dn, dn.Split(',')[0][3..], "user", null, "Users"))];
        return Task.FromResult((found, More));
    }

    public Task<AdGroup> CreateGroup(NewAdGroup form, CancellationToken stop)
    {
        CheckSetUp();
        var dn = $"CN={form.Name},CN=Users,DC=contoso,DC=com";
        GroupMembers[dn] = [];
        return Task.FromResult(new AdGroup(dn, form.Name!, form.Description, "Users", form.Scope ?? "Global", form.Security));
    }

    public Task<string?> ChangeMembers(string group, IReadOnlyList<string> add, IReadOnlyList<string> remove, CancellationToken stop)
    {
        CheckSetUp();
        var members = GroupMembers[group];
        members.AddRange(add.Except(members));
        members.RemoveAll(remove.Contains);
        return Task.FromResult<string?>(null);
    }

    public Task DeleteGroup(string group, CancellationToken stop)
    {
        CheckSetUp();
        GroupMembers.Remove(group);
        return Task.CompletedTask;
    }

    public Task<(List<AdComputer> Computers, bool More)> Computers(CancellationToken stop)
    {
        CheckSetUp();
        return Task.FromResult((Machines, false));
    }

    public Task EnableComputer(string name, bool on, CancellationToken stop)
    {
        CheckSetUp();
        var index = Machines.FindIndex(computer => computer.Name == name);
        Machines[index] = Machines[index] with { Enabled = on };
        return Task.CompletedTask;
    }

    public Task DeleteComputer(string name, CancellationToken stop)
    {
        CheckSetUp();
        Machines.RemoveAll(computer => computer.Name == name);
        return Task.CompletedTask;
    }

    public Task<List<AdMember>> Find(string? search, CancellationToken stop)
    {
        var found = Everybody().Where(user => user.Username.Contains(search ?? "", StringComparison.OrdinalIgnoreCase));
        return Task.FromResult<List<AdMember>>(
            [.. found.Select(user => new AdMember(user.Dn, user.Name ?? user.Username, "user", user.Username, user.Where))]);
    }

    private static void CheckPassword(string? password)
    {
        if (password != "domain pass")
        {
            throw new ToolProblem("The username or password is incorrect.");
        }
    }

    private void CheckSetUp()
    {
        if (state is null)
        {
            throw new ToolProblem("Set it up first.", StatusCodes.Status409Conflict);
        }
    }

    private List<AdUser> Everybody()
    {
        CheckSetUp();
        return People;
    }

    private AdUser Get(string username) =>
        Everybody().FirstOrDefault(user => user.Username == username)
        ?? throw new ToolProblem($"The account {username} no longer exists.", StatusCodes.Status404NotFound);

    private static AdUser Person(string username, string name) => new(
        username,
        name,
        $"{username}@contoso.com",
        null,
        null,
        null,
        $"CN={name},CN=Users,DC=contoso,DC=com",
        "Users",
        true,
        false,
        false,
        false,
        false,
        false,
        false,
        null,
        null,
        null,
        []);
}
