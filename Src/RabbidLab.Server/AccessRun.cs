namespace RabbidLab.Server;

/// <summary>makes changes from the plan, one after the other, and keeps what goes in the log of each app</summary>
public sealed class AccessRun(
    AccessNow now,
    IReadOnlyDictionary<string, IAppConnector> connectors,
    Func<IAppConnector, ConnectedApp, AppLink> link)
{
    private readonly Dictionary<string, AppUser> users = now.Users.ToDictionary(user => user.Username, StringComparer.OrdinalIgnoreCase);
    private readonly List<(string App, string Text, bool IsDone)> lines = [];
    private readonly List<(string App, AppAccount Account)> made = [];

    // what one change is about
    private sealed record Change(PlanItem Item, ConnectedApp App, IAppConnector Kind, AppLink Link, AppUser User);

    public int Done { get; private set; }
    public int Failed { get; private set; }
    public IReadOnlyList<(string App, string Text, bool IsDone)> Lines => lines;
    public IReadOnlyList<(string App, AppAccount Account)> NewAccounts => made;

    public async Task Apply(PlanItem item, CancellationToken stop)
    {
        var app = now.File.Apps.Find(other => other.Id == item.App)!;
        var kind = connectors[app.Kind];
        try
        {
            await Make(new Change(item, app, kind, link(kind, app), users[item.User]), stop);
            Done++;
        }
        catch (Exception problem) when (AppProblem.IsFault(problem))
        {
            var reason = stop.IsCancellationRequested ? "The server stopped before it was done." : AppProblem.Reason(problem, app.Name);
            lines.Add((app.Id, $"{item.Text} failed: {reason}", false));
            Failed++;
        }
    }

    private Task Make(Change change, CancellationToken stop) => change.Item.Kind switch
    {
        AccessPlan.Create => CreateAccount(change, stop),
        AccessPlan.Add => AddMember(change, stop),
        _ => RemoveMember(change, stop),
    };

    private async Task CreateAccount(Change change, CancellationToken stop)
    {
        var user = change.User;
        var id = await change.Kind.Create(change.Link, new AppPerson(user.Username, user.Name, user.Email, user.First, user.Last), stop);
        // it's theirs whatever the app named it, so it counts as picked by hand
        made.Add((change.App.Id, new AppAccount
        {
            Id = id,
            Name = user.Name,
            Email = user.Email,
            Login = user.Username,
            Pick = user.Username,
        }));
        Note(change, $"Made {change.Kind.Account} {id} for {user.Name}, from the rule for {change.Item.RuleName}");
    }

    private async Task AddMember(Change change, CancellationToken stop)
    {
        var account = AccountOf(change);
        var group = GroupOf(change);
        await change.Kind.AddMember(change.Link, group, account, stop);
        group.Members.Add(account.Id);
        Note(change, $"Added {account.Id} to {group.Name}, from the rule for {change.Item.RuleName}");
    }

    private async Task RemoveMember(Change change, CancellationToken stop)
    {
        var account = AccountOf(change);
        var group = GroupOf(change);
        await change.Kind.RemoveMember(change.Link, group, account, stop);
        group.Members.RemoveAll(member => member == account.Id);
        Note(change, $"Removed {account.Id} from {group.Name}: not in {change.Item.RuleName}");
        if (!change.App.Groups.Exists(other => other.Members.Contains(account.Id)))
        {
            await change.Kind.Disable(change.Link, account, stop);
            Note(change, $"Disabled {account.Id}: it has no {change.Kind.Group}s left");
        }
    }

    private void Note(Change change, string text) => lines.Add((change.App.Id, text, true));

    private static AppGroup GroupOf(Change change) => change.App.Groups.Find(group => group.Id == change.Item.Group)!;

    // the plan knows it, or it was made a moment ago
    private AppAccount AccountOf(Change change)
    {
        var app = change.App;
        return app.Accounts.Find(account => account.Id == change.Item.Account)
            ?? made.Find(pair => pair.App == app.Id && pair.Account.Pick == change.User.Username).Account
            ?? throw new AppProblem($"{change.User.Name} has no {change.Kind.Account} in {app.Name}.");
    }
}
