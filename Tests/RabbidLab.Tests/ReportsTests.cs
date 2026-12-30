using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ReportsTests : AppTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private Reports Reports => App.Services.GetRequiredService<Reports>();

    private ActivityLog Log => App.Services.GetRequiredService<ActivityLog>();

    // An entry from some other time, written into the log as Record would have.
    private void Past(DateTime utc, string by, string area, string title, string result = "ok", string? detail = null) =>
        File.AppendAllText(
            Path.Combine(Data, "activity.jsonl"),
            JsonSerializer.Serialize(new ActivityEntry(utc, by, null, area, "test", title, result, detail), Web) + "\n");

    private static DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local);

    private static DateTime Utc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local);

    [Fact]
    public async Task The_summary_counts_sign_ins_changes_and_problems_by_user_and_by_area_for_the_same_filters_as_the_log()
    {
        var admin = await App.SignedIn();
        Log.Record("jsmith", "10.0.3.9", "sign-in", "signin", "Signed in", "ok");
        Log.Record("jsmith", "10.0.3.9", "sign-in", "signin.failed", "Sign-in failed", "failed");
        Log.Record("jsmith", null, "users", "ad.password", "Set a new password for Priya Raman", "ok");
        Log.Record("lbrooks", null, "links", "link.add", "Added the link Grafana", "ok");
        Log.Record("lbrooks", null, "clients", "client.approve", "Approved DESKTOP-01", "warning");
        Log.Record("lbrooks", null, "settings", "settings.change", "Changed a setting", "ok"); // no kind of its own: Updates and settings
        Past(new DateTime(2026, 1, 10, 12, 0, 0, DateTimeKind.Utc), "lbrooks", "links", "Added the link Proxmox");

        var all = await Summary(admin, "");
        var lbrooks = await Summary(admin, "by=lbrooks");
        var some = await Summary(admin, "by=lbrooks&kind=lab,seats");
        var bad = await Summary(admin, "by=jsmith&problems=true");
        var january = await Summary(
            admin,
            $"since={Uri.EscapeDataString("2026-01-01T00:00:00Z")}&until={Uri.EscapeDataString("2026-01-11T00:00:00Z")}");

        var jsmith = all.Items("users").Single(u => u.Text("name") == "jsmith");
        Assert.Equal(
            (3, 2, 1, 1),
            (jsmith.Number("entries"), jsmith.Number("signIns"), jsmith.Number("changes"), jsmith.Number("problems")));
        Assert.Equal(all.Number("total"), all.Number("signIns") + all.Number("changes"));
        Assert.Equal(
            (4, 0, 4, 1),
            (lbrooks.Number("total"), lbrooks.Number("signIns"), lbrooks.Number("changes"), lbrooks.Number("problems")));

        // By area, most first: two links, then the device and the setting.
        Assert.Equal(["lab", "seats", "admin"], lbrooks.Items("areas").Select(a => a.Text("kind")));
        Assert.Equal("Links and sensors", lbrooks.GetProperty("areas")[0].Text("name"));
        Assert.Equal(3, some.Number("total"));
        Assert.Equal((1, 1), (bad.Number("total"), bad.Number("signIns")));
        Assert.Equal(1, january.Number("total"));

        // the log's filter counts it there too
        Assert.Equal(1, (await admin.GetJson("/api/activity/find?kind=admin&by=lbrooks")).Number("total"));
    }

    [Fact]
    public async Task Only_people_who_can_see_the_activity_log_get_the_summary()
    {
        await App.SignedIn();
        App.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Ok();

        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/activity/summary").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/reports").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.PostAsJsonAsync("/api/reports/activity", new { on = true }).Status());
    }

    [Fact]
    public void A_schedule_runs_on_its_day_and_hour_and_catches_up_only_the_latest_run_it_missed()
    {
        var weekly = new ReportSettings { On = true, Every = "weekly", Day = 1, Hour = 8, Covers = 7, To = ["it"] };
        var sunday = new DateTime(2026, 11, 22, 15, 0, 0);

        Assert.Equal(new DateTime(2026, 11, 16, 8, 0, 0), ReportSchedule.Last(weekly, sunday));
        Assert.Equal(new DateTime(2026, 11, 23, 8, 0, 0), ReportSchedule.Next(weekly, sunday));
        Assert.Equal(new DateTime(2026, 11, 23, 8, 0, 0), ReportSchedule.Last(weekly, new DateTime(2026, 11, 23, 8, 0, 0)));
        Assert.Equal(new DateTime(2026, 11, 16, 8, 0, 0), ReportSchedule.Last(weekly, new DateTime(2026, 11, 23, 7, 59, 0)));
        Assert.Equal(
            (new DateTime(2026, 11, 16), new DateTime(2026, 11, 23)),
            ReportSchedule.Period(weekly, new DateTime(2026, 11, 23, 8, 0, 0)));

        var sundays = new ReportSettings { On = true, Every = "weekly", Day = 7, Hour = 18, To = ["it"] };
        Assert.Equal(new DateTime(2026, 11, 15, 18, 0, 0), ReportSchedule.Last(sundays, sunday));
        Assert.Equal(new DateTime(2026, 11, 22, 18, 0, 0), ReportSchedule.Next(sundays, sunday));

        var daily = new ReportSettings { On = true, Every = "daily", Hour = 6, Covers = 1, To = ["it"] };
        Assert.Equal(new DateTime(2026, 11, 21, 6, 0, 0), ReportSchedule.Last(daily, new DateTime(2026, 11, 22, 5, 0, 0)));
        Assert.Equal(new DateTime(2026, 11, 22, 6, 0, 0), ReportSchedule.Next(daily, new DateTime(2026, 11, 22, 5, 0, 0)));

        var monthly = new ReportSettings { On = true, Every = "monthly", Day = 28, Hour = 23, Covers = 30, To = ["it"] };
        Assert.Equal(new DateTime(2026, 11, 28, 23, 0, 0), ReportSchedule.Last(monthly, new DateTime(2026, 12, 1)));
        Assert.Equal(new DateTime(2026, 12, 28, 23, 0, 0), ReportSchedule.Next(monthly, new DateTime(2026, 12, 1)));
        Assert.Equal(new DateTime(2027, 2, 28, 23, 0, 0), ReportSchedule.Last(monthly, new DateTime(2027, 3, 1)));

        // The server was off from Nov 10 to Nov 25: two Mondays went by, and only the latest goes.
        Assert.Equal(
            new DateTime(2026, 11, 23, 8, 0, 0),
            ReportSchedule.Due(weekly, new DateTime(2026, 11, 25, 10, 0, 0), new DateTime(2026, 11, 9, 8, 0, 5)));
        Assert.Null(ReportSchedule.Due(weekly, new DateTime(2026, 11, 25, 10, 0, 0), new DateTime(2026, 11, 23, 8, 0, 5)));
        Assert.Null(ReportSchedule.Due(new ReportSettings { Every = "weekly", Day = 1, Hour = 8, To = ["it"] }, sunday, null));
        Assert.Null(ReportSchedule.Due(new ReportSettings { On = true, Every = "weekly", Day = 1, Hour = 8 }, sunday, null));

        Assert.Equal("Weekly on Monday at 8:00 AM", ReportSchedule.Words(weekly));
        Assert.Equal("Monthly on the 28th at 11:00 PM", ReportSchedule.Words(monthly));
        Assert.Equal("Daily at 6:00 AM", ReportSchedule.Words(daily));
        Assert.Equal("Nov 16 to Nov 22, 2026", ReportSchedule.PeriodWords(new DateTime(2026, 11, 16), new DateTime(2026, 11, 23)));
        Assert.Equal("Nov 22, 2026", ReportSchedule.PeriodWords(new DateTime(2026, 11, 22), new DateTime(2026, 11, 23)));
        Assert.Equal("Dec 29, 2026 to Jan 4, 2027", ReportSchedule.PeriodWords(new DateTime(2026, 12, 29), new DateTime(2027, 1, 5)));
    }

    [Fact]
    public async Task A_run_missed_while_the_server_was_off_goes_once_it_is_back_by_email_only_and_into_the_activity_log()
    {
        var admin = await App.SignedIn();
        var team = await admin.AddMail("IT team");
        var discord = await admin.AddChannel("Lab chat", "discord", "https://discord.com/api/webhooks/1/abc");
        var hour = Local(App.Clock.GetUtcNow().UtcDateTime).AddHours(1).Hour;
        await admin.PostAsJsonAsync("/api/reports/activity", new
        {
            on = true,
            every = "daily",
            hour,
            covers = 1,
            to = new[] { team, discord },
        }).Ok();

        Assert.Equal([team], Reports.Settings().To); // email only
        Assert.Null(await Reports.Tick(default)); // a run from before it was turned on never goes

        App.Clock.Advance(TimeSpan.FromDays(3));
        var run = ReportSchedule.Last(Reports.Settings(), Local(App.Clock.GetUtcNow().UtcDateTime));
        Past(Utc(run.Date.AddHours(-12)), "jsmith", "users", "Created user Nina Park");
        Past(Utc(run.Date.AddHours(-36)), "jsmith", "users", "Created user Old One");
        var sent = await Reports.Tick(default);
        var again = await Reports.Tick(default);

        Assert.NotNull(sent);
        Assert.Null(again);
        Assert.Equal(("sent", 1, Utc(run.Date.AddDays(-1)), Utc(run.Date)), (sent.Outcome, sent.Entries, sent.From, sent.Until));

        var mail = Assert.Single(App.Mail.Sent);
        Assert.Empty(App.Hooks.Sent);
        Assert.StartsWith("Activity report: ", mail.Subject);

        var csv = Encoding.UTF8.GetString(Assert.Single(mail.Files!).Bytes);
        Assert.Contains("Created user Nina Park", csv);
        Assert.DoesNotContain("Old One", csv);

        var logged = Log.Recent(5).First(e => e.Action == "report.send");
        Assert.Equal(
            ($"{Product.Title} (scheduled report)", "Sent the Activity report to IT team", "ok"),
            (logged.By, logged.Title, logged.Result));
    }

    [Fact]
    public async Task A_report_that_cannot_be_sent_is_a_problem_in_the_log_and_is_tried_three_times()
    {
        var admin = await App.SignedIn();
        var team = await admin.AddMail("IT team");

        // Two hours on, so the next day's run is still over an hour away after the three tries, whatever the time now.
        var hour = Local(App.Clock.GetUtcNow().UtcDateTime).AddHours(2).Hour;
        await admin.PostAsJsonAsync("/api/reports/activity", new { on = true, every = "daily", hour, covers = 1, to = new[] { team } }).Ok();
        App.Mail.Fails = "Could not connect to smtp.contoso.com: Connection refused";
        App.Clock.Advance(TimeSpan.FromDays(1));

        var tries = new List<string?>();
        tries.Add((await Reports.Tick(default))?.Outcome);
        tries.Add((await Reports.Tick(default))?.Outcome); // too soon
        for (var i = 0; i < 3; i++)
        {
            App.Clock.Advance(Server.Reports.Retry + TimeSpan.FromMinutes(1));
            tries.Add((await Reports.Tick(default))?.Outcome);
        }

        Assert.Equal(["failed", null, "failed", "failed", null], tries);

        var problem = Log.Recent(20).First(e => e.Action == "report.send");
        Assert.Equal(
            ("Could not send the Activity report to IT team", "failed", "Could not connect to smtp.contoso.com: Connection refused"),
            (problem.Title, problem.Result, problem.Detail));

        admin = await App.SignedIn(); // signed out while idle, as the clock went on
        Assert.Equal(3, (await admin.GetJson("/api/reports")).Items("sent").Count(r => r.Text("outcome") == "failed"));
    }

    [Fact]
    public void The_email_has_the_summary_by_user_and_by_area_and_the_problems_with_every_entry_in_a_CSV_file()
    {
        var at = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        ActivityEntry[] entries =
        [
            new(at, "jsmith", "10.0.3.9", "sign-in", "signin.failed", "Sign-in failed", "failed", "Wrong password"),
            new(at.AddMinutes(-5), "jsmith", "10.0.3.9", "sign-in", "signin", "Signed in", "ok", null),
            new(at.AddMinutes(-9), "lbrooks", null, "users", "ad.create", "Created user <Nina>", "warning", "Staff/Finance"),
        ];

        var note = ReportMail.Build(entries, "Nov 15 to Nov 21, 2026", TimeZoneInfo.Utc, isTest: false);

        Assert.Equal("Activity report: Nov 15 to Nov 21, 2026", note.Subject);
        Assert.Contains(("Entries", "3"), note.Facts);
        Assert.Contains(("Problems", "2"), note.Facts);
        Assert.Contains("Nov 15 to Nov 21, 2026. 3 entries: 2 sign-ins, 1 change, 2 problems.", note.Html);

        foreach (var part in new[]
        {
            "By user",
            "jsmith",
            "lbrooks",
            "By area",
            "Sign-ins",
            "People and accounts",
            "Warnings and failures",
            "Wrong password",
            "Nov 20, 3:00 PM",
            "Created user &lt;Nina&gt;",
        })
        {
            Assert.Contains(part, note.Html);
        }

        Assert.DoesNotContain("<Nina>", note.Html);

        var file = Assert.Single(note.Files!);
        Assert.Equal(("activity-report-nov-15-to-nov-21-2026.csv", "text/csv"), (file.Name, file.Type));
        Assert.Contains("Created user <Nina>", Encoding.UTF8.GetString(file.Bytes));
        Assert.Contains("Every entry is in the attached CSV file.", note.Html);
        Assert.EndsWith("(test)", ReportMail.Build(entries, "Nov 15 to Nov 21, 2026", TimeZoneInfo.Utc, isTest: true).Subject);
    }

    [Fact]
    public void A_very_big_CSV_file_keeps_the_newest_entries_and_says_so()
    {
        var at = new DateTime(2026, 11, 20, 15, 0, 0, DateTimeKind.Utc);
        var entries = Enumerable.Range(0, 30000)
            .Select(
                i =>
                    new ActivityEntry(
                        at.AddSeconds(-i),
                        "jsmith",
                        null,
                        "links",
                        "link.check",
                        $"Checked link {i}",
                        "ok",
                        new string('x', 120)))
            .ToList();

        var note = ReportMail.Build(entries, "Nov 20, 2026", TimeZoneInfo.Utc, isTest: false);

        var csv = Encoding.UTF8.GetString(note.Files![0].Bytes);
        Assert.True(note.Files[0].Bytes.Length <= ReportMail.MostCsv);
        Assert.Contains("Checked link 0,", csv);
        Assert.DoesNotContain("Checked link 29999,", csv);
        Assert.Contains("The attached CSV file has the newest", note.Html);
    }

    [Fact]
    public async Task Settings_reports_is_off_until_turned_on_takes_only_listed_choices_and_saving_is_logged()
    {
        var admin = await App.SignedIn();
        var team = await admin.AddMail("IT team");
        await admin.AddChannel("Lab chat", "discord", "https://discord.com/api/webhooks/1/abc");

        var first = await admin.GetJson("/api/reports");
        var bad = new[]
        {
            await admin.PostAsJsonAsync("/api/reports/activity", new { on = true, every = "hourly" }),
            await admin.PostAsJsonAsync("/api/reports/activity", new { on = true, every = "monthly", day = 29 }),
            await admin.PostAsJsonAsync("/api/reports/activity", new { on = true, covers = 14 }),
            await admin.PostAsJsonAsync("/api/reports/activity", new { on = true, hour = 24 }),
        };
        var saved = await admin.PostAsJsonAsync("/api/reports/activity", new
        {
            on = true,
            every = "monthly",
            day = 1,
            hour = 7,
            covers = 30,
            to = new[] { team },
        }).Json();

        var activity = first.GetProperty("activity");
        Assert.False(activity.Is("on"));
        Assert.Equal(JsonValueKind.Null, activity.GetProperty("next").ValueKind);
        Assert.Equal(["IT team"], first.Items("emails").Select(e => e.Text("name"))); // email notifications only
        Assert.All(bad, r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));

        var savedActivity = saved.GetProperty("activity");
        Assert.Equal((true, "monthly", 1, 7, 30), (savedActivity.Is("on"), savedActivity.Text("every"), savedActivity.Number("day"), savedActivity.Number("hour"), savedActivity.Number("covers")));
        Assert.Equal("Monthly on the 1st at 7:00 AM", savedActivity.Text("words"));
        Assert.EndsWith("at 7:00 AM", savedActivity.Text("next"));

        var logged = Log.Recent(5).First(e => e.Action == "report.settings");
        Assert.Equal(
            ("Turned on the scheduled Activity report", "Monthly on the 1st at 7:00 AM, the previous 30 days, to IT team"),
            (logged.Title, logged.Detail));
    }

    [Fact]
    public async Task Changing_the_schedule_takes_managing_alerts_and_email_and_seeing_it_takes_the_activity_log()
    {
        var admin = await App.SignedIn();
        var made = await admin.PostAsJsonAsync("/api/roles", new { name = "Auditors", color = "#5FD4A0" }).Json();
        var role = made.Text("id");
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Auditors",
            color = "#5FD4A0",
            permissions = new[] { "activity.view" },
        }).Ok();
        App.Services.GetRequiredService<Accounts>().Add("audit", "audit password", Roles.User);
        await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "audit" }).Ok();
        var auditor = App.Page();
        await auditor.PostAsJsonAsync("/api/signin", new { username = "audit", password = "audit password" }).Ok();

        Assert.Equal(HttpStatusCode.OK, await auditor.GetAsync("/api/reports").Status());
        Assert.Equal(HttpStatusCode.OK, await auditor.GetAsync("/api/activity/summary").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await auditor.PostAsJsonAsync("/api/reports/activity", new { on = true }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await auditor.PostAsJsonAsync("/api/reports/activity/test", new { }).Status());
        Assert.False(Reports.Settings().On);
    }

    [Fact]
    public async Task A_test_report_goes_now_with_todays_entries_and_a_sent_one_can_go_again()
    {
        var admin = await App.SignedIn();
        var team = await admin.AddMail("IT team");
        Log.Record("jsmith", null, "users", "ad.create", "Created user Nina Park", "ok");

        var none = await admin.PostAsJsonAsync("/api/reports/activity/test", new { to = Array.Empty<string>(), covers = 7 });
        var test = await admin.PostAsJsonAsync("/api/reports/activity/test", new { to = new[] { team }, covers = 7 }).Json();
        var id = test.GetProperty("sent").Text("id");
        var again = await admin.PostAsJsonAsync($"/api/reports/sent/{id}/again", new { });

        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(2, App.Mail.Sent.Count);
        Assert.EndsWith("(test)", App.Mail.Sent[0].Subject);
        Assert.Contains("Created user Nina Park", Encoding.UTF8.GetString(App.Mail.Sent[0].Files![0].Bytes));
        Assert.Equal(["me@example.com"], App.Mail.With[0].To);
        Assert.Contains(Log.Recent(10), e => e.Title == "Sent a test Activity report to IT team" && e.By == "admin");

        var sent = (await admin.GetJson("/api/reports")).GetProperty("sent");
        Assert.Equal(2, sent.GetArrayLength());
        Assert.All(sent.EnumerateArray(), r => Assert.Equal(("test", "sent"), (r.Text("type"), r.Text("outcome"))));
        Assert.Equal(sent[1].Number("entries") + 1, sent[0].Number("entries")); // newest first, with the first one's own entry
        Assert.False(Reports.Settings().On); // a test never turns the schedule on
    }

    private static async Task<JsonElement> Summary(HttpClient client, string query) =>
        await client.GetJson($"/api/activity/summary?{query}");
}
