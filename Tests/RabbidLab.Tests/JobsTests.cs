using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Automation, Jobs: when a job runs, how a run reaches its computers and ends, trying again, a run still going, and who may make one.</summary>
public sealed class JobsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-jobs-" + Guid.NewGuid().ToString("N"));
    private TestApp app;

    public JobsTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
    }

    public void Dispose()
    {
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

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        return admin;
    }

    private async Task<(string Id, HttpClient Client)> Computer(string computer, string os = "Windows 11 Pro")
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.540" }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{j.GetProperty("id").GetString()}:{j.GetProperty("secret").GetString()}");
        return (j.GetProperty("id").GetString()!, client);
    }

    private static async Task<List<JsonElement>> Take(HttpClient client) =>
        [.. (await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray()];

    private static Task<HttpResponseMessage> Report(HttpClient client, JsonElement taken, int exit) =>
        client.PostAsJsonAsync("/api/clients/jobs/done", new
        {
            id = taken.GetProperty("id").GetString(), steps = taken.GetProperty("steps").EnumerateArray().Select(_ => new { exit, output = exit == 0 ? "Done." : "It failed.", seconds = 1 }),
        });

    private static async Task<JsonElement> Listed(HttpClient page, string id) =>
        (await page.GetFromJsonAsync<JsonElement>("/api/jobs")).GetProperty("jobs").EnumerateArray().Single(j => j.GetProperty("id").GetString() == id);

    private static async Task<List<JsonElement>> Runs(HttpClient page, string id) => [.. (await page.GetFromJsonAsync<JsonElement>($"/api/jobs/{id}/runs")).EnumerateArray()];

    private static async Task<string> Saved(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    private JobRunner Engine => app.Services.GetRequiredService<JobRunner>();

    /// <summary>Moves the clock on with the page open, so its session stays alive: a session ends 5 minutes after its page was last heard from.</summary>
    private async Task Later(HttpClient page, int minutes)
    {
        for (; minutes > 0; minutes -= 2)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(Math.Min(2, minutes)));
            (await page.GetAsync("/api/confirm")).EnsureSuccessStatusCode();
        }
    }

    private static Job Plan(string when, string at = "02:00", int day = 0, string monthDay = "1", string? date = null) => new() { When = when, At = at, Day = day, MonthDay = monthDay, Date = date };

    [Fact]
    public void A_job_runs_next_at_the_time_its_schedule_gives()
    {
        var wed = new DateTime(2026, 12, 16, 10, 7, 0); // a Wednesday
        Assert.Equal(new DateTime(2026, 12, 16, 10, 10, 0), JobSchedule.Next(Plan(JobSchedule.Every5), wed));
        Assert.Equal(new DateTime(2026, 12, 16, 10, 15, 0), JobSchedule.Next(Plan(JobSchedule.Every15), wed));
        Assert.Equal(new DateTime(2026, 12, 16, 11, 0, 0), JobSchedule.Next(Plan(JobSchedule.Hourly), wed));
        Assert.Equal(new DateTime(2026, 12, 16, 10, 15, 0), JobSchedule.Next(Plan(JobSchedule.Every5), new DateTime(2026, 12, 16, 10, 10, 0))); // strictly after
        Assert.Equal(new DateTime(2026, 12, 17, 2, 0, 0), JobSchedule.Next(Plan(JobSchedule.Daily), wed));
        Assert.Equal(new DateTime(2026, 12, 16, 22, 0, 0), JobSchedule.Next(Plan(JobSchedule.Daily, "22:00"), wed));
        Assert.Equal(new DateTime(2026, 12, 21, 2, 0, 0), JobSchedule.Next(Plan(JobSchedule.Weekdays), new DateTime(2026, 12, 18, 9, 0, 0))); // Friday morning: Monday
        Assert.Equal(new DateTime(2026, 12, 20, 3, 0, 0), JobSchedule.Next(Plan(JobSchedule.Weekly, "03:00", day: 0), wed)); // Sunday
        Assert.Equal(new DateTime(2026, 12, 31, 2, 0, 0), JobSchedule.Next(Plan(JobSchedule.Monthly, monthDay: "last"), wed));
        Assert.Equal(new DateTime(2027, 1, 12, 22, 0, 0), JobSchedule.Next(Plan(JobSchedule.Monthly, "22:00", monthDay: "2tue"), wed)); // Patch Tuesday
        Assert.Equal(new DateTime(2027, 1, 15, 2, 0, 0), JobSchedule.Next(Plan(JobSchedule.Monthly, monthDay: "15"), new DateTime(2026, 12, 15, 3, 0, 0)));
        Assert.Equal(new DateTime(2026, 12, 20, 21, 0, 0), JobSchedule.Next(Plan(JobSchedule.Once, "21:00", date: "2026-12-20"), wed));
        var ran = Plan(JobSchedule.Once, "21:00", date: "2026-12-20");
        ran.Runs = 1;
        Assert.Null(JobSchedule.Next(ran, wed));
        Assert.Null(JobSchedule.Next(Plan(JobSchedule.Now), wed));

        // It stops after a day, or a number of runs.
        var until = Plan(JobSchedule.Daily);
        (until.Ends, until.Until) = (JobSchedule.OnDate, "2026-12-17");
        Assert.Equal(new DateTime(2026, 12, 17, 2, 0, 0), JobSchedule.Next(until, wed));
        Assert.Null(JobSchedule.Next(until, new DateTime(2026, 12, 17, 3, 0, 0)));
        var times = Plan(JobSchedule.Hourly);
        (times.Ends, times.Times, times.Runs) = (JobSchedule.AfterRuns, 3, 3);
        Assert.Null(JobSchedule.Next(times, wed));

        // A time slept through by more than a few minutes isn't made up for.
        Assert.Equal(new DateTime(2026, 12, 17, 2, 0, 0), JobSchedule.Due(Plan(JobSchedule.Daily), new DateTime(2026, 12, 17, 2, 4, 0)));
        Assert.Null(JobSchedule.Due(Plan(JobSchedule.Daily), new DateTime(2026, 12, 17, 2, 6, 0)));
    }

    [Fact]
    public async Task Save_and_run_sends_its_steps_to_the_computers_in_its_group_as_one_Devices_job_and_the_run_ends_when_they_report()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("SHOP-PC");
        var (_, server) = await Computer("FS01", "Windows Server 2022 Standard");
        var r = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Patch the workstations", steps = new object[] { new { kind = "updates" }, new { kind = "restart", pick = "pending" } },
            groups = new[] { DeviceGroups.Workstations }, when = "hand", run = true,
        });
        var id = await Saved(r);

        Assert.Empty(await Take(server));
        var taken = Assert.Single(await Take(pc));
        var steps = taken.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(2, steps.Count);
        Assert.Contains("Microsoft.Update.Session", steps[0].GetProperty("text").GetString());
        Assert.Contains("RebootRequired", steps[1].GetProperty("text").GetString());
        var going = await Listed(admin, id);
        Assert.Equal("running", going.GetProperty("going").GetProperty("state").GetString());

        (await Report(pc, taken, 0)).EnsureSuccessStatusCode();
        Engine.Tick();

        var job = await Listed(admin, id);
        Assert.Equal(JsonValueKind.Null, job.GetProperty("going").ValueKind);
        Assert.Equal("done", job.GetProperty("last").GetProperty("state").GetString());
        Assert.Equal(1, job.GetProperty("last").GetProperty("done").GetInt32());
        Assert.Equal(1, job.GetProperty("computers").GetInt32());
        var run = Assert.Single(await Runs(admin, id));
        Assert.All(run.GetProperty("steps").EnumerateArray(), s => Assert.Equal("done", s.GetProperty("state").GetString()));

        // Devices keeps it with what was run by hand, under the job's name.
        var history = Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/devices/jobs")).EnumerateArray());
        Assert.Equal("job", history.GetProperty("kind").GetString());
        Assert.Equal("Patch the workstations", history.GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_software_group_step_sends_its_packages_in_the_group_order_after_the_steps_before_it()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("HELP-PC");
        var group = await Saved(await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Help desk software", apps = new[] { "builtin-putty", "builtin-7zip" } }));

        // A group that does not exist can't be a step.
        var none = await admin.PostAsJsonAsync("/api/jobs", new { name = "Install nothing", steps = new object[] { new { kind = "swgroup", pick = "no-such-group" } }, groups = new[] { DeviceGroups.Workstations }, when = "now" });
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Contains("software group", (await Json(none)).GetProperty("error").GetString());

        // Install software, as Software's install page makes it: a package, then the group, as one Devices job.
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Install Google Chrome and Help desk software", steps = new object[] { new { kind = "install", pick = "builtin-chrome" }, new { kind = "swgroup", pick = group } },
            groups = new[] { DeviceGroups.Workstations }, when = "now",
        }));
        var taken = Assert.Single(await Take(pc));
        var scripts = taken.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("text").GetString()!).ToList();
        Assert.Equal(3, scripts.Count);
        Assert.Contains("Google.Chrome", scripts[0]);
        Assert.Contains("PuTTY.PuTTY", scripts[1]);
        Assert.Contains("7zip.7zip", scripts[2]);
        var job = await Listed(admin, id);
        Assert.Equal("Install Help desk software (2 packages)", job.GetProperty("steps")[1].GetProperty("title").GetString());

        (await Report(pc, taken, 0)).EnsureSuccessStatusCode();
        Engine.Tick();
        Assert.Equal("done", (await Listed(admin, id)).GetProperty("last").GetProperty("state").GetString());

        // A group whose packages were all deleted stops the run, and says why.
        var obs = await Saved(await admin.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }));
        var streaming = await Saved(await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Streaming", apps = new[] { obs } }));
        var emptied = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Install Streaming", steps = new object[] { new { kind = "swgroup", pick = streaming } }, groups = new[] { DeviceGroups.Workstations }, when = "hand" }));
        (await admin.PostAsync($"/api/devices/apps/{obs}/delete", null)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/jobs/{emptied}/run", new { })).EnsureSuccessStatusCode();
        var step = (await Runs(admin, emptied))[0].GetProperty("steps")[0];
        Assert.Equal("failed", step.GetProperty("state").GetString());
        Assert.Equal("The software group Streaming has no packages left, so the job did not run it.", step.GetProperty("note").GetString());
    }

    [Fact]
    public async Task A_daily_job_runs_once_at_its_time_and_counts_towards_its_end()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("SHOP-PC");
        var at = app.Clock.GetLocalNow().AddMinutes(2);
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Refresh policy", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "day", at = at.ToString("HH:mm"), ends = "count", times = 1,
        }));

        Engine.Tick();
        Assert.Empty(await Take(pc));
        app.Clock.Advance(TimeSpan.FromMinutes(2));
        Engine.Tick();
        Engine.Tick();

        Assert.Single(await Take(pc));
        var job = await Listed(admin, id);
        Assert.Equal(1, job.GetProperty("runs").GetInt32());
        Assert.Equal(JsonValueKind.Null, job.GetProperty("next").ValueKind); // it ran its one time
    }

    [Fact]
    public async Task A_failed_run_is_tried_again_later_on_the_computers_it_failed_on_and_then_sends_its_alert()
    {
        var admin = await Admin();
        var (_, good) = await Computer("SHOP-1");
        var (bad, broken) = await Computer("SHOP-2");
        var at = app.Clock.GetLocalNow().AddHours(12).ToString("HH:mm"); // its daily run must not come due in this test
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Clear temp", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "day", at, retry = 1, run = true }));

        (await Report(good, Assert.Single(await Take(good)), 0)).EnsureSuccessStatusCode();
        (await Report(broken, Assert.Single(await Take(broken)), 1)).EnsureSuccessStatusCode();
        Engine.Tick();
        var first = await Listed(admin, id);
        Assert.Equal("failed", first.GetProperty("last").GetProperty("state").GetString());
        Assert.Contains("SHOP-2", first.GetProperty("last").GetProperty("problem").GetString());
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("last").GetProperty("again").ValueKind);

        await Later(admin, (int) JobRunner.RetryAfter.TotalMinutes);
        Engine.Tick();
        Assert.Empty(await Take(good));
        var again = Assert.Single(await Take(broken));
        (await Report(broken, again, 1)).EnsureSuccessStatusCode();
        Engine.Tick();

        var runs = await Runs(admin, id);
        Assert.Equal(2, runs.Count);
        Assert.Equal("Try again", runs[0].GetProperty("brief").GetProperty("by").GetString());
        Assert.Equal(1, runs[0].GetProperty("brief").GetProperty("of").GetInt32());
        Assert.Contains(bad.Length > 0 ? "SHOP-2" : "", runs[0].GetProperty("brief").GetProperty("problem").GetString());
        var log = (await admin.GetFromJsonAsync<JsonElement>("/api/activity?count=50")).ToString();
        Assert.Contains("The job Clear temp failed and tries again in 5 minutes", log);
        Assert.Contains("job.failed", log);
    }

    [Fact]
    public async Task A_run_still_going_when_the_next_is_due_makes_that_one_skip()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("PRN01", "Windows Server 2022 Standard");
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Watch the spooler", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "m5" }));

        Engine.Tick();
        Assert.Single(await Take(pc)); // it is running there now
        await Later(admin, 5);
        Engine.Tick();

        var runs = await Runs(admin, id);
        Assert.Equal(2, runs.Count);
        Assert.Equal("skipped", runs[0].GetProperty("brief").GetProperty("state").GetString());
        Assert.Equal("running", runs[1].GetProperty("brief").GetProperty("state").GetString());
        Assert.Empty(await Take(pc));
    }

    [Fact]
    public async Task A_job_can_only_do_what_the_person_saving_it_may_do_by_hand()
    {
        var admin = await Admin();
        app.Services.GetRequiredService<Accounts>().Add("pat", "pat password", Roles.User);
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Schedulers", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Schedulers", color = "#5FD4A0", tier = 2, permissions = new[] { Permissions.JobsView, Permissions.JobsManage, Permissions.SeatsView, Permissions.SeatsActions },
            levels = new Dictionary<string, int> { [DeviceGroups.Workstations] = DeviceGroups.Run, [DeviceGroups.Servers] = DeviceGroups.View },
        })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "pat" })).EnsureSuccessStatusCode();
        var pat = app.Page();
        (await pat.PostAsJsonAsync("/api/signin", new { username = "pat", password = "pat password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(pat, "pat password");

        var script = (await Json(await admin.PostAsJsonAsync("/api/devices/scripts", new { name = "Flush DNS", language = "cmd", text = "ipconfig /flushdns", minutes = 5 }))).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.Forbidden, (await pat.PostAsJsonAsync("/api/jobs", new { name = "Flush", steps = new object[] { new { kind = "script", pick = script } }, groups = new[] { DeviceGroups.Workstations }, when = "day", at = "02:00" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pat.PostAsJsonAsync("/api/jobs", new { name = "Restart all", steps = new object[] { new { kind = "restart", pick = "always" } }, all = true, when = "day", at = "02:00" })).StatusCode);
        await Saved(await pat.PostAsJsonAsync("/api/jobs", new { name = "Restart the workstations", steps = new object[] { new { kind = "restart", pick = "always" } }, groups = new[] { DeviceGroups.Workstations }, when = "day", at = "02:00" }));

        // One an administrator made for every computer is listed for them, and not theirs to change.
        var all = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Everyone", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "day", at = "02:00" }));
        Assert.False((await Listed(pat, all)).GetProperty("canChange").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await pat.PostAsync($"/api/jobs/{all}/run", null)).StatusCode);
    }

    [Fact]
    public async Task A_job_runs_on_any_mix_of_groups_and_computers_each_computer_once()
    {
        var admin = await Admin();
        var (shop, onShop) = await Computer("SHOP-PC");
        var (_, onHelp) = await Computer("HELP-PC");
        var (kiosk, onKiosk) = await Computer("KIOSK-01");
        var (files, onFiles) = await Computer("FS01", "Windows Server 2022 Standard");
        var kiosks = await Saved(await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Kiosk PCs" }));
        (await admin.PostAsJsonAsync("/api/clients/group", new { clients = new[] { kiosk }, group = kiosks, reason = "" })).EnsureSuccessStatusCode();

        // FS01 is in it twice: in Servers, and by itself.
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Refresh policy", steps = new object[] { new { kind = "gpupdate" } }, groups = new[] { DeviceGroups.Servers, kiosks }, clients = new[] { shop, files }, when = "hand", run = true,
        }));
        foreach (var pc in new[] { onShop, onKiosk, onFiles })
        {
            Assert.Single(await Take(pc));
        }
        Assert.Empty(await Take(onHelp));
        var job = await Listed(admin, id);
        Assert.Equal(("Servers, Kiosk PCs and SHOP-PC", 3, false), (job.GetProperty("where").GetString(), job.GetProperty("computers").GetInt32(), job.GetProperty("all").GetBoolean()));

        // A server that joins later is included, and a group that is deleted takes its computers out of the job, never the rest of Devices into it.
        await Computer("FS02", "Windows Server 2022 Standard");
        Assert.Equal(4, (await Listed(admin, id)).GetProperty("computers").GetInt32());
        (await admin.PostAsJsonAsync("/api/clients/group", new { clients = new[] { kiosk }, group = (string?) null, reason = "" })).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/devices/groups/{kiosks}/delete", null)).EnsureSuccessStatusCode();
        job = await Listed(admin, id);
        Assert.Equal(("Servers and SHOP-PC", 3, 1), (job.GetProperty("where").GetString(), job.GetProperty("computers").GetInt32(), job.GetProperty("groups").GetArrayLength()));
    }

    [Fact]
    public async Task A_job_runs_on_every_computer_only_when_that_is_asked_for()
    {
        var admin = await Admin();
        await Computer("SHOP-PC");
        var steps = new object[] { new { kind = "gpupdate" } };
        async Task<string> Problem(object job) => (await Json(await admin.PostAsJsonAsync("/api/jobs", job))).GetProperty("error").GetString()!;

        Assert.Equal("Add at least one computer or group.", await Problem(new { name = "Nothing", steps, when = "day", at = "02:00" }));
        Assert.Equal("Add at least one computer or group.", await Problem(new { name = "Empty", steps, groups = Array.Empty<string>(), clients = Array.Empty<string>(), when = "day", at = "02:00" }));
        Assert.Equal("Add at least one computer or group.", await Problem(new { name = "Gone", steps, clients = new[] { "gone" }, when = "day", at = "02:00" }));
        Assert.Equal("One of the groups no longer exists. Remove it from the job.", await Problem(new { name = "No group", steps, groups = new[] { "gone", DeviceGroups.Servers }, when = "hand" }));
        // One with no schedule can have none, for a workflow to run it. It does not run by itself.
        var none = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "For workflows", steps, when = "hand" }));
        Assert.Equal("No computers", (await Listed(admin, none)).GetProperty("where").GetString());
        Assert.StartsWith("This job has no computers of its own.", (await Json(await admin.PostAsync($"/api/jobs/{none}/run", null))).GetProperty("error").GetString());
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "All", steps, all = true, when = "hand" }));
        var job = await Listed(admin, id);
        Assert.Equal(("All computers", 1, true), (job.GetProperty("where").GetString(), job.GetProperty("computers").GetInt32(), job.GetProperty("all").GetBoolean()));
    }

    [Fact]
    public async Task Someone_adds_only_groups_and_computers_where_their_roles_can_run_the_steps()
    {
        var admin = await Admin();
        var (shop, _) = await Computer("SHOP-PC");
        var (files, _) = await Computer("FS01", "Windows Server 2022 Standard");
        app.Services.GetRequiredService<Accounts>().Add("pat", "pat password", Roles.User);
        var role = await Saved(await admin.PostAsJsonAsync("/api/roles", new { name = "Schedulers", color = "#5FD4A0" }));
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Schedulers", color = "#5FD4A0", tier = 2, permissions = new[] { Permissions.JobsView, Permissions.JobsManage, Permissions.SeatsView, Permissions.SeatsActions },
            levels = new Dictionary<string, int> { [DeviceGroups.Workstations] = DeviceGroups.Run, [DeviceGroups.Servers] = DeviceGroups.View },
        })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "pat" })).EnsureSuccessStatusCode();
        var pat = app.Page();
        (await pat.PostAsJsonAsync("/api/signin", new { username = "pat", password = "pat password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(pat, "pat password");
        Task<HttpResponseMessage> Save(string[] groups, params string[] clients) =>
            pat.PostAsJsonAsync("/api/jobs", new { name = "Restart", steps = new object[] { new { kind = "restart", pick = "always" } }, groups, clients, when = "day", at = "02:00" });

        foreach (var (groups, clients, says) in new[] { (new[] { DeviceGroups.Workstations, DeviceGroups.Servers }, Array.Empty<string>(), "every computer in Servers"), ([DeviceGroups.Workstations], [files], "every computer you added") })
        {
            var refused = await Save(groups, clients);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Contains(says, (await Json(refused)).GetProperty("error").GetString());
        }
        await Saved(await Save([DeviceGroups.Workstations], shop));
    }

    [Fact]
    public async Task A_job_from_when_it_had_one_group_keeps_it()
    {
        var admin = await Admin();
        var (shop, _) = await Computer("SHOP-PC");
        await Computer("FS01", "Windows Server 2022 Standard");
        foreach (var name in new[] { "Grouped", "Picked", "Everyone" })
        {
            await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name, steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "hand" }));
        }
        app.Dispose();
        var path = Path.Combine(data, "jobs.json");
        var f = JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var (name, group, clients) in new[] { ("Grouped", DeviceGroups.Servers, (string[]?) null), ("Picked", null, [shop]), ("Everyone", null, null) })
        {
            var job = f["jobs"]!.AsArray().Single(j => j!["name"]!.GetValue<string>() == name)!.AsObject();
            job.Remove("groups");
            (job["group"], job["clients"]) = (group, clients is null ? null : new JsonArray([.. clients.Select(c => (JsonNode) c)]));
        }
        File.WriteAllText(path, f.ToJsonString());

        app = new TestApp(data);
        admin = await app.SignedIn();
        var jobs = (await admin.GetFromJsonAsync<JsonElement>("/api/jobs")).GetProperty("jobs").EnumerateArray().ToDictionary(j => j.GetProperty("name").GetString()!, j => (j.GetProperty("where").GetString(), j.GetProperty("computers").GetInt32()));
        Assert.Equal((("Servers", 1), ("SHOP-PC", 1), ("All computers", 2)), (jobs["Grouped"], jobs["Picked"], jobs["Everyone"]));
        // The list of computers is written too, empty: an older version takes that as none, not as every computer.
        var kept = JsonNode.Parse(File.ReadAllText(path))!["jobs"]!.AsArray().Single(j => j!["name"]!.GetValue<string>() == "Grouped")!;
        Assert.Equal((DeviceGroups.Servers, 0, null), (kept["groups"]![0]!.GetValue<string>(), kept["clients"]!.AsArray().Count, kept["group"]));
    }

    // A Scan the network step with these ranges, listed under a site.
    private static object ScanOf(string site, params string[] cidrs) => new { kind = "scan", scan = new { targets = cidrs.Select(c => new { cidr = c, name = c, site }).ToArray() } };

    [Fact]
    public async Task A_scan_step_needs_its_ranges_and_runs_on_this_server()
    {
        var admin = await Admin();
        var none = await admin.PostAsJsonAsync("/api/jobs", new { name = "Scan", steps = new object[] { new { kind = "scan" } }, when = "hour" });
        Assert.Equal("Choose the ranges each Scan the network step scans.", (await Json(none)).GetProperty("error").GetString());

        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Scan HQ", steps = new[] { ScanOf("HQ-ATL", "10.10.1.9/24") }, when = "hour", on = false }));
        var job = await Listed(admin, id);

        Assert.Equal(JsonValueKind.Null, job.GetProperty("computers").ValueKind);
        var step = job.GetProperty("steps")[0];
        Assert.Equal("Scan HQ-ATL", step.GetProperty("title").GetString());
        Assert.Equal("10.10.1.0/24", step.GetProperty("scan").GetProperty("targets")[0].GetProperty("cidr").GetString()); // kept the usual way
    }

    [Fact]
    public async Task A_scan_step_waits_for_the_scan_to_finish()
    {
        var admin = await Admin();
        // Turned off, so the clock passing the hour while the test runs doesn't start a second run of its own.
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Scan the lab", steps = new[] { ScanOf("This server", "10.9.8.0/30") }, when = "hour", on = false }));

        var run = await Json(await admin.PostAsync($"/api/jobs/{id}/run", null));
        Assert.Equal("running", run.GetProperty("state").GetString());
        for (var i = 0; i < 100 && (await Listed(admin, id)).GetProperty("last").ValueKind == JsonValueKind.Null; i++)
        {
            await Task.Delay(50);
            Engine.Tick();
        }

        var step = Assert.Single(Assert.Single(await Runs(admin, id)).GetProperty("steps").EnumerateArray());
        Assert.Equal("done", step.GetProperty("state").GetString());
        Assert.Equal("Scan This server", step.GetProperty("title").GetString());
        Assert.StartsWith("The scan finished: 0 devices answered.", step.GetProperty("note").GetString());
    }

    [Fact]
    public async Task A_scan_waits_its_turn_while_another_runs()
    {
        var admin = await Admin();
        app.Net.Hold = new TaskCompletionSource(); // the first scan's empty addresses don't finish until released
        var first = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Scan one", steps = new[] { ScanOf("This server", "10.9.8.0/30") }, when = "hand" }));
        var second = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Scan two", steps = new[] { ScanOf("HQ-ATL", "10.9.9.0/30") }, when = "hand" }));

        (await admin.PostAsync($"/api/jobs/{first}/run", null)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/jobs/{second}/run", null)).EnsureSuccessStatusCode();
        var waiting = Assert.Single(Assert.Single(await Runs(admin, second)).GetProperty("steps").EnumerateArray());

        Assert.Equal("waiting", waiting.GetProperty("state").GetString());
        Assert.Equal("Waiting for the scan running now to finish.", waiting.GetProperty("note").GetString());
        app.Net.Hold.SetResult();
        for (var i = 0; i < 200 && (await Listed(admin, second)).GetProperty("last").ValueKind == JsonValueKind.Null; i++)
        {
            await Task.Delay(50);
            Engine.Tick();
        }
        Assert.Equal("done", (await Listed(admin, first)).GetProperty("last").GetProperty("state").GetString());
        Assert.Equal("done", (await Listed(admin, second)).GetProperty("last").GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_job_can_run_only_when_someone_selects_run_now()
    {
        Assert.Null(JobSchedule.Next(Plan(JobSchedule.Manual), new DateTime(2026, 12, 16, 10, 7, 0)));
        Assert.False(JobSchedule.Repeats(JobSchedule.Manual));
        var admin = await Admin();
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "By hand", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "hand" }));

        var job = await Listed(admin, id);

        Assert.Equal("hand", job.GetProperty("when").GetString());
        Assert.Equal(JsonValueKind.Null, job.GetProperty("next").ValueKind);
    }

    [Fact]
    public async Task Network_lists_its_scan_jobs_and_a_range_of_one_scans_without_running_it()
    {
        var admin = await Admin();
        var scanJob = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Scan HQ", steps = new[] { ScanOf("HQ-ATL", "10.9.8.0/30") }, when = "hand" }));
        await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Not a scan", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "hand" }));

        var page = await admin.GetFromJsonAsync<JsonElement>("/api/network");
        var scanNow = await admin.PostAsJsonAsync("/api/network/scan", new { range = "10.9.8.0/30" });

        Assert.Equal(["Scan HQ"], page.GetProperty("jobs").GetProperty("list").EnumerateArray().Select(j => j.GetProperty("name").GetString()));
        Assert.True(page.GetProperty("jobs").GetProperty("canMake").GetBoolean());
        Assert.Equal("10.9.8.0/30", page.GetProperty("ranges")[0].GetProperty("cidr").GetString()); // the ranges its scan jobs cover
        Assert.Equal(HttpStatusCode.OK, scanNow.StatusCode);
        Assert.Empty(await Runs(admin, scanJob));
    }

    [Fact]
    public async Task Saving_a_job_checks_every_part_of_it()
    {
        var admin = await Admin();
        async Task<string> Problem(object job) => (await Json(await admin.PostAsJsonAsync("/api/jobs", job))).GetProperty("error").GetString()!;

        Assert.Equal("Add at least one step.", await Problem(new { name = "Empty", steps = Array.Empty<object>(), when = "day", at = "02:00" }));
        Assert.Equal("Select a script for each Run a script step.", await Problem(new { name = "No script", steps = new object[] { new { kind = "script", pick = "gone" } }, when = "day", at = "02:00" }));
        Assert.Equal("Enter the time as HH:mm, for example 02:00.", await Problem(new { name = "No time", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "day", at = "2am" }));
        Assert.Equal("Select a day and time that haven't passed.", await Problem(new { name = "Past", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "once", date = "2020-01-01", at = "02:00" }));
        Assert.Equal("Select the day of the month it runs.", await Problem(new { name = "31st", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "month", monthDay = "31", at = "02:00" }));
        Assert.Equal("Enter a message.", await Problem(new { name = "Say", steps = new object[] { new { kind = "message", pick = " " } }, when = "day", at = "02:00" }));
        await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Fine", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "day", at = "02:00" }));
        Assert.Equal("A job named fine already exists.", await Problem(new { name = "fine", steps = new object[] { new { kind = "gpupdate" } }, all = true, when = "day", at = "02:00" }));
    }

    [Fact]
    public async Task Save_and_run_says_so_when_there_was_no_computer_to_run_on()
    {
        var admin = await Admin();
        var answer = await Json(await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Refresh the laptops",
            steps = new object[] { new { kind = "gpupdate" } },
            groups = new[] { DeviceGroups.Laptops },
            when = "now",
        }));

        // with a run id the page would say it started
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("run").ValueKind);
        Assert.Equal("No approved computers are in Laptops.", answer.GetProperty("problem").GetString());

        var row = Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/queue")).GetProperty("rows").EnumerateArray());
        Assert.Equal("failed", row.GetProperty("state").GetString());
        Assert.Equal("No computers", row.GetProperty("on").GetString());

        var log = (await admin.GetFromJsonAsync<JsonElement>("/api/activity?count=50")).ToString();
        Assert.Contains("on no computers", log);
    }

    [Fact]
    public async Task Steps_that_never_went_out_do_not_blame_a_step_before_them()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("SHOP-PC");
        var package = await Saved(await admin.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }));
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Update and install",
            steps = new object[] { new { kind = "gpupdate" }, new { kind = "install", pick = package }, new { kind = "updates" } },
            groups = new[] { DeviceGroups.Workstations },
            when = "hand",
        }));
        // straight from the store, the page won't delete a package a job still uses
        app.Services.GetRequiredService<DeviceApps>().Delete(package);

        (await admin.PostAsJsonAsync($"/api/jobs/{id}/run", new { })).EnsureSuccessStatusCode();

        Assert.Empty(await Take(pc));
        var notes = (await Runs(admin, id))[0].GetProperty("steps").EnumerateArray().Select(step => step.GetProperty("note").GetString()).ToList();
        Assert.Equal("Not run: a step sent with it could not run.", notes[0]);
        Assert.Contains("was deleted", notes[1]);
        Assert.Equal("Not run: a step before it failed.", notes[2]);
    }

    [Fact]
    public async Task Stopping_a_job_while_it_waits_leaves_nothing_for_the_computer()
    {
        var admin = await Admin();
        var (client, pc) = await Computer("SHOP-PC");
        var id = await Saved(await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Refresh",
            steps = new object[] { new { kind = "gpupdate" }, new { kind = "restart", pick = "always" }, new { kind = "gpupdate" } },
            clients = new[] { client },
            when = "hand",
            run = true,
        }));
        var history = app.Services.GetRequiredService<JobHistory>();
        var run = Assert.Single(history.Of(id));

        Assert.Null(Engine.Stop(run.Id, "admin"));

        Assert.Empty(await Take(pc));
        Assert.Equal(JobRunner.Stopped, run.State);
        Assert.Equal([client], run.OffOn);
        Assert.Empty(run.Clients);
        Assert.All(run.Steps, step => Assert.Equal("Stopped by admin.", step.Note));
        Assert.Equal("This run has already finished.", Engine.Stop(run.Id, "admin"));
    }
}
