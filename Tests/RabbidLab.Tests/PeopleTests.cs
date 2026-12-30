using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Jobs and workflows for people, run by the real tools against a fake domain (LiveLdap): what each step changes, each job on its day, that every change is journaled and logged, plus reminder, failure, retry, edit and cancel.</summary>
public sealed class PeopleTests : IDisposable
{
    private const string Lab = "OU=Lab,DC=amw,DC=com";
    private const string People = $"OU=People,{Lab}";
    private const string Jordan = $"CN=Jordan Reyes,{Lab}";
    private const string Staff = $"CN=Lab Staff,{Lab}";
    private const string Pat = $"CN=Pat Primary,{Lab}";
    private const string Boss = $"CN=Boss,{Lab}";
    private const string John = $"CN=John Smith,{Lab}";

    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-people-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;
    private readonly FakeLdap ad = new();
    private readonly FakeHomes homes = new();
    private readonly WebApplicationFactory<Program> host;

    public PeopleTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
        var live = new LiveLdap(ad);
        // Jordan reports to Boss, is in Lab Staff, has a phone and a home folder; Pat reports to Jordan.
        Row(Jordan).Values["manager"] = [Boss];
        Row(Jordan).Values["telephoneNumber"] = ["555-0100"];
        Row(Jordan).Values["homeDirectory"] = [@"\\FS01\Home$\jreyes"];
        Row(Jordan).Values["memberOf"] = [Staff];
        Row(Staff).Values["member"] = [Jordan];
        Row(Pat).Values["manager"] = [Jordan];
        Row(Boss).Values["mail"] = ["boss@amw.com"];
        Row(John).Values["mail"] = ["john@amw.com"];
        host = app.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<DirectoryTools>();
            s.AddSingleton(p => new DirectoryTools(p.GetRequiredService<DataFolder>(), p.GetRequiredService<SettingsStore>(), p.GetRequiredService<Accounts>(),
                p.GetRequiredService<IDomainFinder>(), live.Open) { AsComputer = null });
            s.RemoveAll<IDirectoryTools>();
            s.AddSingleton<IDirectoryTools>(p => p.GetRequiredService<DirectoryTools>());
            s.RemoveAll<IHomeFolders>();
            s.AddSingleton<IHomeFolders>(homes);
            foreach (var worker in s.Where(d => d.ImplementationType == typeof(PersonPlanWorker)).ToList())
            {
                s.Remove(worker);
            }
        }));
    }

    public void Dispose()
    {
        host.Dispose();
        app.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // Left for the temp folder's own cleanup.
        }
    }

    private PersonPlans Plans => host.Services.GetRequiredService<PersonPlans>();

    private Task<int> Tick() => host.Services.GetRequiredService<PersonPlanRunner>().Tick(CancellationToken.None);

    private Task Connect() => host.Services.GetRequiredService<DirectoryTools>().Connect(new SetupForm("amw.com", "svc-existing", "right", Existing: true, null, null, Lab), "admin", CancellationToken.None);

    private FakeLdap.Item Row(string dn) => ad.Rows.Single(r => string.Equals(r.Dn, dn, StringComparison.OrdinalIgnoreCase));

    private FakeLdap.Item? User(string logon) => ad.Rows.FirstOrDefault(r => r.Values.TryGetValue("sAMAccountName", out var s) && (string) s[0] == logon);

    private bool Disabled(string dn) => (int.Parse((string) Row(dn).Values["userAccountControl"][0]) & 2) != 0;

    private bool Has(string dn, string attribute) => Row(dn).Values.TryGetValue(attribute, out var v) && v.Length > 0;

    private string InDays(int days, int hour = 17) => app.Clock.GetLocalNow().AddDays(days).Date.AddHours(hour).ToString("yyyy-MM-dd'T'HH:mm");

    private static object Step(string kind, params (string Key, string Value)[] values) => new { kind, values = values.ToDictionary(v => v.Key, v => v.Value) };

    private static object Change(int stage, int step, string? value = null, bool off = false) => new { stage, step, off, value };

    private static async Task<JsonElement> Body(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<string> Error(HttpResponseMessage r) => (await Body(r)).GetProperty("error").GetString()!;

    private static async Task<string> Id(Task<HttpResponseMessage> saving)
    {
        var r = await saving;
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Body(r)).GetProperty("id").GetString()!;
    }

    private static Task<string> Job(HttpClient page, string name, object[] fields, params object[] steps) => Id(page.PostAsJsonAsync("/api/people/jobs", new { name, fields, steps }));

    private static async Task<List<JsonElement>> Ran(HttpClient page, object body)
    {
        var r = await page.PostAsJsonAsync("/api/people/run", body);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return [.. (await Body(r)).GetProperty("plans").EnumerateArray()];
    }

    // What the Offboard window sends: direct reports to John, a note, and where the account and the home folder go.
    private static object Offboarding(string? when, List<int>? days = null, params object[] more) => new
    {
        flow = "offboard", users = new[] { "jreyes" }, when, days, changes = new[] { Change(0, 4, John), Change(0, 6, "Left the company."), Change(1, 1, People), Change(1, 3, @"\\FS01\Archive$") }.Concat(more),
    };

    private static async Task<JsonElement> Leaving(HttpClient page) => (await page.GetFromJsonAsync<JsonElement>("/api/people/leaving/jreyes")).GetProperty("plan");

    private static string Text(JsonElement e, string name) => e.GetProperty(name).GetString()!;

    private static List<JsonElement> Stages(JsonElement plan) => [.. plan.GetProperty("stages").EnumerateArray()];

    private static string Went(JsonElement plan, int stage, string kind) => Text(Stages(plan)[stage].GetProperty("steps").EnumerateArray().Single(s => Text(s, "kind") == kind), "state");

    private static async Task<List<JsonElement>> Queue(HttpClient page) => [.. (await page.GetFromJsonAsync<JsonElement>("/api/queue")).GetProperty("rows").EnumerateArray()];

    // --- Offboarding ---

    [Fact]
    public async Task Each_job_runs_at_the_same_time_of_day_also_over_a_change_to_daylight_saving_time()
    {
        await Connect();
        var admin = await SignedIn();

        await Ran(admin, Offboarding(InDays(2), [0, 100, 200]));

        Assert.All(Stages(await Leaving(admin)), s => Assert.EndsWith("5:00 PM", Text(s, "shown")));
    }

    [Fact]
    public async Task Offboarding_now_closes_the_account_and_each_later_job_runs_on_its_day()
    {
        await Connect();
        var admin = await SignedIn();
        await TestApp.Notification(admin);

        await Ran(admin, Offboarding("now"));
        var first = await Leaving(admin);

        // The first job, immediately: disabled, reports moved to John, manager and phone cleared, note added, manager notified.
        Assert.True(Disabled(Jordan));
        Assert.Equal(John, (string) Row(Pat).Values["manager"][0]);
        Assert.False(Has(Jordan, "manager"));
        Assert.False(Has(Jordan, "telephoneNumber"));
        Assert.StartsWith("Left the company.", (string) Row(Jordan).Values["description"][0]);
        Assert.Equal("done", Text(Stages(first)[0], "state"));
        Assert.Equal("skipped", Went(first, 0, "signout"));
        Assert.Equal("skipped", Went(first, 0, "hide"));
        var told = Assert.Single(app.Mail.Sent);
        Assert.Equal("Jordan Reyes has been offboarded", told.Subject);
        Assert.Equal(["boss@amw.com"], app.Mail.With.Single().To);
        Assert.Contains(Jordan, Row(Staff).Values["member"].OfType<string>());
        Assert.Equal("Remove access on " + app.Clock.GetLocalNow().AddDays(7).ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture), Text(first, "status"));

        // Nothing more until a week has gone by.
        Assert.Equal(0, await Tick());
        app.Clock.Advance(TimeSpan.FromDays(7));
        Assert.Equal(1, await Tick());
        Assert.DoesNotContain(Jordan, Row(Staff).Values.GetValueOrDefault("member", []).OfType<string>());
        Assert.Equal($"CN=Jordan Reyes,{People}", User("jreyes")!.Dn);
        Assert.Equal([(@"\\FS01\Home$\jreyes", @"\\FS01\Archive$")], homes.Moved);

        // Then deleted, and the archived folder with it.
        app.Clock.Advance(TimeSpan.FromDays(83));
        Assert.Equal(1, await Tick());
        Assert.Null(User("jreyes"));
        Assert.Equal([@"\\FS01\Archive$\jreyes"], homes.Deleted);
        admin = await SignedIn();
        Assert.Equal("Complete", Text(await Leaving(admin), "status"));

        // Each change is its own entry, in the log and in the journal, as if made by hand.
        var log = (await admin.GetFromJsonAsync<JsonElement>("/api/activity?count=500")).EnumerateArray().Select(e => Text(e, "title")).ToList();
        Assert.Contains("Started Offboard a user for jreyes", log);
        Assert.Contains("Disabled jreyes", log);
        Assert.Contains("Reset the password for jreyes", log);
        Assert.Contains("Ran Remove access for jreyes", log);
        Assert.Contains("Moved jreyes", log);
        Assert.Contains("Deleted the AD user jreyes", log);
    }

    [Fact]
    public async Task Each_change_can_be_undone_on_its_own()
    {
        await Connect();
        var admin = await SignedIn();
        var job = await Job(admin, "Close it", [], Step("disable"), Step("contact"));

        await Ran(admin, new { job, users = new[] { "jreyes" } });
        var entries = (await admin.GetFromJsonAsync<JsonElement>("/api/activity?count=100")).EnumerateArray().ToList();
        var disabled = Text(entries.First(e => Text(e, "title") == "Disabled jreyes"), "change");
        var change = host.Services.GetRequiredService<ChangeJournal>().Find(disabled);
        (await admin.PostAsync($"/api/changes/{disabled}/undo", null)).EnsureSuccessStatusCode();

        Assert.Equal((Permissions.AdEnable, "admin"), (change!.Permission, change.By));
        Assert.False(Disabled(Jordan));
        Assert.False(Has(Jordan, "telephoneNumber")); // the other change stays
    }

    [Fact]
    public async Task A_scheduled_offboarding_changes_nothing_until_its_time_and_can_be_edited_or_cancelled()
    {
        await Connect();
        var admin = await SignedIn();

        var id = Text((await Ran(admin, Offboarding(InDays(3))))[0], "id");
        await Tick();
        Assert.False(Disabled(Jordan));
        Assert.Equal("scheduled", Text(Stages(await Leaving(admin))[0], "state"));

        // A later day, the second job two weeks on, and without disabling the account.
        (await admin.PostAsJsonAsync($"/api/people/plans/{id}", new { when = InDays(5, 9), days = new[] { 0, 14, 90 }, changes = new[] { Change(0, 0, off: true) } })).EnsureSuccessStatusCode();
        var changed = await Leaving(admin);
        Assert.Equal([0, 14, 90], Stages(changed).Select(s => s.GetProperty("days").GetInt32()));
        Assert.Equal(TimeSpan.FromDays(14), Stages(changed)[1].GetProperty("at").GetDateTime() - Stages(changed)[0].GetProperty("at").GetDateTime());
        Assert.True(Stages(changed)[0].GetProperty("steps")[0].GetProperty("off").GetBoolean());
        Assert.Equal(People, Text(Stages(changed)[1].GetProperty("steps")[1].GetProperty("values"), "ou")); // what was not changed stays

        // Cancelled: nothing runs, even when the day comes.
        (await admin.PostAsync($"/api/people/plans/{id}/cancel", null)).EnsureSuccessStatusCode();
        app.Clock.Advance(TimeSpan.FromDays(200));
        Assert.Equal(0, await Tick());
        Assert.False(Disabled(Jordan));
        Assert.Equal("Cancelled", Text(await Leaving(await SignedIn()), "status"));
    }

    [Fact]
    public async Task Offboarding_someone_again_replaces_what_was_still_waiting()
    {
        await Connect();
        var admin = await SignedIn();

        var old = Text((await Ran(admin, Offboarding(InDays(3))))[0], "id");
        var next = Text((await Ran(admin, Offboarding(InDays(6))))[0], "id");

        Assert.All(Plans.Find(old)!.Stages, s => Assert.Equal(PersonPlans.Cancelled, s.State));
        Assert.Equal(next, Text(await Leaving(admin), "id"));
    }

    [Fact]
    public async Task What_is_missing_is_said_before_anything_changes()
    {
        await Connect();
        var admin = await SignedIn();

        var past = await admin.PostAsJsonAsync("/api/people/run", Offboarding(InDays(-1)));
        var noOu = await admin.PostAsJsonAsync("/api/people/run", new { flow = "offboard", users = new[] { "jreyes" }, when = "now" });
        var badShare = await admin.PostAsJsonAsync("/api/people/run", Offboarding("now", null, Change(1, 3, @"D:\Archive")));
        var backwards = await admin.PostAsJsonAsync("/api/people/run", Offboarding("now", [0, 30, 7]));
        var nobody = await admin.PostAsJsonAsync("/api/people/run", new { job = "close-account", when = "now" });
        var unconfirmed = await (await SignedIn(confirmed: false)).PostAsJsonAsync("/api/people/run", Offboarding("now"));

        Assert.Equal("Pick a time later than now.", await Error(past));
        Assert.Equal("Select the OU to move to.", await Error(noOu));
        Assert.Equal(PersonSteps.BadShare, await Error(badShare));
        Assert.Equal("Delete the account must run after Remove access.", await Error(backwards));
        Assert.Equal("Select the user to run it on.", await Error(nobody));
        Assert.Equal(HttpStatusCode.Forbidden, unconfirmed.StatusCode);
        Assert.False(Disabled(Jordan));
        Assert.Empty(Plans.All());
    }

    [Fact]
    public async Task A_step_that_fails_holds_the_later_jobs_until_it_is_retried()
    {
        await Connect();
        var admin = await SignedIn();
        await TestApp.Notification(admin);
        ad.Fail = s => s.StartsWith($"modify {Jordan} userAccountControl", StringComparison.OrdinalIgnoreCase) ? new LdapRefused(LdapRefused.InsufficientRights, "Insufficient access rights") : null;

        var id = Text((await Ran(admin, Offboarding("now")))[0], "id");
        var failed = await Leaving(admin);
        app.Clock.Advance(TimeSpan.FromDays(8));
        await Tick();

        Assert.Equal("Close the account failed", Text(failed, "status"));
        Assert.Equal("failed", Went(failed, 0, "disable"));
        Assert.Equal("done", Went(failed, 0, "contact")); // an offboarding job runs the rest of its steps
        Assert.Contains(Jordan, Row(Staff).Values["member"].OfType<string>()); // the next job waited

        ad.Fail = null;
        admin = await SignedIn();
        var row = (await Queue(admin)).Single(r => Text(r, "state") == "failed");
        Assert.Equal(["retry", "resolve", "cancel"], row.GetProperty("can").EnumerateArray().Select(c => c.GetString()));
        (await admin.PostAsync($"/api/people/plans/{id}/run", null)).EnsureSuccessStatusCode();
        var retried = await Leaving(admin);

        Assert.True(Disabled(Jordan));
        Assert.Equal("done", Went(retried, 0, "disable"));
        Assert.StartsWith("Remove access on", Text(retried, "status"));
    }

    [Fact]
    public async Task Marked_as_resolved_the_later_jobs_go_on()
    {
        await Connect();
        var admin = await SignedIn();
        ad.Fail = s => s.StartsWith($"modify {Jordan} userAccountControl", StringComparison.OrdinalIgnoreCase) ? new LdapRefused(LdapRefused.InsufficientRights, "Insufficient access rights") : null;
        var id = Text((await Ran(admin, Offboarding("now")))[0], "id");

        (await admin.PostAsync($"/api/people/plans/{id}/resolve", null)).EnsureSuccessStatusCode();
        app.Clock.Advance(TimeSpan.FromDays(8));

        Assert.Equal(1, await Tick());
        Assert.DoesNotContain(Jordan, Row(Staff).Values.GetValueOrDefault("member", []).OfType<string>());
        var done = (await Queue(await SignedIn())).Where(r => Text(r, "name") == "Close the account").Select(r => (Text(r, "state"), Text(r, "detail")));
        Assert.Equal([("done", "marked as resolved by admin")], done);
    }

    [Fact]
    public async Task Whoever_scheduled_it_is_reminded_the_day_before_and_a_job_they_may_no_longer_run_fails()
    {
        await Connect();
        await TestApp.Notification(await SignedIn());
        // Saved by John, signed in with Active Directory, who is in no role.
        var saved = Plans.Add([new PersonPlan
        {
            Flow = "offboard", FlowName = "Offboard a user", When = PersonJobs.Last, User = "jreyes", Name = "Jordan Reyes", Dn = Jordan, By = PlanWho.Of(new Who(SignIn.Directory, "john.smith", "AMW", []), @"AMW\john.smith"), Day = app.Clock.GetUtcNow().UtcDateTime.AddDays(2),
            Stages = [new PlanStage { N = 1, At = app.Clock.GetUtcNow().UtcDateTime.AddDays(2), Name = "Close the account", Goon = true, Steps = [new PlanStep { Kind = "disable" }] }],
        }])[0];

        app.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(5));
        await Tick();
        await Tick();
        var reminder = Assert.Single(app.Mail.Sent);
        Assert.Equal("Offboarding tomorrow: Close the account for Jordan Reyes", reminder.Subject);
        Assert.Equal(["john@amw.com"], app.Mail.With.Single().To);

        app.Clock.Advance(TimeSpan.FromDays(1));
        await Tick();
        var stage = Plans.Find(saved.Id)!.Stages[0];
        Assert.Equal(PersonPlans.Failed, stage.State);
        Assert.Equal(@"AMW\john.smith no longer has the Enable and disable accounts permission.", stage.Steps[0].Detail);
        Assert.False(Disabled(Jordan));
    }

    [Fact]
    public async Task The_window_gets_the_steps_and_each_persons_groups_reports_and_home_folder()
    {
        await Connect();
        var admin = await SignedIn();

        var look = await Body(await admin.PostAsJsonAsync("/api/people/look", new { flow = "offboard", users = new[] { "jreyes" } }));
        var jordan = look.GetProperty("people")[0];

        Assert.Equal(("Jordan Reyes", Boss), (Text(jordan, "name"), Text(jordan, "managerDn")));
        Assert.Equal("Lab Staff", Text(jordan.GetProperty("groups")[0], "name"));
        Assert.Equal("Pat Primary", Text(jordan.GetProperty("reports")[0], "name"));
        Assert.Equal(@"\\FS01\Home$\jreyes", Text(jordan, "home"));
        Assert.False(look.GetProperty("exchange").GetBoolean());
        Assert.Equal([("Close the account", 0), ("Remove access", 7), ("Delete the account", 90)], Stages(look).Select(s => (Text(s, "name"), s.GetProperty("days").GetInt32())));
    }

    [Fact]
    public async Task What_a_job_leaves_open_comes_from_the_Active_Directory_settings()
    {
        await Connect();
        var admin = await SignedIn();
        async Task Set(object body) => Assert.True((await admin.PostAsJsonAsync("/api/ad/settings", body)).IsSuccessStatusCode);
        async Task<(string?, string?)> Start(object of)
        {
            var look = await Body(await admin.PostAsJsonAsync("/api/people/look", of));
            return (look.GetProperty("moveTo").GetString(), look.GetProperty("archiveTo").GetString());
        }
        var offboard = new { flow = "offboard", users = new[] { "jreyes" } };
        var plain = await Job(admin, "Move them", [], Step("move"));

        Assert.Equal((null, null), await Start(offboard));
        await Set(new { leaverOu = $"OU=People,{Lab}" });
        await Set(new { archiveShare = @"\\FS01\Archive$\" });
        Assert.Equal(($"OU=People,{Lab}", @"\\FS01\Archive$"), await Start(offboard));
        // A move that is not an offboarding does not start from the OU for offboarded users.
        Assert.Equal((null, @"\\FS01\Archive$"), await Start(new { job = plain, users = new[] { "jreyes" } }));

        await Set(new { leaverOu = "" });
        await Set(new { archiveShare = "" });
        Assert.Equal((null, null), await Start(offboard));
    }

    [Fact]
    public async Task Every_user_a_job_creates_joins_the_groups_in_the_settings()
    {
        await Connect();
        var admin = await SignedIn();
        Assert.True((await admin.PostAsJsonAsync("/api/ad/settings", new { newUserGroups = new[] { Staff } })).IsSuccessStatusCode);
        var job = await Job(admin, "New user", FirstAndLast, Create);

        var look = await Body(await admin.PostAsJsonAsync("/api/people/look", new { job }));
        Assert.Equal("Lab Staff", look.GetProperty("joins")[0].GetString());
        var plan = (await Ran(admin, new { job, values = new Dictionary<string, string> { ["First name"] = "Maya", ["Last name"] = "Chen" } }))[0];

        Assert.Equal("done", Text(Stages(plan)[0], "state"));
        Assert.Contains(User("maya.chen")!.Dn, Row(Staff).Values["member"]);
    }

    // --- Jobs and workflows someone makes ---

    private static readonly object[] FirstAndLast = [new { label = "First name", kind = "text", required = true }, new { label = "Last name", kind = "text", required = true }];

    private static readonly object Create = Step("create", ("name", "{First name} {Last name}"), ("logon", "{First name}.{Last name}"), ("ou", Lab));

    [Fact]
    public async Task A_job_that_creates_a_user_fills_in_its_fields_and_runs_its_steps_in_order()
    {
        await Connect();
        var admin = await SignedIn();
        var job = await Job(admin, "New user", [.. FirstAndLast, new { label = "Department", kind = "choice", required = true, choices = new[] { "Sales", "IT" } }, new { label = "Manager", kind = "user" }],
            Create, Step("groups", ("groups", Staff)), Step("props", ("department", "{Department}")), Step("manager", ("manager", "{Manager}")));

        var plan = (await Ran(admin, new { job, values = new Dictionary<string, string> { ["First name"] = "Maya", ["Last name"] = "Chen", ["Department"] = "Sales", ["Manager"] = "john.smith" } }))[0];
        var ran = Stages(plan)[0];

        Assert.Equal("done", Text(ran, "state"));
        Assert.True(ran.GetProperty("created").GetBoolean());
        var maya = User("maya.chen")!;
        Assert.Equal("Sales", (string) maya.Values["department"][0]);
        Assert.Equal(John, (string) maya.Values["manager"][0]);
        Assert.Contains(maya.Dn, Row(Staff).Values["member"].OfType<string>());
        Assert.Equal(4, ran.GetProperty("changes").GetArrayLength());
        var listed = (await admin.GetFromJsonAsync<JsonElement>("/api/people")).GetProperty("jobs").EnumerateArray().Single(j => Text(j, "id") == job);
        Assert.Equal("Create {First name} {Last name} ({First name}.{Last name}) in Lab", Text(listed.GetProperty("steps")[0], "sentence"));
        Assert.Equal("Maya Chen", Text(listed.GetProperty("last"), "name"));
        Assert.Equal("Maya Chen", Text((await admin.GetFromJsonAsync<JsonElement>($"/api/people/jobs/{job}/runs"))[0], "name"));
    }

    [Fact]
    public async Task The_first_failure_stops_a_job_and_what_it_changed_is_undone_as_one()
    {
        await Connect();
        var admin = await SignedIn();
        var job = await Job(admin, "Close it", [], Step("disable"), Step("props", ("title", "Former employee")), Step("move", ("ou", "OU=Nowhere,DC=amw,DC=com")), Step("expire", ("date", "2026-12-31")));

        var ran = Stages((await Ran(admin, new { job, users = new[] { "jreyes" } }))[0])[0];
        var changes = ran.GetProperty("changes").EnumerateArray().Select(c => c.GetString()).ToList();

        Assert.Equal("failed", Text(ran, "state"));
        Assert.Equal(["done", "done", "failed", ""], ran.GetProperty("steps").EnumerateArray().Select(s => Text(s, "state")));
        Assert.Equal(2, changes.Count);
        Assert.True(Disabled(Jordan));
        (await admin.PostAsJsonAsync("/api/changes/undo", new { ids = changes })).EnsureSuccessStatusCode();
        Assert.False(Disabled(Jordan));
        Assert.False(Has(Jordan, "title"));
    }

    [Fact]
    public async Task What_is_wrong_with_a_job_or_a_workflow_is_said()
    {
        await Connect();
        var admin = await SignedIn();
        Task<HttpResponseMessage> SaveJob(params object[] steps) => admin.PostAsJsonAsync("/api/people/jobs", new { name = "Bad", steps });
        Task<HttpResponseMessage> SaveFlow(string when, params string[] jobs) => admin.PostAsJsonAsync("/api/people/flows", new { name = "Bad", on = true, when, jobs = jobs.Select(job => new { job, days = 0 }) });
        var plain = await Job(admin, "Needs a reason", [new { label = "Reason", kind = "text", required = true }], Step("disable"));

        Assert.Equal("{Boss} is not a field of this job.", await Error(await SaveJob(Step("manager", ("manager", "{Boss}")))));
        Assert.Equal("Create user can only be the first step.", await Error(await SaveJob(Step("disable"), Step("create", ("name", "x"), ("logon", "x")))));
        Assert.Equal("Enter Reason.", await Error(await admin.PostAsJsonAsync("/api/people/run", new { job = plain, users = new[] { "jreyes" } })));
        Assert.Equal("A workflow for a new user needs a first job that creates the user.", await Error(await SaveFlow("first", plain)));
        Assert.Equal("Create a new user creates a user, so the workflow can only start when a new user starts.", await Error(await SaveFlow("hand", "create-user")));
        Assert.Equal("Create a new user creates the user, so it can only be the first job.", await Error(await SaveFlow("last", plain, "create-user")));
        Assert.Equal("The workflow Offboard a user runs the job Remove access. Remove the job from the workflow first.", await Error(await admin.PostAsync("/api/people/jobs/remove-access/delete", null)));
        // Disabling an account by hand doesn't take Confirm it's you.
        (await (await SignedIn(confirmed: false)).PostAsJsonAsync("/api/people/run", new { job = plain, users = new[] { "jreyes" }, values = new { Reason = "Left" } })).EnsureSuccessStatusCode();
        Assert.True(Disabled(Jordan));
    }

    [Fact]
    public async Task A_workflow_for_a_new_user_runs_each_job_on_its_day_and_what_it_gave_is_on_record()
    {
        await Connect();
        var admin = await SignedIn();
        var create = await Job(admin, "Create them", FirstAndLast, Create);
        var groups = await Job(admin, "Give access", [], Step("groups", ("groups", Staff)));
        var flow = await Id(admin.PostAsJsonAsync("/api/people/flows", new { name = "New starter", on = true, when = "first", jobs = new[] { new { job = create, days = 0 }, new { job = groups, days = 2 } } }));

        var plan = (await Ran(admin, new { flow, values = new Dictionary<string, string> { ["First name"] = "Alex", ["Last name"] = "Kim" }, when = InDays(7) }))[0];
        var early = await Tick();
        var waiting = await Queue(admin);
        var detail = await admin.GetFromJsonAsync<JsonElement>($"/api/queue/person/{Text(plan, "id")}~1");
        var notYet = User("alex.kim");
        app.Clock.Advance(TimeSpan.FromDays(8));
        var ran = await Tick();
        var inStaff = Row(Staff).Values["member"].OfType<string>().Contains(User("alex.kim")?.Dn);
        app.Clock.Advance(TimeSpan.FromDays(2));
        ran += await Tick();
        admin = await SignedIn();

        Assert.Equal(0, early);
        Assert.Null(notYet);
        Assert.Equal([("scheduled", "create", "Alex Kim", "Create them", "once, on this date"), ("scheduled", "person", "Alex Kim", "Give access", "2 days after the start date")],
            waiting.OrderBy(r => r.GetProperty("at").GetDateTime()).Select(r => (Text(r, "state"), Text(r, "kind"), Text(r, "on"), Text(r, "name"), Text(r, "detail"))));
        Assert.Equal("Create Alex Kim (Alex.Kim) in Lab", Text(detail.GetProperty("steps")[0], "name"));
        Assert.Equal(2, ran);
        Assert.False(inStaff);
        Assert.Contains(User("alex.kim")!.Dn, Row(Staff).Values["member"].OfType<string>());
        Assert.All(await Queue(admin), r => Assert.Equal(("done", "alex.kim"), (Text(r, "state"), Text(r, "user"))));
        var given = (await admin.GetFromJsonAsync<JsonElement>("/api/ad/users/alex.kim/given")).GetProperty("entries").EnumerateArray().ToList();
        Assert.Contains(given, e => Text(e, "kind") == "account");
        Assert.Contains(given, e => Text(e, "key") == Staff && Text(e, "what") == "Group Lab Staff");
    }

    [Fact]
    public async Task What_waits_is_cancelled_or_run_now_for_each_user_and_then_does_not_run_again_on_its_date()
    {
        await Connect();
        var admin = await SignedIn();
        var job = await Job(admin, "Close it", [], Step("disable"));
        var both = await Ran(admin, new { job, users = new[] { "jreyes", "john.smith" }, when = InDays(2) });
        var (first, second) = (Text(both[0], "id"), Text(both[1], "id"));

        (await admin.PostAsync($"/api/people/plans/{first}/cancel", null)).EnsureSuccessStatusCode();
        var now = await admin.PostAsync($"/api/people/plans/{second}/run", null);
        var again = await admin.PostAsync($"/api/people/plans/{second}/run", null);
        var states = (await Queue(admin)).Select(r => (Text(r, "on"), Text(r, "state"))).Order().ToList();
        app.Clock.Advance(TimeSpan.FromDays(3));

        Assert.Equal(HttpStatusCode.OK, now.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(0, await Tick());
        Assert.Equal([("John Smith", "done"), ("Jordan Reyes", "stopped")], states);
        Assert.False(Disabled(Jordan));
        Assert.True(Disabled(John));
    }

    [Fact]
    public async Task Someone_new_with_the_same_logon_name_is_left_alone()
    {
        await Connect();
        var admin = await SignedIn();
        byte[] sid = [1, 5, 0, 0, 0, 0, 0, 5, 21, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 0xE8, 3, 0, 0];
        Row(Jordan).Values["objectSid"] = [sid];
        var job = await Job(admin, "Delete it", [], Step("delete"));
        await Ran(admin, new { job, users = new[] { "jreyes" }, when = InDays(2) });

        // deleted by hand, then somebody else gets the name
        Row(Jordan).Values["objectSid"] = [(byte[]) [.. sid[..24], 0xE9, 3, 0, 0]];
        app.Clock.Advance(TimeSpan.FromDays(3));
        await Tick();

        Assert.NotNull(User("jreyes"));
        var stage = Plans.All().Single().Stages[0];
        Assert.Equal(PersonPlans.Failed, stage.State);
        Assert.StartsWith("jreyes is a different account now", stage.Problem);
    }

    [Fact]
    public async Task A_retry_goes_on_with_the_account_that_was_already_made()
    {
        await Connect();
        var admin = await SignedIn();
        Row(Pat).Values["department"] = ["Sales"];
        var job = await Job(admin, "New user", FirstAndLast,
            Step("create", ("name", "{First name} {Last name}"), ("logon", "{First name}.{Last name}"), ("ou", Lab), ("template", (string) Row(Pat).Values["sAMAccountName"][0])));
        ad.Fail = s => s.StartsWith("modify CN=Maya Chen", StringComparison.OrdinalIgnoreCase) && s.Contains("department", StringComparison.OrdinalIgnoreCase)
            ? new LdapRefused(LdapRefused.InsufficientRights, "Insufficient access rights") : null;

        var plan = (await Ran(admin, new { job, values = new Dictionary<string, string> { ["First name"] = "Maya", ["Last name"] = "Chen" } }))[0];
        Assert.Equal("failed", Text(Stages(plan)[0], "state"));
        Assert.NotNull(User("maya.chen"));

        ad.Fail = null;
        var again = await Body(await admin.PostAsync($"/api/people/plans/{Text(plan, "id")}/run", null));

        Assert.Equal("done", Text(again, "state"));
        Assert.Equal("Sales", (string) User("maya.chen")!.Values["department"][0]);
        Assert.Single(ad.Rows, r => r.Values.TryGetValue("sAMAccountName", out var name) && (string) name[0] == "maya.chen");
    }

    [Fact]
    public async Task An_OU_from_a_field_is_not_what_the_next_run_starts_with()
    {
        await Connect();
        var admin = await SignedIn();
        var plain = await Job(admin, "Move them", [], Step("move", ("ou", People)));
        var asks = await Job(admin, "Move there", [new { label = "Office", kind = "ou", required = true }], Step("move", ("ou", "{Office}")));

        await Ran(admin, new { job = plain, users = new[] { "jreyes" } });
        await Ran(admin, new { job = asks, users = new[] { "jreyes" }, values = new { Office = Lab } });

        Assert.Equal(People, Plans.Used().MoveTo);
        Assert.Equal(Jordan, User("jreyes")!.Dn);
    }

    [Fact]
    public async Task One_that_breaks_does_not_hold_up_the_others()
    {
        await Connect();
        var admin = await SignedIn();
        var job = await Job(admin, "Close it", [], Step("archive", ("to", @"\\FS01\Archive$")), Step("disable"));
        await Ran(admin, new { job, users = new[] { "jreyes", "john.smith" }, when = InDays(2) });

        homes.Slow = true;
        app.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(2, await Tick());

        var states = Plans.All().ToDictionary(p => p.User!, p => p.Stages[0]);
        Assert.Equal((PersonPlans.Failed, "It took too long to answer."), (states["jreyes"].State, states["jreyes"].Steps[0].Detail));
        Assert.Equal(PersonPlans.Done, states["john.smith"].State);
        Assert.True(Disabled(John));
    }

    [Fact]
    public async Task Signing_someone_out_stays_inside_the_groups_of_whoever_runs_it()
    {
        await Connect();
        var admin = await SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await Client("WS-01", "Windows 11 Pro", @"AMW\jreyes");
        await Client("SRV-01", "Windows Server 2022 Standard", @"AMW\jreyes");
        await Client("WS-02", "Windows 11 Pro", @"AMW\someone");

        var role = await Id(admin.PostAsJsonAsync("/api/roles", new { name = "Helpers", color = "#5FD4A0" }));
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Helpers", color = "#5FD4A0", permissions = new[] { "ad.view", "seats.view", "seats.actions" }, levels = TestApp.WorkstationsOnly }))
            .EnsureSuccessStatusCode();
        host.Services.GetRequiredService<Accounts>().Add("helper", "helper password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "helper" })).EnsureSuccessStatusCode();

        var plan = Plans.Add([new PersonPlan
        {
            User = "jreyes", Name = "Jordan Reyes", Dn = Jordan, By = PlanWho.Of(new Who(SignIn.Local, "helper", null, []), "helper"), Day = app.Clock.GetUtcNow().UtcDateTime,
            Stages = [new PlanStage { N = 1, At = app.Clock.GetUtcNow().UtcDateTime, Name = "Sign out", Steps = [new PlanStep { Kind = "signout" }] }],
        }])[0];
        await Tick();

        var step = Plans.Find(plan.Id)!.Stages[0].Steps[0];
        Assert.Equal(("failed", "Signing out of WS-01. This is in the Queue. Jordan Reyes is signed in to 1 computer that the roles of helper do not cover. Someone with access to it can retry this."),
            (step.State, step.Detail));
        var target = Assert.Single(host.Services.GetRequiredService<DeviceJobs>().Read(jobs => jobs.Single()).Targets);
        Assert.Equal("WS-01", target.Computer);
    }

    private async Task Client(string computer, string os, string user)
    {
        var joined = await Body(await host.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.539" }));
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("RabbidLab-Client", $"{Text(joined, "id")}:{Text(joined, "secret")}");
        (await client.PostAsJsonAsync("/api/clients/checkin", new { computer, os, version = "1.1.539", user })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_new_date_gets_a_new_reminder()
    {
        await Connect();
        var admin = await SignedIn();
        var id = Text((await Ran(admin, Offboarding(InDays(2))))[0], "id");
        app.Clock.Advance(Plans.Find(id)!.Day - TimeSpan.FromHours(20) - app.Clock.GetUtcNow().UtcDateTime);
        await Tick();
        Assert.True(Plans.Find(id)!.Stages[0].Reminded);

        admin = await SignedIn();
        var same = Plans.Find(id)!;
        var box = host.Services.GetRequiredService<PlanTimes>().ForBox(same.Day);
        (await admin.PostAsJsonAsync($"/api/people/plans/{id}", new { when = box })).EnsureSuccessStatusCode();
        Assert.True(Plans.Find(id)!.Stages[0].Reminded);

        (await admin.PostAsJsonAsync($"/api/people/plans/{id}", new { when = InDays(9) })).EnsureSuccessStatusCode();
        Assert.False(Plans.Find(id)!.Stages[0].Reminded);
    }

    [Fact]
    public async Task Changing_a_job_later_does_not_change_what_is_already_scheduled()
    {
        await Connect();
        var admin = await SignedIn();
        var job = await Job(admin, "Close it", [], Step("disable"));
        await Ran(admin, new { job, users = new[] { "jreyes" }, when = InDays(2) });

        await Id(admin.PostAsJsonAsync("/api/people/jobs", new { id = job, name = "Close it", steps = new[] { Step("contact") } }));
        app.Clock.Advance(TimeSpan.FromDays(3));
        await Tick();

        Assert.True(Disabled(Jordan));
        Assert.True(Has(Jordan, "telephoneNumber"));
    }

    // --- A browser on the host with the real tools ---------------------------------------------------------------

    private async Task<HttpClient> SignedIn(bool confirmed = true)
    {
        var page = host.CreateDefaultClient(new Uri("http://localhost"), new AutoMfa(app), new CookieContainerHandler());
        page.DefaultRequestHeaders.Add("X-Rabbid-Lab", "1");
        if (!(await page.PostAsJsonAsync("/api/setup/local", new { username = "admin", password = "correct horse" })).IsSuccessStatusCode)
        {
            (await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" })).EnsureSuccessStatusCode();
        }
        if (confirmed)
        {
            (await page.PostAsJsonAsync("/api/confirm", new { password = "correct horse", code = app.MfaSecrets.ContainsKey("admin") ? app.MfaCode("admin") : null })).EnsureSuccessStatusCode();
        }
        return page;
    }
}

/// <summary>Home folders that are only written down: what was moved where, and what was deleted.</summary>
public sealed class FakeHomes : IHomeFolders
{
    public List<(string From, string Into)> Moved { get; } = [];
    public List<string> Deleted { get; } = [];
    public bool Slow { get; set; }

    public Task<string> Create(string path, string sid, CancellationToken stop) => Task.FromResult(path);

    public Task<string> Move(string path, string intoFolder, CancellationToken stop)
    {
        if (Slow)
        {
            throw new TaskCanceledException();
        }

        Moved.Add((path, intoFolder));
        return Task.FromResult($@"{intoFolder}\{path.Split('\\')[^1]}");
    }

    public Task Delete(string path, CancellationToken stop)
    {
        Deleted.Add(path);
        return Task.CompletedTask;
    }
}
