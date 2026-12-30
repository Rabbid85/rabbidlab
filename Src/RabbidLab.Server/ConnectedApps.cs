using System.Text.Json;

namespace RabbidLab.Server;

public sealed record ConnectedAppForm(
    string? Id,
    string? Kind,
    string? Name,
    Dictionary<string, string>? Settings,
    string? Secret,
    string? Match,
    bool? Create);

/// <summary>the apps, the people and what the rules would change, all read at the same moment</summary>
public sealed record AccessNow(
    ConnectedAppsFile File,
    IReadOnlyList<AppUser> Users,
    IReadOnlyDictionary<string, AppMatches> Matches,
    List<PlanItem> Plan);

/// <summary>the connected apps, what was last read from each, and the access rules. nothing changes in an app without Apply</summary>
public sealed partial class ConnectedApps(
    DataFolder folder,
    SettingsStore secrets,
    IEnumerable<IAppConnector> connectors,
    IDirectoryTools tools,
    TimeProvider clock,
    ActivityLog log)
{
    private const int MostLogLines = 200;
    private const int LongestName = 60;
    private const string AppGone = "This app is no longer connected.";
    private static readonly TimeSpan PeopleKept = TimeSpan.FromMinutes(1);

    public static readonly IReadOnlyList<string> MatchWays = ["email", "username", "hand"];

    private readonly JsonFile<ConnectedAppsFile> file = folder.Json<ConnectedAppsFile>("connected-apps.json", JsonStyle.Indented);
    private readonly Dictionary<string, IAppConnector> kinds = connectors.ToDictionary(connector => connector.Kind);

    // syncing and applying read and change the same apps, so one at a time
    private readonly SemaphoreSlim oneAtATime = new(1, 1);
    private volatile PeopleRead? people;

    private sealed record PeopleRead(DateTime At, List<AppUser> Users);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public IReadOnlyCollection<IAppConnector> Kinds => kinds.Values;

    /// <summary>false until Active Directory could be read once</summary>
    public bool HasPeople => people is not null;

    public IAppConnector? Connector(string kind) => kinds.GetValueOrDefault(kind);

    /// <summary>a copy, so it stays as it is while others change things</summary>
    public ConnectedAppsFile Read()
    {
        lock (file.Gate)
        {
            return Copy(file.Read());
        }
    }

    public async Task<AccessNow> Look(CancellationToken stop) => Look(Read(), await People(stop));

    public async Task<List<PlanItem>> Plan(CancellationToken stop) => (await Look(stop)).Plan;

    /// <summary>everyone the rules can be about. read once a minute at most, and empty when AD can't be read</summary>
    public async Task<List<AppUser>> People(CancellationToken stop, bool fresh = false)
    {
        var kept = people;
        if (!fresh && kept is not null && Now - kept.At < PeopleKept)
        {
            return kept.Users;
        }

        try
        {
            // whoever asks, a rule is about a whole group and not about what one role may see
            Caller.Set(null);
            var (users, _) = await tools.Users(stop);
            people = new PeopleRead(Now, [.. users.Where(user => !user.System && !user.Service).Select(ToAppUser)]);
            return people.Users;
        }
        catch (Exception problem) when (problem is ToolProblem or DirectoryProblem or LdapRefused)
        {
            return kept?.Users ?? [];
        }
    }

    /// <summary>connects an app or changes how it's reached. it's read first, so settings that don't work are never saved</summary>
    public async Task<ConnectedApp> Connect(ConnectedAppForm form, string by, CancellationToken stop)
    {
        var old = string.IsNullOrEmpty(form.Id) ? null : FindApp(Read(), form.Id);
        var kind = kinds.GetValueOrDefault(old?.Kind ?? form.Kind ?? "") ?? throw new AppProblem("Select the kind of app to connect.");
        var name = PlainText.Trimmed(form.Name);
        if (name is null || name.Length > LongestName)
        {
            throw new AppProblem($"Enter a name of up to {LongestName} characters.");
        }

        var settings = kind.Fields
            .Where(field => !field.Secret)
            .ToDictionary(field => field.Key, field => (form.Settings?.GetValueOrDefault(field.Key) ?? "").Trim());
        // left empty means keep the saved one
        var secret = string.IsNullOrEmpty(form.Secret) ? old?.Secret : secrets.Encrypt(form.Secret);
        var read = await kind.Read(LinkOf(kind, settings, secret), stop);

        return Change(saved =>
        {
            var app = old is null ? AddApp(saved, kind, by) : FindApp(saved, old.Id);
            app.Name = name;
            app.Settings = settings;
            app.Secret = secret;
            app.Match = MatchWays.Contains(form.Match) ? form.Match! : app.Match;
            app.Create = (form.Create ?? app.Create) && kind.CanCreate;
            Take(app, read);
            var accounts = PlainText.Count(read.Accounts.Count, kind.Account, $"{kind.Account}s");
            var groups = PlainText.Count(read.Groups.Count, kind.Group, $"{kind.Group}s");
            Note(app, by, old is null ? $"Connected {name}: read {accounts} and {groups}" : "Changed the connection");
            return Copy(app);
        });
    }

    /// <summary>gives back what was removed, null when it was gone already</summary>
    public ConnectedApp? Remove(string id) => Change(saved =>
    {
        var app = saved.Apps.Find(other => other.Id == id);
        saved.Apps.RemoveAll(other => other.Id == id);
        foreach (var rule in saved.Rules)
        {
            rule.To.RemoveAll(target => target.App == id);
        }

        saved.Rules.RemoveAll(rule => rule.To.Count == 0);
        return app;
    });

    /// <summary>gives back the name of the app</summary>
    public string SetMatching(string id, string? match, bool? create) => Change(saved =>
    {
        var app = FindApp(saved, id);
        app.Match = match ?? app.Match;
        app.Create = create ?? app.Create;
        return app.Name;
    });

    /// <summary>gives back the name of the app</summary>
    public string Pause(string id, bool isPaused) => Change(saved =>
    {
        var app = FindApp(saved, id);
        app.Paused = isPaused;
        return app.Name;
    });

    /// <summary>matches an account to a user by hand, "-" is nobody and null goes back to matching by itself</summary>
    public void Pick(string id, string account, string? user, string by) => Change(saved =>
    {
        var app = FindApp(saved, id);
        var picked = app.Accounts.Find(other => other.Id == account)
            ?? throw new AppProblem($"This account is no longer in {app.Name}.");
        picked.Pick = PlainText.Trimmed(user);
        Note(app, by, picked.Pick switch
        {
            null => $"{picked.Id} is matched automatically again",
            AppAccount.NotAPerson => $"Marked {picked.Id} as not a person",
            _ => $"Matched {picked.Id} to {picked.Pick} by hand",
        });
        return picked;
    });

    /// <summary>reads one app again. false when that failed, the app then says why</summary>
    public async Task<bool> Sync(string id, string by, CancellationToken stop)
    {
        await oneAtATime.WaitAsync(stop);
        try
        {
            return await SyncNow(id, by, stop);
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    private static T Copy<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, JsonStyle.Compact), JsonStyle.Compact)!;

    private static AppUser ToAppUser(AdUser user) => new(
        user.Username,
        user.Name ?? user.Username,
        user.Email ?? "",
        user.Enabled,
        user.Groups.Select(group => group.Dn).ToHashSet(StringComparer.OrdinalIgnoreCase),
        user.First ?? "",
        user.Last ?? "");

    private static ConnectedApp FindApp(ConnectedAppsFile saved, string id) =>
        saved.Apps.Find(app => app.Id == id) ?? throw new AppProblem(AppGone);

    private AccessNow Look(ConnectedAppsFile saved, IReadOnlyList<AppUser> users)
    {
        var matches = saved.Apps.ToDictionary(app => app.Id, app => new AppMatches(app, users));
        return new AccessNow(saved, users, matches, AccessPlan.Of(saved, users, matches, kinds));
    }

    private T Change<T>(Func<ConnectedAppsFile, T> change)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var result = change(saved);
            file.Save(saved);
            return result;
        }
    }

    private AppLink LinkOf(IAppConnector kind, Dictionary<string, string> settings, string? secret)
    {
        var link = new AppLink(settings, secrets.TryDecrypt(secret));
        return kind.Bad(link) is { } bad ? throw new AppProblem(bad) : link;
    }

    private ConnectedApp AddApp(ConnectedAppsFile saved, IAppConnector kind, string by)
    {
        var app = new ConnectedApp { Id = Ids.New(), Kind = kind.Kind, By = by, Made = Now };
        saved.Apps.Add(app);
        return app;
    }

    private void Note(ConnectedApp app, string by, string text, string result = "done")
    {
        app.Log.Insert(0, new AppLogLine { At = Now, By = by, Text = text, Result = result });
        if (app.Log.Count > MostLogLines)
        {
            app.Log.RemoveRange(MostLogLines, app.Log.Count - MostLogLines);
        }
    }

    // a match made by hand stays with its account
    private void Take(ConnectedApp app, AppSnapshot read)
    {
        var picks = app.Accounts
            .Where(account => account.Pick is not null)
            .DistinctBy(account => account.Id)
            .ToDictionary(account => account.Id, account => account.Pick);

        // some apps list the same one on two pages
        app.Accounts = [.. read.Accounts.DistinctBy(account => account.Id)];
        app.Groups = [.. read.Groups.DistinctBy(group => group.Id)];
        app.LastSync = Now;
        app.Problem = null;
        foreach (var account in app.Accounts)
        {
            account.Pick = picks.GetValueOrDefault(account.Id);
        }
    }

    private async Task<bool> SyncNow(string id, string by, CancellationToken stop)
    {
        var app = Read().Apps.Find(other => other.Id == id);
        if (app is null || Connector(app.Kind) is not { } kind)
        {
            return false;
        }

        AppSnapshot read;
        try
        {
            read = await kind.Read(LinkOf(kind, app.Settings, app.Secret), stop);
        }
        catch (Exception problem) when (AppProblem.IsFault(problem) && !stop.IsCancellationRequested)
        {
            SyncFailed(app, by, AppProblem.Reason(problem, app.Name));
            return false;
        }

        Change(saved =>
        {
            var kept = saved.Apps.Find(other => other.Id == id);
            if (kept is not null)
            {
                Take(kept, read);
            }

            return kept;
        });
        return true;
    }

    private void SyncFailed(ConnectedApp app, string by, string reason)
    {
        var isFirst = Change(saved =>
        {
            if (saved.Apps.Find(other => other.Id == app.Id) is not { } kept)
            {
                return false;
            }

            var worked = kept.Problem is null;
            kept.Problem = reason;
            Note(kept, by, $"Sync failed: {reason}", "failed");
            return worked;
        });

        // once is enough, there's an alert on this one
        if (isFirst)
        {
            log.Record(by, null, "apps", "apps.sync.failed", $"{app.Name} stopped syncing", "failed", reason);
        }
    }
}
