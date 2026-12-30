namespace RabbidLab.Server;

/// <summary>one difference between the rules and an app. Kind is create, add, drift (given by hand) or blocked, and Why says why</summary>
public sealed record PlanItem(
    string Key,
    string Kind,
    string Rule,
    string RuleName,
    string App,
    string AppName,
    string Group,
    string GroupName,
    string User,
    string UserName,
    string? Account,
    string Text,
    string Why,
    bool Auto);

/// <summary>compares the access rules with the apps as they were last read</summary>
public sealed class AccessPlan
{
    public const string Create = "create";
    public const string Add = "add";
    public const string Drift = "drift";
    public const string Blocked = "blocked";

    private readonly ConnectedAppsFile file;
    private readonly IReadOnlyList<AppUser> users;
    private readonly Dictionary<string, Side> sides = [];
    private readonly List<PlanItem> items = [];

    // where in items the new account of someone is, by its key
    private readonly Dictionary<string, int> creating = [];

    // an app with what we look up in it all the time
    private sealed record Side(ConnectedApp App, IAppConnector Kind, AppMatches Matches)
    {
        public Dictionary<string, AppGroup> Groups { get; } = App.Groups.DistinctBy(group => group.Id).ToDictionary(group => group.Id);
    }

    private sealed record Given(Side Side, AppGroup Group);

    private AccessPlan(ConnectedAppsFile file, IReadOnlyList<AppUser> users)
    {
        this.file = file;
        this.users = users;
    }

    public static List<PlanItem> Of(
        ConnectedAppsFile file,
        IReadOnlyList<AppUser> users,
        IReadOnlyDictionary<string, AppMatches> matches,
        IReadOnlyDictionary<string, IAppConnector> connectors)
    {
        var plan = new AccessPlan(file, users);
        foreach (var app in file.Apps)
        {
            if (connectors.TryGetValue(app.Kind, out var kind))
            {
                plan.sides[app.Id] = new Side(app, kind, matches[app.Id]);
            }
        }

        foreach (var rule in file.Rules)
        {
            plan.AddOwed(rule);
        }

        plan.AddGivenByHand();
        return plan.items;
    }

    private Given? Find(AccessTarget target) =>
        sides.TryGetValue(target.App, out var side) && side.Groups.TryGetValue(target.Group, out var group)
            ? new Given(side, group)
            : null;

    private void AddOwed(AccessRule rule)
    {
        var people = users.Where(user => user.Enabled && user.Groups.Contains(rule.Ad)).ToList();
        foreach (var target in rule.To)
        {
            if (Find(target) is not { } given)
            {
                continue;
            }

            var members = given.Group.Members.ToHashSet();
            foreach (var user in people)
            {
                AddOwed(rule, given, user, members);
            }
        }
    }

    private void AddOwed(AccessRule rule, Given given, AppUser user, HashSet<string> members)
    {
        var (app, kind, matches) = given.Side;
        var from = $"From the rule for {rule.AdName}{(rule.Mode == AccessRule.Automatic ? "" : ", which waits for approval")}.";
        if (matches.IsTorn(user.Username))
        {
            items.Add(Item(Blocked, rule, given, user) with
            {
                Text = $"{user.Name} matches two {kind.Account}s",
                Why = "Pick one under Accounts.",
            });
            return;
        }

        var give = Item(Add, rule, given, user) with { Text = $"Give {user.Name} {given.Group.Name}", Why = from };
        if (matches.AccountOf(user.Username) is { } account)
        {
            if (!members.Contains(account.Id))
            {
                items.Add(give with { Account = account.Id });
            }

            return;
        }

        if (!app.Create || !kind.CanCreate)
        {
            items.Add(Item(Blocked, rule, given, user) with
            {
                Text = $"{user.Name} has no {kind.Account}",
                Why = $"{app.Name} is set not to make them. Make one in the app, or allow it under Provisioning.",
            });
            return;
        }

        AddAccount(Item(Create, rule, given, user) with
        {
            Key = KeyOf(Create, app.Id, "", user.Username),
            Group = "",
            GroupName = "",
            Text = $"Make {An(kind.Account)} {kind.Account} for {user.Name}",
            Why = from,
        });
        items.Add(give);
    }

    // one account, however many groups it joins. an automatic rule doesn't wait for one that needs approval
    private void AddAccount(PlanItem item)
    {
        if (creating.TryAdd(item.Key, items.Count))
        {
            items.Add(item);
        }
        else if (item.Auto && !items[creating[item.Key]].Auto)
        {
            items[creating[item.Key]] = item;
        }
    }

    // someone in a group that a rule gives, but in none of the AD groups that give it
    private void AddGivenByHand()
    {
        var byName = users.ToDictionary(user => user.Username, StringComparer.OrdinalIgnoreCase);
        var targets = file.Rules.SelectMany(rule => rule.To.Select(target => (Rule: rule, Target: target)));
        foreach (var same in targets.GroupBy(pair => (pair.Target.App, pair.Target.Group)))
        {
            if (Find(same.First().Target) is not { } given)
            {
                continue;
            }

            var rules = same.Select(pair => pair.Rule).ToList();
            foreach (var account in given.Group.Members)
            {
                // an account that's nobody we know is none of our business
                if (given.Side.Matches.UserOf(account) is { } username
                    && byName.TryGetValue(username, out var user)
                    && !MayStay(rules, given, user, account))
                {
                    AddDrift(rules, given, user, account);
                }
            }
        }
    }

    private static bool MayStay(List<AccessRule> rules, Given given, AppUser user, string account)
    {
        var isMember = user.Enabled && rules.Exists(rule => user.Groups.Contains(rule.Ad));
        return isMember || rules.Exists(rule => rule.Keep.Contains(KeepKey(given.Side.App.Id, given.Group.Id, account)));
    }

    private void AddDrift(List<AccessRule> rules, Given given, AppUser user, string account)
    {
        var groups = string.Join(" or ", rules.Select(rule => rule.AdName));
        var disabled = user.Enabled ? "" : ", and disabled in Active Directory";
        items.Add(Item(Drift, rules[0], given, user) with
        {
            Account = account,
            Text = $"Take {given.Group.Name} from {user.Name}",
            Why = $"Not in {groups}{disabled}. Given by hand.",
            Auto = false,
        });
    }

    /// <summary>how a rule remembers something that may stay</summary>
    public static string KeepKey(string app, string group, string account) => $"{app}|{group}|{account}";

    private static string KeyOf(string kind, string app, string group, string username) =>
        $"{kind}|{app}|{group}|{username}".ToLowerInvariant();

    private static PlanItem Item(string kind, AccessRule rule, Given given, AppUser user)
    {
        var app = given.Side.App;
        return new PlanItem(
            KeyOf(kind, app.Id, given.Group.Id, user.Username),
            kind,
            rule.Id,
            rule.AdName,
            app.Id,
            app.Name,
            given.Group.Id,
            given.Group.Name,
            user.Username,
            user.Name,
            null,
            "",
            "",
            rule.Mode == AccessRule.Automatic);
    }

    // a user, an operator
    private static string An(string word) => word.Length > 0 && "aeio".Contains(char.ToLowerInvariant(word[0])) ? "an" : "a";
}
