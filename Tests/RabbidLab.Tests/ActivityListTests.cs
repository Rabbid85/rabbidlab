using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the Activity page: jobs, the log, and what computers and sensors did by themselves</summary>
public sealed class ActivityListTests : AppTests
{
    private static readonly object[] Refresh = [new { kind = "gpupdate" }];

    private JobRunner Engine => App.Services.GetRequiredService<JobRunner>();

    private ActivityLog Log => App.Services.GetRequiredService<ActivityLog>();

    private static async Task<JsonElement> Get(HttpClient page, string query = "") => await page.GetJson($"/api/activity/list?{query}");

    private static async Task<List<JsonElement>> Rows(HttpClient page) => (await Get(page)).Items("rows");

    private static string? Maybe(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static string Line(JsonElement row) =>
        string.Join(" | ", new[] { "name", "state", "category", "type", "target", "by", "detail" }.Select(name => Maybe(row, name) ?? "-"));

    private static JsonElement Named(IEnumerable<JsonElement> rows, string name) => rows.Single(row => row.Text("name") == name);

    [Fact]
    public async Task What_people_do_says_what_it_was_about_and_what_kind_of_thing_that_is()
    {
        var admin = await App.Admin();
        var (id, _) = await App.Join("SHOP-PC");
        await admin.Approve(id);
        await admin.PostAsJsonAsync("/api/links", new { name = "Grafana", url = "https://grafana.example.com", who = "all" }).Ok();
        await admin.AddRole("Help desk");
        Log.Record("jsmith", "192.0.2.77", "sign-in", "signin.failed", "Sign-in failed", "failed", "Wrong password.");
        Log.Record("sam", null, "users", "note.add", "Added a note on kim", target: "kim", result: "ok");

        var rows = await Rows(admin);

        Assert.Equal("Approved SHOP-PC | done | Devices | Approval | SHOP-PC | admin | -", Line(Named(rows, "Approved SHOP-PC")));
        Assert.Equal("Added Grafana to Links | done | Links | Link | Grafana | admin | -", Line(Named(rows, "Added Grafana to Links")));
        Assert.Equal("Role", rows.First(row => Maybe(row, "target") == "Help desk").Text("type"));
        Assert.Equal(
            "Sign-in failed | failed | Sign-ins | Failed sign-in | jsmith | jsmith | Wrong password, from 192.0.2.77",
            Line(Named(rows, "Sign-in failed")));
        Assert.Equal("Added a note on kim | done | Active Directory | Note | kim | sam | -", Line(Named(rows, "Added a note on kim")));
        Assert.Equal(rows.Select(row => row.GetProperty("at").GetDateTime()).OrderDescending(), rows.Select(row => row.GetProperty("at").GetDateTime()));
    }

    [Fact]
    public async Task A_private_link_keeps_its_name_out_of_the_list()
    {
        var admin = await App.Admin();
        await admin.PostAsJsonAsync("/api/links", new { name = "My own bank", url = "https://bank.example.com", who = "me" }).Ok();

        var list = (await Get(admin)).ToString();

        Assert.Contains("Added a link of their own to Links", list);
        Assert.DoesNotContain("My own bank", list);
    }

    [Fact]
    public async Task What_a_computer_and_a_sensor_do_by_themselves_is_in_the_list()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join("SHOP-PC");
        await admin.Approve(id);
        await client.PostAsJsonAsync("/api/clients/session", new { what = "in", user = @"CONTOSO\maya" }).Ok();
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.5", name = "NAS-01" }).Ok();
        var sensors = App.Services.GetRequiredService<Sensors>();
        await sensors.Tick(CancellationToken.None);
        App.Probe.Finds[sensors.All().Single().Target] = new Probe(false, Note: "No reply");
        for (var i = 0; i < 4; i++)
        {
            App.Clock.Advance(TimeSpan.FromMinutes(5));
            await sensors.Tick(CancellationToken.None);
        }

        var checkIn = new { computer = "SHOP-PC", os = "Windows 11 Pro", version = "1.1.451" };
        await client.PostAsJsonAsync("/api/clients/checkin", checkIn).Ok();
        admin = await App.SignedIn();
        var rows = await Rows(admin);

        Assert.Equal(@"Signed in | done | Sign-ins | Windows sign-in | SHOP-PC | CONTOSO\maya | -", Line(rows.Single(row => row.Text("type") == "Windows sign-in")));
        Assert.StartsWith("Went offline | offline | Devices | Connection | SHOP-PC | Automatic | ", Line(Named(rows, "Went offline")));
        Assert.Equal("online", Named(rows, "Back online").Text("state"));
        Assert.StartsWith("NAS-01 is down | down | Sensors | Sensor | NAS-01 | Automatic | ", Line(Named(rows, "NAS-01 is down")));
    }

    [Fact]
    public async Task Computers_events_are_there_after_a_restart_and_gone_with_the_computer()
    {
        var admin = await App.Admin();
        var (id, _) = await App.Join("SHOP-PC");
        App.Services.GetRequiredService<DeviceActivity>().Note(id, DeviceActivity.Link, DeviceActivity.WentOffline, "It stopped checking in.");
        Restart();
        admin = await App.SignedIn();
        var after = await Rows(admin);

        await admin.PostAsync($"/api/clients/{id}/remove", null).Ok();
        var removed = await Rows(admin);

        Assert.Equal("SHOP-PC", Named(after, "Went offline").Text("target"));
        Assert.DoesNotContain(removed, row => row.Text("name") == "Went offline");
    }

    [Fact]
    public async Task A_run_is_listed_once_and_a_job_that_waits_or_is_due_is_open()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("SHOP-PC");
        await admin.PostAsJsonAsync("/api/jobs", new { name = "Refresh policy", steps = Refresh, all = true, when = "hand", run = true }).Ok();
        await admin.PostAsJsonAsync("/api/jobs", new { name = "Every night", steps = Refresh, all = true, when = "day", at = "02:00" }).Ok();

