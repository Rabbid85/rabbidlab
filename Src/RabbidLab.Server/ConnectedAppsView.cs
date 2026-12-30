namespace RabbidLab.Server;

/// <summary>what the Connected apps page gets, all of it in one answer</summary>
public static class ConnectedAppsView
{
    private const int LogLinesShown = 60;

    public static object Of(AccessNow now, ConnectedApps apps, bool canManage)
    {
        var names = now.Users.ToDictionary(user => user.Username, user => user.Name, StringComparer.OrdinalIgnoreCase);
        return new
        {
            canManage,
            kinds = apps.Kinds.Select(Kind),
            apps = now.File.Apps.Select(app => App(app, apps.Connector(app.Kind), now, names)),
            rules = now.File.Rules.Select(rule => Rule(rule, now.Users)),
            plan = now.Plan,
        };
    }

    private static object Kind(IAppConnector kind) => new
    {
        kind = kind.Kind,
        name = kind.Name,
        about = kind.About,
        account = kind.Account,
        group = kind.Group,
        canCreate = kind.CanCreate,
        fields = kind.Fields,
    };

    private static object App(ConnectedApp app, IAppConnector? kind, AccessNow now, Dictionary<string, string> names)
    {
        var matches = now.Matches[app.Id];
        return new
        {
            id = app.Id,
            kind = app.Kind,
            kindName = kind?.Name ?? app.Kind,
            name = app.Name,
            settings = app.Settings,
            hasSecret = app.Secret is not null,
            match = app.Match,
            create = app.Create,
            canCreate = kind?.CanCreate == true,
            paused = app.Paused,
            lastSync = app.LastSync,
            problem = app.Problem,
            account = kind?.Account ?? "account",
            group = kind?.Group ?? "group",
            by = app.By,
            made = app.Made,
            accounts = app.Accounts.Select(account => Account(account, matches, names)),
            groups = app.Groups.Select(group => Group(app.Id, group, now.File.Rules)),
            log = app.Log.Take(LogLinesShown),
        };
    }

    private static object Account(AppAccount account, AppMatches matches, Dictionary<string, string> names)
    {
        var user = matches.UserOf(account.Id);
        return new
        {
            id = account.Id,
            name = account.Name,
            email = account.Email,
            login = account.Login,
            active = account.Active,
            lastSignIn = account.LastSignIn,
            state = matches.StateOf(account),
            byHand = account.Pick is not (null or AppAccount.NotAPerson),
            user,
            userName = user is null ? null : names.GetValueOrDefault(user),
            claims = matches.ClaimOf(account.Id),
        };
    }

    private static object Group(string app, AppGroup group, List<AccessRule> rules) => new
    {
        id = group.Id,
        name = group.Name,
        type = group.Type,
        members = group.Members,
        rules = rules.Where(rule => rule.Gives(app, group.Id)).Select(rule => rule.AdName),
    };

    private static object Rule(AccessRule rule, IReadOnlyList<AppUser> users) => new
    {
        id = rule.Id,
        ad = rule.Ad,
        adName = rule.AdName,
        mode = rule.Mode,
        by = rule.By,
        made = rule.Made,
        people = users.Count(user => user.Enabled && user.Groups.Contains(rule.Ad)),
        to = rule.To.Select(target => new { app = target.App, group = target.Group }),
    };
}
