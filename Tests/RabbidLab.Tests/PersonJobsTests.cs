using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class PersonJobsTests : PeopleTestsBase
{
    private static readonly object[] FirstAndLast =
    [new { label = "First name", kind = "text", required = true }, new { label = "Last name", kind = "text", required = true }];
    private static readonly object Create = Step("create",
        ("name", "{First name} {Last name}"),
        ("logon", "{First name}.{Last name}"),
        ("ou", Lab));

    [Fact]
    public async Task Each_change_can_be_undone_on_its_own()
    {
        await Connect();
        var admin = await App.SignedIn();
        var job = await Job(admin, "Close it", [], Step("disable"), Step("contact"));

        await Run(admin, new { job, users = new[] { "jreyes" } });
        var entries = (await admin.GetJson("/api/activity?count=100")).EnumerateArray().ToList();
        var disabled = entries.First(e => e.Text("title") == "Disabled jreyes").Text("change");
        var change = App.Services.GetRequiredService<ChangeJournal>().Find(disabled);
        await admin.PostAsync($"/api/changes/{disabled}/undo", null).Ok();

        Assert.Equal((Permissions.AdEnable, "admin"), (change!.Permission, change.By));
        Assert.False(IsDisabled(Jordan));
        Assert.False(Has(Jordan, "telephoneNumber"));
    }

    [Fact]
    public async Task Every_user_a_job_creates_joins_the_groups_in_the_settings()
    {
        await Connect();
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/ad/settings", new { newUserGroups = new[] { Staff } }).Ok();

        var job = await Job(admin, "New user", FirstAndLast, Create);

        var look = await admin.PostAsJsonAsync("/api/people/look", new { job }).Json();
        Assert.Equal("Lab Staff", look.GetProperty("joins")[0].GetString());

        var plan = (await Run(admin, new
        {
            job,
            values = new Dictionary<string, string> { ["First name"] = "Maya", ["Last name"] = "Chen" },
        }))[0];

        Assert.Equal("done", Stages(plan)[0].Text("state"));
        Assert.Contains(User("maya.chen")!.Dn, Row(Staff).Values["member"]);
    }

    [Fact]
    public async Task A_job_that_creates_a_user_fills_in_its_fields_and_runs_its_steps_in_order()
    {
        await Connect();
        var admin = await App.SignedIn();
        var job = await Job(
            admin,
            "New user",
            [
                .. FirstAndLast,
                new { label = "Department", kind = "choice", required = true, choices = new[] { "Sales", "IT" } },
                new { label = "Manager", kind = "user" },
            ],
            Create,
            Step("groups", ("groups", Staff)),
            Step("props", ("department", "{Department}")),
            Step("manager", ("manager", "{Manager}")));

        var plan = (await Run(admin, new
        {
            job,
            values = new Dictionary<string, string>
            {
                ["First name"] = "Maya",
                ["Last name"] = "Chen",
                ["Department"] = "Sales",
                ["Manager"] = "john.smith",
            },
        }))[0];
        var ran = Stages(plan)[0];

        Assert.Equal("done", ran.Text("state"));
        Assert.True(ran.Is("created"));

        var maya = User("maya.chen")!;
        Assert.Equal("Sales", Text(maya, "department"));
        Assert.Equal(John, Text(maya, "manager"));
        Assert.Contains(maya.Dn, Row(Staff).Values["member"].OfType<string>());
        Assert.Equal(4, ran.Items("changes").Count);

        var listed = (await admin.GetJson("/api/people")).Items("jobs").Single(j => j.Text("id") == job);
        Assert.Equal("Create {First name} {Last name} ({First name}.{Last name}) in Lab", listed.GetProperty("steps")[0].Text("sentence"));
        Assert.Equal("Maya Chen", listed.GetProperty("last").Text("name"));
        Assert.Equal("Maya Chen", (await admin.GetJson($"/api/people/jobs/{job}/runs"))[0].Text("name"));
    }

    [Fact]
    public async Task The_first_failure_stops_a_job_and_what_it_changed_is_undone_as_one()
    {
        await Connect();
        var admin = await App.SignedIn();
        var job = await Job(
            admin,
            "Close it",
            [],
            Step("disable"),
            Step("props", ("title", "Former employee")),
            Step("move", ("ou", "OU=Nowhere,DC=contoso,DC=com")),
            Step("expire", ("date", "2026-12-31")));

        var ran = Stages((await Run(admin, new { job, users = new[] { "jreyes" } }))[0])[0];
        var changes = ran.Items("changes").Select(c => c.GetString()).ToList();

        Assert.Equal("failed", ran.Text("state"));
        Assert.Equal(["done", "done", "failed", ""], ran.Items("steps").Select(s => s.Text("state")));
        Assert.Equal(2, changes.Count);
        Assert.True(IsDisabled(Jordan));

        await admin.PostAsJsonAsync("/api/changes/undo", new { ids = changes }).Ok();
        Assert.False(IsDisabled(Jordan));
        Assert.False(Has(Jordan, "title"));
    }

    [Fact]
    public async Task What_is_wrong_with_a_job_or_a_workflow_is_said()
    {
        await Connect();
        var admin = await App.SignedIn();
        Task<HttpResponseMessage> SaveJob(params object[] steps) => admin.PostAsJsonAsync("/api/people/jobs", new { name = "Bad", steps });
        Task<HttpResponseMessage> SaveFlow(string when, params string[] jobs) => admin.PostAsJsonAsync("/api/people/flows", new
        {
            name = "Bad",
            on = true,
            when,
            jobs = jobs.Select(job => new { job, days = 0 }),
        });
        var plain = await Job(admin, "Needs a reason", [new { label = "Reason", kind = "text", required = true }], Step("disable"));

        Assert.Equal("{Boss} is not a field of this job.", await SaveJob(Step("manager", ("manager", "{Boss}"))).Error());
        Assert.Equal(
            "Create user can only be the first step.",
            await SaveJob(Step("disable"), Step("create", ("name", "x"), ("logon", "x"))).Error());
        Assert.Equal(
            "Enter Reason.",
            await admin.PostAsJsonAsync("/api/people/run", new { job = plain, users = new[] { "jreyes" } }).Error());
        Assert.Equal("A workflow for a new user needs a first job that creates the user.", await SaveFlow("first", plain).Error());
        Assert.Equal(
            "Create a new user creates a user, so the workflow can only start when a new user starts.",
            await SaveFlow("hand", "create-user").Error());
        Assert.Equal(
            "Create a new user creates the user, so it can only be the first job.",
            await SaveFlow("last", plain, "create-user").Error());
        Assert.Equal(
            "The workflow Offboard a user runs the job Remove access. Remove the job from the workflow first.",
            await admin.PostAsync("/api/people/jobs/remove-access/delete", null).Error());

        // a job that only disables an account does not ask to confirm
        await (await App.SignedIn(confirmed: false)).PostAsJsonAsync("/api/people/run", new
        {
            job = plain,
            users = new[] { "jreyes" },
            values = new { Reason = "Left" },
        }).Ok();
        Assert.True(IsDisabled(Jordan));
    }

    [Fact]
    public async Task A_workflow_for_a_new_user_runs_each_job_on_its_day_and_what_it_gave_is_on_record()
    {
        await Connect();
        var admin = await App.SignedIn();
        var create = await Job(admin, "Create them", FirstAndLast, Create);
        var groups = await Job(admin, "Give access", [], Step("groups", ("groups", Staff)));
        var flow = await admin.PostAsJsonAsync("/api/people/flows", new
        {
            name = "New starter",
            on = true,
            when = "first",
            jobs = new[] { new { job = create, days = 0 }, new { job = groups, days = 2 } },
        }).Id();

        var plan = (await Run(admin, new
        {
            flow,
            values = new Dictionary<string, string> { ["First name"] = "Alex", ["Last name"] = "Kim" },
            when = InDays(7),
        }))[0];
        var early = await Tick();
        var waiting = await Queue(admin);
        var detail = await admin.GetJson($"/api/queue/person/{plan.Text("id")}~1");
        var notYet = User("alex.kim");
        App.Clock.Advance(TimeSpan.FromDays(8));
        var ran = await Tick();
        var inStaff = Row(Staff).Values["member"].OfType<string>().Contains(User("alex.kim")?.Dn);
        App.Clock.Advance(TimeSpan.FromDays(2));
        ran += await Tick();
        admin = await App.SignedIn();

        Assert.Equal(0, early);
        Assert.Null(notYet);
        Assert.Equal(
            [
                ("scheduled", "create", "Alex Kim", "Create them", "once, on this date"),
                ("scheduled", "person", "Alex Kim", "Give access", "2 days after the start date"),
            ],
            waiting.OrderBy(r => r.GetProperty("at").GetDateTime()).Select(
                r => (r.Text("state"), r.Text("kind"), r.Text("on"), r.Text("name"), r.Text("detail"))));
        Assert.Equal("Create Alex Kim (Alex.Kim) in Lab", detail.GetProperty("steps")[0].Text("name"));
        Assert.Equal(2, ran);
        Assert.False(inStaff);
        Assert.Contains(User("alex.kim")!.Dn, Row(Staff).Values["member"].OfType<string>());
        Assert.All(await Queue(admin), r => Assert.Equal(("done", "alex.kim"), (r.Text("state"), r.Text("user"))));

        var given = (await admin.GetJson("/api/ad/users/alex.kim/given")).Items("entries");
        Assert.Contains(given, e => e.Text("kind") == "account");
        Assert.Contains(given, e => e.Text("key") == Staff && e.Text("what") == "Group Lab Staff");
    }

    [Fact]
    public async Task What_waits_is_cancelled_or_run_now_for_each_user_and_then_does_not_run_again_on_its_date()
    {
        await Connect();
        var admin = await App.SignedIn();
        var job = await Job(admin, "Close it", [], Step("disable"));
        var both = await Run(admin, new { job, users = new[] { "jreyes", "john.smith" }, when = InDays(2) });
        var (first, second) = (both[0].Text("id"), both[1].Text("id"));

        await admin.PostAsync($"/api/people/plans/{first}/cancel", null).Ok();
        var now = await admin.PostAsync($"/api/people/plans/{second}/run", null);
        var again = await admin.PostAsync($"/api/people/plans/{second}/run", null);
        var states = (await Queue(admin)).Select(r => (r.Text("on"), r.Text("state"))).Order().ToList();
        App.Clock.Advance(TimeSpan.FromDays(3));

        Assert.Equal(HttpStatusCode.OK, now.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(0, await Tick());
        Assert.Equal([("John Smith", "done"), ("Jordan Reyes", "stopped")], states);
        Assert.False(IsDisabled(Jordan));
        Assert.True(IsDisabled(John));
    }

    [Fact]
    public async Task Someone_new_with_the_same_logon_name_is_left_alone()
    {
        await Connect();
        var admin = await App.SignedIn();
        byte[] sid = [1, 5, 0, 0, 0, 0, 0, 5, 21, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 0xE8, 3, 0, 0];
        Row(Jordan).Values["objectSid"] = [sid];
        var job = await Job(admin, "Delete it", [], Step("delete"));
        await Run(admin, new { job, users = new[] { "jreyes" }, when = InDays(2) });

        // deleted by hand, then somebody else gets the name
        Row(Jordan).Values["objectSid"] = [(byte[]) [.. sid[..24], 0xE9, 3, 0, 0]];
        App.Clock.Advance(TimeSpan.FromDays(3));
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
        var admin = await App.SignedIn();
        Row(Pat).Values["department"] = ["Sales"];
        var job = await Job(
            admin,
            "New user",
            FirstAndLast,
            Step("create",
                ("name", "{First name} {Last name}"),
                ("logon", "{First name}.{Last name}"),
                ("ou", Lab),
                ("template", Text(Row(Pat), "sAMAccountName")!)));
        RefuseWrites("modify CN=Maya Chen", "department");

        var plan = (await Run(admin, new
        {
            job,
            values = new Dictionary<string, string> { ["First name"] = "Maya", ["Last name"] = "Chen" },
        }))[0];
        Assert.Equal("failed", Stages(plan)[0].Text("state"));
        Assert.NotNull(User("maya.chen"));

        ad.Fail = null;
        var again = await admin.PostAsync($"/api/people/plans/{plan.Text("id")}/run", null).Json();

        Assert.Equal("done", again.Text("state"));
        Assert.Equal("Sales", Text(User("maya.chen")!, "department"));
        Assert.Single(ad.Rows, row => Text(row, "sAMAccountName") == "maya.chen");
    }

    [Fact]
    public async Task An_OU_from_a_field_is_not_what_the_next_run_starts_with()
    {
        await Connect();
        var admin = await App.SignedIn();
        var plain = await Job(admin, "Move them", [], Step("move", ("ou", People)));
        var asks = await Job(
            admin,
            "Move there",
            [new { label = "Office", kind = "ou", required = true }],
            Step("move", ("ou", "{Office}")));

        await Run(admin, new { job = plain, users = new[] { "jreyes" } });
        await Run(admin, new { job = asks, users = new[] { "jreyes" }, values = new { Office = Lab } });

        Assert.Equal(People, Plans.Used().MoveTo);
        Assert.Equal(Jordan, User("jreyes")!.Dn);
    }

    [Fact]
    public async Task One_that_breaks_does_not_hold_up_the_others()
    {
        await Connect();
        var admin = await App.SignedIn();
        var job = await Job(admin, "Close it", [], Step("archive", ("to", @"\\FS01\Archive$")), Step("disable"));
        await Run(admin, new { job, users = new[] { "jreyes", "john.smith" }, when = InDays(2) });

        homes.Slow = true;
        App.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(2, await Tick());

        var states = Plans.All().ToDictionary(p => p.User!, p => p.Stages[0]);
        Assert.Equal((PersonPlans.Failed, "It took too long to answer."), (states["jreyes"].State, states["jreyes"].Steps[0].Detail));
        Assert.Equal(PersonPlans.Done, states["john.smith"].State);
        Assert.True(IsDisabled(John));
    }

    [Fact]
    public async Task Signing_someone_out_stays_inside_the_groups_of_whoever_runs_it()
    {
        await Connect();
        var admin = await App.SignedIn();
        await admin.LetComputersIn();
        await SignInTo("WS-01", "Windows 11 Pro", @"CONTOSO\jreyes");
        await SignInTo("SRV-01", "Windows Server 2022 Standard", @"CONTOSO\jreyes");
        await SignInTo("WS-02", "Windows 11 Pro", @"CONTOSO\someone");

        var role = await admin.AddRole("Helpers", TestPeople.WorkstationsOnly, ["ad.view", "seats.view", "seats.actions"]);
        await admin.AddPerson("helper", role);

        var plan = Plans.Add(
        [
            new PersonPlan
            {
                User = "jreyes",
                Name = "Jordan Reyes",
                Dn = Jordan,
                By = PlanWho.Of(new Who(SignIn.Local, "helper", null, []), "helper"),
                Day = App.Clock.GetUtcNow().UtcDateTime,
                Stages =
                [
                    new PlanStage
                    {
                        N = 1,
                        At = App.Clock.GetUtcNow().UtcDateTime,
                        Name = "Sign out",
                        Steps = [new PlanStep { Kind = "signout" }],
                    },
                ],
            },
        ])[0];
        await Tick();

        var step = Plans.Find(plan.Id)!.Stages[0].Steps[0];
        Assert.Equal("failed", step.State);
        Assert.Equal(
            "Signing out of WS-01. This is in the Queue."
                + " Jordan Reyes is signed in to 1 computer that the roles of helper do not cover. Someone with access to it can retry this.",
            step.Detail);

        var target = Assert.Single(App.Services.GetRequiredService<DeviceJobs>().Read(jobs => jobs.Single()).Targets);
        Assert.Equal("WS-01", target.Computer);
    }

    private async Task SignInTo(string computer, string os, string user)
    {
        var (_, client) = await App.Join(computer, os);
        await client.PostAsJsonAsync("/api/clients/checkin", new { computer, os, version = "1.1.650", user }).Ok();
    }

    [Fact]
    public async Task Changing_a_job_later_does_not_change_what_is_already_scheduled()
    {
        await Connect();
        var admin = await App.SignedIn();
        var job = await Job(admin, "Close it", [], Step("disable"));
        await Run(admin, new { job, users = new[] { "jreyes" }, when = InDays(2) });

        await admin.PostAsJsonAsync("/api/people/jobs", new { id = job, name = "Close it", steps = new[] { Step("contact") } }).Ok();
        App.Clock.Advance(TimeSpan.FromDays(3));
        await Tick();

        Assert.True(IsDisabled(Jordan));
        Assert.True(Has(Jordan, "telephoneNumber"));
    }
}