        var before = await Get(admin);
        await pc.ReportJob(Assert.Single(await pc.TakeJobs())).Ok();
        Engine.Tick();
        var after = await Get(admin);

        Assert.Equal(["queued", "scheduled"], before.Items("open").Select(job => job.Text("state")).Order());
        Assert.Empty(before.Items("finished"));
        Assert.Equal(("Refresh policy", "done"), (after.Items("finished").Single().Text("name"), after.Items("finished").Single().Text("state")));
        Assert.DoesNotContain(after.Items("rows"), row => row.Text("name").StartsWith("Ran the job", StringComparison.Ordinal));
        Assert.Contains(after.Items("rows"), row => row.Text("name") == "Added the job Refresh policy" && row.Text("target") == "Refresh policy");
    }

    [Fact]
    public async Task Only_what_is_new_is_sent_again()
    {
        var admin = await App.Admin();
        var first = await Get(admin);
        var same = await Get(admin, $"known={first.Text("stamp")}");
        Log.Record("sam", null, "links", "link.delete", "Deleted Plex from Links", "ok");
        var later = await Get(admin, $"known={first.Text("stamp")}");

        Assert.Equal(first.Text("stamp"), same.Text("stamp"));
        Assert.Equal(JsonValueKind.Null, same.GetProperty("rows").ValueKind);
        Assert.Equal(JsonValueKind.Null, same.GetProperty("finished").ValueKind);
        Assert.Contains(later.Items("rows"), row => row.Text("name") == "Deleted Plex from Links");
    }

    [Fact]
    public async Task A_range_leaves_out_what_is_older_and_a_full_list_says_how_many_did_not_fit()
    {
        var admin = await App.Admin();
        for (var i = 0; i < ActivityList.Most + 20; i++)
        {
            Log.Record("jsmith", null, "clients", "client.approve", $"Approved DESKTOP-{i:0000}", "ok", target: $"DESKTOP-{i:0000}");
        }

        var newest = await Get(admin);
        var all = await Get(admin, "all=true");
        var tomorrow = await Get(admin, $"since={Uri.EscapeDataString(DateTime.UtcNow.AddDays(1).ToString("o"))}");

        Assert.Equal(ActivityList.Most, newest.Items("rows").Count);
        Assert.Equal(all.Items("rows").Count - ActivityList.Most, newest.Number("older"));
        Assert.Equal($"Approved DESKTOP-{ActivityList.Most + 19:0000}", newest.Items("rows")[0].Text("name"));
        Assert.Empty(tomorrow.Items("rows"));
    }

    [Fact]
    public async Task Everyone_only_gets_what_their_roles_show_them()
    {
        var admin = await App.Admin();
        var (id, pc) = await App.Join("SHOP-PC");
        App.Services.GetRequiredService<DeviceActivity>().Note(id, DeviceActivity.Link, DeviceActivity.WentOffline);
        await admin.PostAsJsonAsync("/api/jobs", new { name = "Refresh policy", steps = Refresh, all = true, when = "hand", run = true }).Ok();
        await pc.ReportJob(Assert.Single(await pc.TakeJobs())).Ok();
        Engine.Tick();

        var nobody = await admin.AddPersonWith("kim", "overview.view");
        var auditor = await admin.AddPersonWith("pat", "activity.view");
        var tech = await admin.AddPersonWith("lee", "jobs.view");
        var audited = await Get(auditor);
        var teched = await Get(tech);

        Assert.Equal(HttpStatusCode.Forbidden, await nobody.GetAsync("/api/activity/list").Status());
        Assert.Empty(audited.Items("finished"));
        Assert.DoesNotContain(audited.Items("rows"), row => row.Text("name") == "Went offline");
        Assert.Contains(audited.Items("rows"), row => row.Text("name").StartsWith("Ran the job Refresh policy", StringComparison.Ordinal));
        Assert.Single(teched.Items("finished"));
        Assert.Empty(teched.Items("rows"));
    }

    [Theory]
    [InlineData("clients", "client.unblock.local", "Devices", "Network block")]
    [InlineData("clients", "setup.save", "Imaging", "Setup")]
    [InlineData("sign-in", "setup.local", "Settings", "Setup")]
    [InlineData("users", "gpo.wmi", "Group Policy", "GPO")]
    [InlineData("users", "gpo.wmifilter", "Group Policy", "WMI filter")]
    [InlineData("users", "ad.job.save", "Jobs", "Job")]
    [InlineData("bots", "bots.rules", "Bots", "Bot")]
    [InlineData("apps", "apps.connect", "Connected apps", "Connected app")]
    [InlineData("admin", "something.new", "Settings", "Settings")]
    public void The_longest_start_that_fits_an_action_decides_its_kind(string area, string action, string category, string type) =>
        Assert.Equal(new ActivityKind(category, type), ActivityKinds.Of(area, action));

    // every action in the code is in one of the menu's groups, and says more than that
    [Fact]
    public void No_action_in_the_code_falls_through_to_settings()
    {
        var known = Directory.GetFiles(Repo.Server, "*.cs")
            .SelectMany(file => System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(file),
                "\"(clients|users|links|sensors|network|bots|apps|cloud)\",\\s*\"([a-z]+\\.[a-z0-9.-]+)\""))
            .Select(match => (Area: match.Groups[1].Value, Action: match.Groups[2].Value))
            .Distinct()
            .ToList();

        Assert.True(known.Count > 100);
        Assert.DoesNotContain(known, entry => ActivityKinds.Of(entry.Area, entry.Action) == new ActivityKind("Settings", "Settings"));
    }
}
