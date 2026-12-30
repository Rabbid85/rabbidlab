using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ConnectedAppsTests : AppTests
{
    private const string Lab = "OU=Lab,DC=contoso,DC=com";
    private const string Staff = $"CN=Lab Staff,{Lab}";
    private static readonly CancellationToken None = CancellationToken.None;
    private readonly FakeLdap ad = new();
    private readonly DirectoryTools tools;
    private readonly FakeApp there = new();
    private readonly ConnectedApps apps;
    private readonly ActivityLog log;

    public ConnectedAppsTests()
    {
        var s = App.Services;
        tools = new DirectoryTools(
            s.GetRequiredService<DataFolder>(),
            s.GetRequiredService<SettingsStore>(),
            s.GetRequiredService<Accounts>(),
            App.Finder,
            ad.Open);
        log = s.GetRequiredService<ActivityLog>();
        apps = new ConnectedApps(s.GetRequiredService<DataFolder>(), s.GetRequiredService<SettingsStore>(), [there], tools, App.Clock, log);

        // Jordan, Pat and Avery are in Lab Staff; Jane is not.
        Person("jreyes", "jreyes@contoso.com", staff: true);
        Person("pat", "pat@contoso.com", staff: true);
        Person("acole", "acole@contoso.com", staff: true);
        Person("jsmith", "jane.smith@contoso.com", staff: false);
        there.Accounts.AddRange(
        [
            Account("a1", "jreyes@contoso.com"),
            Account("a2", "jane.smith@contoso.com"),
            Account("a3", "acole@contoso.com"),
            Account("a4", "acole@contoso.com"),
            Account("admin", ""),
        ]);
        there.Groups.AddRange(
        [
            new AppGroup { Id = "g1", Name = "Editors", Type = "Role", Members = ["a2"] },
            new AppGroup { Id = "g2", Name = "Viewers", Type = "Role" },
        ]);
    }

    public override void Dispose()
    {
        tools.Dispose();
        base.Dispose();
    }

    private void Person(string sam, string mail, bool staff)
    {
        var row = ad.Rows.First(r => r.Values.TryGetValue("sAMAccountName", out var v) && (string) v[0] == sam);
        row.Values["mail"] = [mail];
        if (staff)
        {
            row.Values["memberOf"] = [Staff];
        }
    }

    private static AppAccount Account(string id, string email) => new() { Id = id, Name = id, Email = email, Login = id };

    private async Task<string> Connected()
    {
        await tools.Connect(new SetupForm("contoso.com", "svc-existing", "right", Existing: true, null, null, Lab), "admin", None);
        return (await apps.Connect(
            new ConnectedAppForm(null, "fake", "Help desk", new() { ["url"] = "https://helpdesk.contoso.com" }, "the token", "email", true),
            "admin",
            None)).Id;
    }

    private Task<List<PlanItem>> Plan() => apps.Plan(None);

    [Fact]
    public async Task Connecting_reads_the_app_once_keeps_its_secret_encrypted_and_matches_accounts_by_email()
    {
        var id = await Connected();
        var kept = apps.Read().Apps.Single();
        var match = new AppMatches(kept, await apps.People(None));
        var signedInWith = there.Secrets.Last();
        there.Fail = "The token was refused.";
        var refused = await Assert.ThrowsAsync<AppProblem>(
            () =>
                apps.Connect(
                    new ConnectedAppForm(null, "fake", "Another", new() { ["url"] = "https://x" }, "t", "email", true),
                    "admin",
                    None));

        Assert.Equal(id, kept.Id);
        Assert.Equal(5, kept.Accounts.Count);
        Assert.NotEqual("the token", kept.Secret);
        Assert.DoesNotContain("the token", File.ReadAllText(Path.Combine(Data, "connected-apps.json")));
        Assert.Equal("the token", signedInWith);
        Assert.Equal("jreyes", match.UserOf("a1"));
        Assert.Equal("jsmith", match.UserOf("a2"));
        Assert.True(match.IsTorn("acole")); // two accounts claim Avery: neither is his until one is picked
        Assert.Null(match.UserOf("a3"));
        Assert.Null(match.UserOf("admin"));
        Assert.Equal("The token was refused.", refused.Message);
        Assert.Single(apps.Read().Apps); // one that can't be read isn't saved
    }

    [Fact]
    public async Task One_rule_gives_several_roles_and_the_plan_says_what_is_owed_what_is_blocked_and_what_was_given_by_hand()
    {
        var id = await Connected();
        var rule = apps.SaveRule(
            new AccessRuleForm(null, Staff, "Lab Staff", [new() { App = id, Group = "g1" }, new() { App = id, Group = "g2" }], "auto"),
            "admin");

        var plan = await Plan();

        Assert.Equal(2, rule.To.Count);
        Assert.Equal(["g1", "g2"], plan.Where(i => i.Kind == "add" && i.User == "jreyes").Select(i => i.Group));
        Assert.Single(plan, i => i.Kind == "create" && i.User == "pat"); // one account, though it joins two roles
        Assert.Equal(2, plan.Count(i => i.Kind == "add" && i.User == "pat"));
        Assert.All(plan.Where(i => i.User == "acole"), i => Assert.Equal("blocked", i.Kind));

        var drift = Assert.Single(plan, i => i.Kind == "drift");
        Assert.Equal(("jsmith", "g1", "a2"), (drift.User, drift.Group, drift.Account));
        Assert.Empty(there.Calls); // working out the plan changes nothing
    }

    [Fact]
    public async Task Applying_makes_the_account_first_then_gives_the_roles_and_only_what_was_picked()
    {
        var id = await Connected();
        apps.SaveRule(
            new AccessRuleForm(null, Staff, "Lab Staff", [new() { App = id, Group = "g1" }, new() { App = id, Group = "g2" }], "hand"),
            "admin");
        var plan = await Plan();

        var (done, failed) = await apps.Apply([.. plan.Where(i => i.User == "pat").Select(i => i.Key)], "admin", None);
        var after = await Plan();

        Assert.Equal((3, 0), (done, failed));
        Assert.Equal(["create pat", "add g1 new-pat", "add g2 new-pat"], there.Calls);
        Assert.DoesNotContain(after, i => i.User == "pat");
        Assert.Equal(2, after.Count(i => i.Kind == "add" && i.User == "jreyes")); // not picked: still owed
        Assert.Contains(
            apps.Read().Apps.Single().Log,
            l => l.Text.StartsWith("Made user new-pat for Pat Primary", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_role_given_by_hand_is_only_taken_away_when_applied_and_an_account_left_in_nothing_is_disabled()
    {
        var id = await Connected();
        apps.SaveRule(new AccessRuleForm(null, Staff, "Lab Staff", [new() { App = id, Group = "g1" }], "auto"), "admin");
        var owed = await apps.ApplyAutomatic("Rabbid Lab", None);
        var still = there.Groups[0].Members.Contains("a2");
        var drift = (await Plan()).Single(i => i.Kind == "drift");

        await apps.Apply([drift.Key], "admin", None);

        Assert.Equal(3, owed.Done); // Pat's account and role, and Jordan's role
        Assert.True(still); // a sync never takes a role away by itself
        Assert.Contains("remove g1 a2", there.Calls);
        Assert.Contains("disable a2", there.Calls);
        Assert.DoesNotContain(await Plan(), i => i.Kind == "drift");
    }

    [Fact]
    public async Task Picking_one_of_two_accounts_by_hand_unblocks_the_person_and_keeping_a_role_stops_it_showing()
    {
        var id = await Connected();
        var rule = apps.SaveRule(new AccessRuleForm(null, Staff, "Lab Staff", [new() { App = id, Group = "g1" }], "hand"), "admin");

        apps.Pick(id, "a3", "acole", "admin");
        apps.Pick(id, "a4", "-", "admin");
        apps.Keep(rule.Id, id, "g1", "a2");
        var plan = await Plan();
        await apps.Sync(id, "admin", None);

        Assert.Contains(plan, i => i.Kind == "add" && i.User == "acole" && i.Account == "a3");
        Assert.DoesNotContain(plan, i => i.Kind is "blocked" or "drift");
        Assert.Equal("acole", apps.Read().Apps.Single().Accounts.Single(a => a.Id == "a3").Pick); // a match by hand survives the next read
    }

    [Fact]
    public async Task A_sync_that_fails_keeps_what_was_read_says_why_and_is_logged_once()
    {
        var id = await Connected();
        there.Fail = "helpdesk.contoso.com answered 401";

        var first = await apps.Sync(id, "Rabbid Lab", None);
        var second = await apps.Sync(id, "Rabbid Lab", None);
        var failing = apps.Read().Apps.Single();
        there.Fail = null;
        var third = await apps.Sync(id, "Rabbid Lab", None);

        Assert.False(first);
        Assert.False(second);
        Assert.Equal("helpdesk.contoso.com answered 401", failing.Problem);
        Assert.Equal(5, failing.Accounts.Count);

        var said = Assert.Single(log.Recent(), e => e.Action == "apps.sync.failed");
        Assert.Equal("apps.sync", AlertFacts.FromActivity(said)!.Event);
        Assert.True(third);
        Assert.Null(apps.Read().Apps.Single().Problem);
    }

    [Fact]
    public async Task What_may_stay_does_not_come_back_in_the_preview_of_its_rule()
    {
        var id = await Connected();
        var form = new AccessRuleForm(null, Staff, "Lab Staff", [new() { App = id, Group = "g1" }], "hand");
        var rule = apps.SaveRule(form, "admin");
        apps.Keep(rule.Id, id, "g1", "a2");

        var preview = await apps.Preview(form with { Id = rule.Id }, None);

        Assert.DoesNotContain(preview, item => item.Kind == AccessPlan.Drift);
        Assert.Contains(preview, item => item.Kind == AccessPlan.Add);
    }

    [Fact]
    public async Task An_automatic_rule_does_not_wait_for_one_that_needs_approval()
    {
        var id = await Connected();
        var form = new AccessRuleForm(null, Staff, "Lab Staff", [new() { App = id, Group = "g1" }], "hand");
        apps.SaveRule(form, "admin");
        ad.Rows.First(row => row.Values.TryGetValue("sAMAccountName", out var name) && (string) name[0] == "pat").Values["memberOf"] =
            [Staff, $"CN=Lab Operators,{Lab}"];
        apps.SaveRule(
            form with { Ad = $"CN=Lab Operators,{Lab}", AdName = "Operators", To = [new() { App = id, Group = "g2" }], Mode = "auto" },
            "admin");
        await apps.People(None, fresh: true);

        var (done, failed) = await apps.ApplyAutomatic("Rabbid Lab", None);

        Assert.Equal((2, 0), (done, failed));
        Assert.Equal(["create pat", "add g2 new-pat"], there.Calls);
        Assert.Contains(await Plan(), item => item is { User: "pat", Group: "g1", Auto: false, Account: "new-pat" });
    }

    [Fact]
    public async Task An_AD_group_never_ends_up_with_two_rules()
    {
        var id = await Connected();
        var first = apps.SaveRule(new AccessRuleForm(null, Staff, "Lab Staff", [new() { App = id, Group = "g1" }], "hand"), "admin");
        var other = new AccessRuleForm(null, $"CN=Lab Operators,{Lab}", "Operators", [new() { App = id, Group = "g2" }], "hand");
        var second = apps.SaveRule(other, "admin");

        apps.SaveRule(other with { Id = second.Id, Ad = Staff.ToUpperInvariant() }, "admin");

        var rule = Assert.Single(apps.Read().Rules);
        Assert.Equal(second.Id, rule.Id);
        Assert.NotEqual(first.Id, rule.Id);
    }

    [Fact]
    public async Task An_app_somebody_removed_is_not_brought_back_by_an_edit()
    {
        var id = await Connected();
        there.Before = () => apps.Remove(id);
        var form = new ConnectedAppForm(id, null, "Help desk", new() { ["url"] = "https://helpdesk.contoso.com" }, null, "email", true);

        var edit = await Assert.ThrowsAsync<AppProblem>(() => apps.Connect(form, "admin", None));
        var pause = Assert.Throws<AppProblem>(() => apps.Pause(id, true));

        Assert.Equal("This app is no longer connected.", edit.Message);
        Assert.Equal(edit.Message, pause.Message);
        Assert.Empty(apps.Read().Apps);
    }

    [Fact]
    public async Task A_page_that_closes_during_a_sync_does_not_make_the_app_fail()
    {
        var id = await Connected();
        using var browser = new CancellationTokenSource();
        there.Before = () =>
        {
            browser.Cancel();
            browser.Token.ThrowIfCancellationRequested();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => apps.Sync(id, "admin", browser.Token));

        Assert.Null(apps.Read().Apps.Single().Problem);
        Assert.DoesNotContain(log.Recent(), entry => entry.Action == "apps.sync.failed");
    }

    [Fact]
    public async Task What_was_there_already_is_not_reported_when_AD_was_down_at_the_start()
    {
        var id = await Connected();
        apps.SaveRule(new AccessRuleForm(null, Staff, "Lab Staff", [new() { App = id, Group = "g1" }], "hand"), "admin");
        var again = new ConnectedApps(
            App.Services.GetRequiredService<DataFolder>(),
            App.Services.GetRequiredService<SettingsStore>(),
            [there],
            tools,
            App.Clock,
            log);
        using var worker = new ConnectedAppsWorker(again, log, App.Clock, NullLogger<ConnectedAppsWorker>.Instance);
        List<ActivityEntry> Reported() => [.. log.Recent().Where(entry => entry.Action == "apps.hand")];

        ad.Fail = _ => new DirectoryProblem("The domain controller did not answer.");
        await worker.Tick(None);
        ad.Fail = null;
        await worker.Tick(None);
        Assert.Empty(Reported());

        there.Groups[0].Members.Add("a1");
        ad.Rows.First(row => row.Values.TryGetValue("sAMAccountName", out var name) && (string) name[0] == "jreyes").Values["memberOf"] =
        [];
        await worker.Tick(None);
        await worker.Tick(None);

        Assert.Equal("Jordan Reyes has Editors in Help desk without a rule", Assert.Single(Reported()).Title);
    }

    [Fact]
    public async Task An_app_that_lists_the_same_account_twice_still_shows()
    {
        there.Accounts.Add(Account("a1", "jreyes@contoso.com"));
        there.Groups.Add(new AppGroup { Id = "g1", Name = "Editors" });

        await Connected();

        var now = await apps.Look(None);
        Assert.Equal(5, now.File.Apps.Single().Accounts.Count);
        Assert.Equal("jreyes", now.Matches.Values.Single().UserOf("a1"));
    }

    [Fact]
    public async Task Two_accounts_of_one_person_both_say_whose_they_are()
    {
        await Connected();

        var matches = (await apps.Look(None)).Matches.Values.Single();

        Assert.Equal(["acole", "acole"], new[] { "a3", "a4" }.Select(matches.ClaimOf));
        Assert.Null(matches.UserOf("a3"));
        Assert.Null(matches.ClaimOf("admin"));
    }
}
