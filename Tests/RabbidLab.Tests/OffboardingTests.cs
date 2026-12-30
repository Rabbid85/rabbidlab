using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class OffboardingTests : PeopleTestsBase
{
    private static object Change(int stage, int step, string? value = null, bool off = false) => new { stage, step, off, value };

    // as the Offboard window sends it
    private static object Offboarding(string? when, List<int>? days = null, params object[] more) => new
    {
        flow = "offboard",
        users = new[] { "jreyes" },
        when,
        days,
        changes = new[] { Change(0, 4, John), Change(0, 6, "Left the company."), Change(1, 1, People), Change(1, 3, @"\\FS01\Archive$") }
            .Concat(more),
    };

    private static async Task<JsonElement> Leaving(HttpClient page) =>
        (await page.GetJson("/api/people/leaving/jreyes")).GetProperty("plan");

    private static string Went(JsonElement plan, int stage, string kind) =>
        Stages(plan)[stage].Items("steps").Single(s => s.Text("kind") == kind).Text("state");

    [Fact]
    public async Task Each_job_runs_at_the_same_time_of_day_also_over_a_change_to_daylight_saving_time()
    {
        await Connect();
        var admin = await App.SignedIn();

        await Run(admin, Offboarding(InDays(2), [0, 100, 200]));

        Assert.All(Stages(await Leaving(admin)), stage => Assert.EndsWith("5:00 PM", stage.Text("shown")));
    }

    [Fact]
    public async Task Offboarding_now_closes_the_account_and_each_later_job_runs_on_its_day()
    {
        await Connect();
        var admin = await App.SignedIn();
        await admin.AddMail();

        await Run(admin, Offboarding("now"));
        var first = await Leaving(admin);

        Assert.True(IsDisabled(Jordan));
        Assert.Equal(John, Text(Row(Pat), "manager"));
        Assert.False(Has(Jordan, "manager"));
        Assert.False(Has(Jordan, "telephoneNumber"));
        Assert.StartsWith("Left the company.", Text(Row(Jordan), "description"));
        Assert.Equal("done", Stages(first)[0].Text("state"));
        Assert.Equal("skipped", Went(first, 0, "signout"));
        Assert.Equal("skipped", Went(first, 0, "hide"));

        var told = Assert.Single(App.Mail.Sent);
        Assert.Equal("Jordan Reyes has been offboarded", told.Subject);
        Assert.Equal(["boss@contoso.com"], App.Mail.With.Single().To);
        Assert.Contains(Jordan, Row(Staff).Values["member"].OfType<string>());
        Assert.Equal(
            "Remove access on " + App.Clock.GetLocalNow().AddDays(7).ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture),
            first.Text("status"));

        Assert.Equal(0, await Tick());

        App.Clock.Advance(TimeSpan.FromDays(7));
        Assert.Equal(1, await Tick());
        Assert.DoesNotContain(Jordan, Row(Staff).Values.GetValueOrDefault("member", []).OfType<string>());
        Assert.Equal($"CN=Jordan Reyes,{People}", User("jreyes")!.Dn);
        Assert.Equal([(@"\\FS01\Home$\jreyes", @"\\FS01\Archive$")], homes.Moved);

        App.Clock.Advance(TimeSpan.FromDays(83));
        Assert.Equal(1, await Tick());
        Assert.Null(User("jreyes"));
        Assert.Equal([@"\\FS01\Archive$\jreyes"], homes.Deleted);

        admin = await App.SignedIn();
        Assert.Equal("Complete", (await Leaving(admin)).Text("status"));

        var log = (await admin.GetJson("/api/activity?count=500")).EnumerateArray().Select(e => e.Text("title")).ToList();
        Assert.Contains("Started Offboard a user for jreyes", log);
        Assert.Contains("Disabled jreyes", log);
        Assert.Contains("Reset the password for jreyes", log);
        Assert.Contains("Ran Remove access for jreyes", log);
        Assert.Contains("Moved jreyes", log);
        Assert.Contains("Deleted the AD user jreyes", log);
    }

    [Fact]
    public async Task A_scheduled_offboarding_changes_nothing_until_its_time_and_can_be_edited_or_cancelled()
    {
        await Connect();
        var admin = await App.SignedIn();

        var id = (await Run(admin, Offboarding(InDays(3))))[0].Text("id");
        await Tick();
        Assert.False(IsDisabled(Jordan));
        Assert.Equal("scheduled", Stages(await Leaving(admin))[0].Text("state"));

        await admin.PostAsJsonAsync($"/api/people/plans/{id}", new
        {
            when = InDays(5, 9),
            days = new[] { 0, 14, 90 },
            changes = new[] { Change(0, 0, off: true) },
        }).Ok();
        var changed = await Leaving(admin);
        Assert.Equal([0, 14, 90], Stages(changed).Select(s => s.Number("days")));
        Assert.Equal(
            TimeSpan.FromDays(14),
            Stages(changed)[1].GetProperty("at").GetDateTime() - Stages(changed)[0].GetProperty("at").GetDateTime());
        Assert.True(Stages(changed)[0].GetProperty("steps")[0].Is("off"));
        Assert.Equal(People, Stages(changed)[1].GetProperty("steps")[1].GetProperty("values").Text("ou"));

        await admin.PostAsync($"/api/people/plans/{id}/cancel", null).Ok();
        App.Clock.Advance(TimeSpan.FromDays(200));
        Assert.Equal(0, await Tick());
        Assert.False(IsDisabled(Jordan));
        Assert.Equal("Cancelled", (await Leaving(await App.SignedIn())).Text("status"));
    }

    [Fact]
    public async Task Offboarding_someone_again_replaces_what_was_still_waiting()
    {
        await Connect();
        var admin = await App.SignedIn();

        var old = (await Run(admin, Offboarding(InDays(3))))[0].Text("id");
        var next = (await Run(admin, Offboarding(InDays(6))))[0].Text("id");

        Assert.All(Plans.Find(old)!.Stages, s => Assert.Equal(PersonPlans.Cancelled, s.State));
        Assert.Equal(next, (await Leaving(admin)).Text("id"));
    }

    [Fact]
    public async Task What_is_missing_is_said_before_anything_changes()
    {
        await Connect();
        var admin = await App.SignedIn();

        var past = await admin.PostAsJsonAsync("/api/people/run", Offboarding(InDays(-1)));
        var noOu = await admin.PostAsJsonAsync("/api/people/run", new { flow = "offboard", users = new[] { "jreyes" }, when = "now" });
        var badShare = await admin.PostAsJsonAsync("/api/people/run", Offboarding("now", null, Change(1, 3, @"D:\Archive")));
        var backwards = await admin.PostAsJsonAsync("/api/people/run", Offboarding("now", [0, 30, 7]));
        var nobody = await admin.PostAsJsonAsync("/api/people/run", new { job = "close-account", when = "now" });
        var unconfirmed = await (await App.SignedIn(confirmed: false)).PostAsJsonAsync("/api/people/run", Offboarding("now"));

        Assert.Equal("Pick a time later than now.", await past.Error());
        Assert.Equal("Select the OU to move to.", await noOu.Error());
        Assert.Equal(PersonSteps.BadShare, await badShare.Error());
        Assert.Equal("Delete the account must run after Remove access.", await backwards.Error());
        Assert.Equal("Select the user to run it on.", await nobody.Error());
        Assert.Equal(HttpStatusCode.Forbidden, unconfirmed.StatusCode);
        Assert.False(IsDisabled(Jordan));
        Assert.Empty(Plans.All());
    }

    [Fact]
    public async Task A_step_that_fails_holds_the_later_jobs_until_it_is_retried()
    {
        await Connect();
        var admin = await App.SignedIn();
        await admin.AddMail();
        RefuseWrites($"modify {Jordan}", "userAccountControl");

        var id = (await Run(admin, Offboarding("now")))[0].Text("id");
        var failed = await Leaving(admin);
        App.Clock.Advance(TimeSpan.FromDays(8));
        await Tick();

        Assert.Equal("Close the account failed", failed.Text("status"));
        Assert.Equal("failed", Went(failed, 0, "disable"));
        Assert.Equal("done", Went(failed, 0, "contact"));
        Assert.Contains(Jordan, Row(Staff).Values["member"].OfType<string>());

        ad.Fail = null;
        admin = await App.SignedIn();
        var row = (await Queue(admin)).Single(r => r.Text("state") == "failed");
        Assert.Equal(["retry", "resolve", "cancel"], row.Items("can").Select(c => c.GetString()));

        await admin.PostAsync($"/api/people/plans/{id}/run", null).Ok();
        var retried = await Leaving(admin);

        Assert.True(IsDisabled(Jordan));
        Assert.Equal("done", Went(retried, 0, "disable"));
        Assert.StartsWith("Remove access on", retried.Text("status"));
    }

    [Fact]
    public async Task Marked_as_resolved_the_later_jobs_go_on()
    {
        await Connect();
        var admin = await App.SignedIn();
        RefuseWrites($"modify {Jordan}", "userAccountControl");
        var id = (await Run(admin, Offboarding("now")))[0].Text("id");

        await admin.PostAsync($"/api/people/plans/{id}/resolve", null).Ok();
        App.Clock.Advance(TimeSpan.FromDays(8));

        Assert.Equal(1, await Tick());
        Assert.DoesNotContain(Jordan, Row(Staff).Values.GetValueOrDefault("member", []).OfType<string>());

        var done = (await Queue(await App.SignedIn())).Where(r => r.Text("name") == "Close the account").Select(
            r => (r.Text("state"), r.Text("detail")));
        Assert.Equal([("done", "marked as resolved by admin")], done);
    }

    [Fact]
    public async Task Whoever_scheduled_it_is_reminded_the_day_before_and_a_job_they_may_no_longer_run_fails()
    {
        await Connect();
        await (await App.SignedIn()).AddMail();

        // John signs in with Active Directory and is in no role
        var saved = Plans.Add(
        [
            new PersonPlan
            {
                Flow = "offboard",
                FlowName = "Offboard a user",
                When = PersonJobs.Last,
                User = "jreyes",
                Name = "Jordan Reyes",
                Dn = Jordan,
                By = PlanWho.Of(new Who(SignIn.Directory, "john.smith", "CONTOSO", []), @"CONTOSO\john.smith"),
                Day = App.Clock.GetUtcNow().UtcDateTime.AddDays(2),
                Stages =
                [
                    new PlanStage
                    {
                        N = 1,
                        At = App.Clock.GetUtcNow().UtcDateTime.AddDays(2),
                        Name = "Close the account",
                        Goon = true,
                        Steps = [new PlanStep { Kind = "disable" }],
                    },
                ],
            },
        ])[0];

        App.Clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(5));
        await Tick();
        await Tick();
        var reminder = Assert.Single(App.Mail.Sent);
        Assert.Equal("Offboarding tomorrow: Close the account for Jordan Reyes", reminder.Subject);
        Assert.Equal(["john@contoso.com"], App.Mail.With.Single().To);

        App.Clock.Advance(TimeSpan.FromDays(1));
        await Tick();
        var stage = Plans.Find(saved.Id)!.Stages[0];
        Assert.Equal(PersonPlans.Failed, stage.State);
        Assert.Equal(@"CONTOSO\john.smith no longer has the Enable and disable accounts permission.", stage.Steps[0].Detail);
        Assert.False(IsDisabled(Jordan));
    }

    [Fact]
    public async Task The_window_gets_the_steps_and_each_persons_groups_reports_and_home_folder()
    {
        await Connect();
        var admin = await App.SignedIn();

        var look = await admin.PostAsJsonAsync("/api/people/look", new { flow = "offboard", users = new[] { "jreyes" } }).Json();
        var jordan = look.GetProperty("people")[0];

        Assert.Equal(("Jordan Reyes", Boss), (jordan.Text("name"), jordan.Text("managerDn")));
        Assert.Equal("Lab Staff", jordan.GetProperty("groups")[0].Text("name"));
        Assert.Equal("Pat Primary", jordan.GetProperty("reports")[0].Text("name"));
        Assert.Equal(@"\\FS01\Home$\jreyes", jordan.Text("home"));
        Assert.False(look.Is("exchange"));
        Assert.Equal(
            [("Close the account", 0), ("Remove access", 7), ("Delete the account", 90)],
            Stages(look).Select(s => (s.Text("name"), s.Number("days"))));
    }

    [Fact]
    public async Task What_a_job_leaves_open_comes_from_the_Active_Directory_settings()
    {
        await Connect();
        var admin = await App.SignedIn();
        Task Set(object body) => admin.PostAsJsonAsync("/api/ad/settings", body).Ok();
        async Task<(string?, string?)> Start(object form)
        {
            var look = await admin.PostAsJsonAsync("/api/people/look", form).Json();
            return (look.Text("moveTo"), look.Text("archiveTo"));
        }

        var offboard = new { flow = "offboard", users = new[] { "jreyes" } };
        var plain = await Job(admin, "Move them", [], Step("move"));

        Assert.Equal((null, null), await Start(offboard));

        await Set(new { leaverOu = $"OU=People,{Lab}" });
        await Set(new { archiveShare = @"\\FS01\Archive$\" });
        Assert.Equal(($"OU=People,{Lab}", @"\\FS01\Archive$"), await Start(offboard));

        Assert.Equal((null, @"\\FS01\Archive$"), await Start(new { job = plain, users = new[] { "jreyes" } }));

        await Set(new { leaverOu = "" });
        await Set(new { archiveShare = "" });
        Assert.Equal((null, null), await Start(offboard));
    }

    [Fact]
    public async Task A_new_date_gets_a_new_reminder()
    {
        await Connect();
        var admin = await App.SignedIn();
        var id = (await Run(admin, Offboarding(InDays(2))))[0].Text("id");
        App.Clock.Advance(Plans.Find(id)!.Day - TimeSpan.FromHours(20) - App.Clock.GetUtcNow().UtcDateTime);
        await Tick();
        Assert.True(Plans.Find(id)!.Stages[0].Reminded);

        admin = await App.SignedIn();
        var same = Plans.Find(id)!;
        var box = App.Services.GetRequiredService<PlanTimes>().ForBox(same.Day);
        await admin.PostAsJsonAsync($"/api/people/plans/{id}", new { when = box }).Ok();
        Assert.True(Plans.Find(id)!.Stages[0].Reminded);

        await admin.PostAsJsonAsync($"/api/people/plans/{id}", new { when = InDays(9) }).Ok();
        Assert.False(Plans.Find(id)!.Stages[0].Reminded);
    }
}
