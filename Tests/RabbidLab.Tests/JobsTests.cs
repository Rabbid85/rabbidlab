using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class JobsTests : AppTests
{
    private static async Task<JsonElement> Listed(HttpClient page, string id) =>
        (await page.GetJson("/api/jobs")).Items("jobs").Single(j => j.Text("id") == id);

    private static async Task<List<JsonElement>> Runs(HttpClient page, string id) =>
        [.. (await page.GetJson($"/api/jobs/{id}/runs")).EnumerateArray()];

    private JobRunner Engine => App.Services.GetRequiredService<JobRunner>();

    private static Job Plan(string when, string at = "02:00", int day = 0, string monthDay = "1", string? date = null) =>
        new() { When = when, At = at, Day = day, MonthDay = monthDay, Date = date };

    [Fact]
    public void A_job_runs_next_at_the_time_its_schedule_gives()
    {
        var wed = new DateTime(2026, 12, 16, 10, 7, 0); // a Wednesday
        Assert.Equal(new DateTime(2026, 12, 16, 10, 10, 0), JobSchedule.Next(Plan(JobSchedule.Every5), wed));
        Assert.Equal(new DateTime(2026, 12, 16, 10, 15, 0), JobSchedule.Next(Plan(JobSchedule.Every15), wed));
        Assert.Equal(new DateTime(2026, 12, 16, 11, 0, 0), JobSchedule.Next(Plan(JobSchedule.Hourly), wed));

        // strictly after
        Assert.Equal(
            new DateTime(2026, 12, 16, 10, 15, 0),
            JobSchedule.Next(Plan(JobSchedule.Every5), new DateTime(2026, 12, 16, 10, 10, 0)));
        Assert.Equal(new DateTime(2026, 12, 17, 2, 0, 0), JobSchedule.Next(Plan(JobSchedule.Daily), wed));
        Assert.Equal(new DateTime(2026, 12, 16, 22, 0, 0), JobSchedule.Next(Plan(JobSchedule.Daily, "22:00"), wed));

        // Friday morning: Monday
        Assert.Equal(
            new DateTime(2026, 12, 21, 2, 0, 0),
            JobSchedule.Next(Plan(JobSchedule.Weekdays), new DateTime(2026, 12, 18, 9, 0, 0)));
        Assert.Equal(new DateTime(2026, 12, 20, 3, 0, 0), JobSchedule.Next(Plan(JobSchedule.Weekly, "03:00", day: 0), wed)); // Sunday
        Assert.Equal(new DateTime(2026, 12, 31, 2, 0, 0), JobSchedule.Next(Plan(JobSchedule.Monthly, monthDay: "last"), wed));

        // Patch Tuesday
        Assert.Equal(new DateTime(2027, 1, 12, 22, 0, 0), JobSchedule.Next(Plan(JobSchedule.Monthly, "22:00", monthDay: "2tue"), wed));
        Assert.Equal(
            new DateTime(2027, 1, 15, 2, 0, 0),
            JobSchedule.Next(Plan(JobSchedule.Monthly, monthDay: "15"), new DateTime(2026, 12, 15, 3, 0, 0)));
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
        var admin = await App.Admin();
        var (_, pc) = await App.Join("SHOP-PC");
        var (_, server) = await App.Join("FS01", "Windows Server 2022 Standard");
        var response = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Patch the workstations", steps = new object[] { new { kind = "updates" }, new { kind = "restart", pick = "pending" } },
            groups = new[] { DeviceGroups.Workstations }, when = "hand", run = true,
        });
        var id = await response.Id();

        Assert.Empty(await server.TakeJobs());

        var taken = Assert.Single(await pc.TakeJobs());
        var steps = taken.Items("steps");
        Assert.Equal(2, steps.Count);
        Assert.Contains("Microsoft.Update.Session", steps[0].Text("text"));
        Assert.Contains("RebootRequired", steps[1].Text("text"));

        var going = await Listed(admin, id);
        Assert.Equal("running", going.GetProperty("going").Text("state"));

        await pc.ReportJob(taken, 0).Ok();
        Engine.Tick();

        var job = await Listed(admin, id);
        Assert.Equal(JsonValueKind.Null, job.GetProperty("going").ValueKind);
        Assert.Equal("done", job.GetProperty("last").Text("state"));
        Assert.Equal(1, job.GetProperty("last").Number("done"));
        Assert.Equal(1, job.Number("computers"));

        var run = Assert.Single(await Runs(admin, id));
        Assert.All(run.Items("steps"), s => Assert.Equal("done", s.Text("state")));

        // Devices keeps it with what was run by hand, under the job's name.
        var history = Assert.Single((await admin.GetJson("/api/devices/jobs")).EnumerateArray());
        Assert.Equal("job", history.Text("kind"));
        Assert.Equal("Patch the workstations", history.Text("title"));
    }

    [Fact]
    public async Task A_software_group_step_sends_its_packages_in_the_group_order_after_the_steps_before_it()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("HELP-PC");
        var group = await admin.PostAsJsonAsync("/api/devices/swgroups", new
        {
            name = "Help desk software",
            apps = new[] { "builtin-putty", "builtin-7zip" },
        }).Id();

        // A group that does not exist can't be a step.
        var none = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Install nothing",
            steps = new object[] { new { kind = "swgroup", pick = "no-such-group" } },
            groups = new[] { DeviceGroups.Workstations },
            when = "now",
        });
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Contains("software group", await none.Error());

        // Install software, as Software's install page makes it: a package, then the group, as one Devices job.
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Install Google Chrome and Help desk software",
            steps = new object[] { new { kind = "install", pick = "builtin-chrome" }, new { kind = "swgroup", pick = group } },
            groups = new[] { DeviceGroups.Workstations },
            when = "now",
        }).Id();
        var taken = Assert.Single(await pc.TakeJobs());
        var scripts = taken.Items("steps").Select(s => s.Text("text")).ToList();
        Assert.Equal(3, scripts.Count);
        Assert.Contains("Google.Chrome", scripts[0]);
        Assert.Contains("PuTTY.PuTTY", scripts[1]);
        Assert.Contains("7zip.7zip", scripts[2]);

        var job = await Listed(admin, id);
        Assert.Equal("Install Help desk software (2 packages)", job.GetProperty("steps")[1].Text("title"));

        await pc.ReportJob(taken, 0).Ok();
        Engine.Tick();
        Assert.Equal("done", (await Listed(admin, id)).GetProperty("last").Text("state"));

        // A group whose packages were all deleted stops the run, and says why.
        var obs = await admin.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }).Id();
        var streaming = await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Streaming", apps = new[] { obs } }).Id();
        var emptied = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Install Streaming",
            steps = new object[] { new { kind = "swgroup", pick = streaming } },
            groups = new[] { DeviceGroups.Workstations },
            when = "hand",
        }).Id();
        await admin.PostAsync($"/api/devices/apps/{obs}/delete", null).Ok();
        await admin.PostAsJsonAsync($"/api/jobs/{emptied}/run", new { }).Ok();
        var step = (await Runs(admin, emptied))[0].GetProperty("steps")[0];
        Assert.Equal("failed", step.Text("state"));
        Assert.Equal("The software group Streaming has no packages left, so the job did not run it.", step.Text("note"));
    }

    [Fact]
    public async Task A_daily_job_runs_once_at_its_time_and_counts_towards_its_end()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("SHOP-PC");
        var at = App.Clock.GetLocalNow().AddMinutes(2);
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Refresh policy",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "day",
            at = at.ToString("HH:mm"),
            ends = "count",
            times = 1,
        }).Id();

        Engine.Tick();
        Assert.Empty(await pc.TakeJobs());

        App.Clock.Advance(TimeSpan.FromMinutes(2));
        Engine.Tick();
        Engine.Tick();

        Assert.Single(await pc.TakeJobs());

        var job = await Listed(admin, id);
        Assert.Equal(1, job.Number("runs"));
        Assert.Equal(JsonValueKind.Null, job.GetProperty("next").ValueKind); // it ran its one time
    }

    [Fact]
    public async Task A_failed_run_is_tried_again_later_on_the_computers_it_failed_on_and_then_sends_its_alert()
    {
        var admin = await App.Admin();
        var (_, good) = await App.Join("SHOP-1");
        var (bad, broken) = await App.Join("SHOP-2");
        // its daily run must not come due in this test
        var at = App.Clock.GetLocalNow().AddHours(12).ToString("HH:mm");
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Clear temp",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "day",
            at,
            retry = 1,
            run = true,
        }).Id();

        await good.ReportJob(Assert.Single(await good.TakeJobs()), 0).Ok();
        await broken.ReportJob(Assert.Single(await broken.TakeJobs()), 1).Ok();
        Engine.Tick();
        var first = await Listed(admin, id);
        Assert.Equal("failed", first.GetProperty("last").Text("state"));
        Assert.Contains("SHOP-2", first.GetProperty("last").Text("problem"));
        Assert.NotEqual(JsonValueKind.Null, first.GetProperty("last").GetProperty("again").ValueKind);

        await App.Later(admin, (int) JobRunner.RetryAfter.TotalMinutes);
        Engine.Tick();
        Assert.Empty(await good.TakeJobs());

        var again = Assert.Single(await broken.TakeJobs());
        await broken.ReportJob(again, 1).Ok();
        Engine.Tick();

        var runs = await Runs(admin, id);
        Assert.Equal(2, runs.Count);
        Assert.Equal("Try again", runs[0].GetProperty("brief").Text("by"));
        Assert.Equal(1, runs[0].GetProperty("brief").Number("of"));
        Assert.Contains(bad.Length > 0 ? "SHOP-2" : "", runs[0].GetProperty("brief").Text("problem"));

        var log = (await admin.GetJson("/api/activity?count=50")).ToString();
        Assert.Contains("The job Clear temp failed and tries again in 5 minutes", log);
        Assert.Contains("job.failed", log);
    }

    [Fact]
    public async Task A_run_still_going_when_the_next_is_due_makes_that_one_skip()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("PRN01", "Windows Server 2022 Standard");
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Watch the spooler",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "m5",
        }).Id();

        Engine.Tick();
        Assert.Single(await pc.TakeJobs()); // it is running there now

        await App.Later(admin, 5);
        Engine.Tick();

        var runs = await Runs(admin, id);
        Assert.Equal(2, runs.Count);
        Assert.Equal("skipped", runs[0].GetProperty("brief").Text("state"));
        Assert.Equal("running", runs[1].GetProperty("brief").Text("state"));
        Assert.Empty(await pc.TakeJobs());
    }

    [Fact]
    public async Task A_job_can_only_do_what_the_person_saving_it_may_do_by_hand()
    {
        var admin = await App.Admin();
        App.Services.GetRequiredService<Accounts>().Add("pat", "pat password", Roles.User);
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = "Schedulers", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Schedulers",
            color = "#5FD4A0",
            tier = 2,
            permissions = new[] { Permissions.JobsView, Permissions.JobsManage, Permissions.SeatsView, Permissions.SeatsActions },
            levels = new Dictionary<string, int>
            {
                [DeviceGroups.Workstations] = DeviceGroups.Run,
                [DeviceGroups.Servers] = DeviceGroups.View,
            },
        }).Ok();
        await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "pat" }).Ok();
        var pat = App.Page();
        await pat.PostAsJsonAsync("/api/signin", new { username = "pat", password = "pat password" }).Ok();
        await pat.Confirm("pat password");

        var script = await admin.PostAsJsonAsync("/api/devices/scripts", new
        {
            name = "Flush DNS",
            language = "cmd",
            text = "ipconfig /flushdns",
            minutes = 5,
        }).Id();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await pat.PostAsJsonAsync("/api/jobs", new
            {
                name = "Flush",
                steps = new object[] { new { kind = "script", pick = script } },
                groups = new[] { DeviceGroups.Workstations },
                when = "day",
                at = "02:00",
            }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await pat.PostAsJsonAsync("/api/jobs", new
            {
                name = "Restart all",
                steps = new object[] { new { kind = "restart", pick = "always" } },
                all = true,
                when = "day",
                at = "02:00",
            }).Status());

        await pat.PostAsJsonAsync("/api/jobs", new
        {
            name = "Restart the workstations",
            steps = new object[] { new { kind = "restart", pick = "always" } },
            groups = new[] { DeviceGroups.Workstations },
            when = "day",
            at = "02:00",
        }).Id();

        // One an administrator made for every computer is listed for them, and not theirs to change.
        var all = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Everyone",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "day",
            at = "02:00",
        }).Id();
        Assert.False((await Listed(pat, all)).Is("canChange"));
        Assert.Equal(HttpStatusCode.Forbidden, await pat.PostAsync($"/api/jobs/{all}/run", null).Status());
    }

    [Fact]
    public async Task A_job_runs_on_any_mix_of_groups_and_computers_each_computer_once()
    {
        var admin = await App.Admin();
        var (shop, onShop) = await App.Join("SHOP-PC");
        var (_, onHelp) = await App.Join("HELP-PC");
        var (kiosk, onKiosk) = await App.Join("KIOSK-01");
        var (files, onFiles) = await App.Join("FS01", "Windows Server 2022 Standard");
        var kiosks = await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Kiosk PCs" }).Id();
        await admin.PostAsJsonAsync("/api/clients/group", new { clients = new[] { kiosk }, group = kiosks, reason = "" }).Ok();

        // FS01 is in it twice: in Servers, and by itself.
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Refresh policy",
            steps = new object[] { new { kind = "gpupdate" } },
            groups = new[] { DeviceGroups.Servers, kiosks },
            clients = new[] { shop, files },
            when = "hand",
            run = true,
        }).Id();
        foreach (var pc in new[] { onShop, onKiosk, onFiles })
        {
            Assert.Single(await pc.TakeJobs());
        }

        Assert.Empty(await onHelp.TakeJobs());

        var job = await Listed(admin, id);
        Assert.Equal(("Servers, Kiosk PCs and SHOP-PC", 3, false), (job.Text("where"), job.Number("computers"), job.Is("all")));

        // A server that joins later is included, and a group that is deleted takes its computers out of the job, never the rest of Devices into it.
        await App.Join("FS02", "Windows Server 2022 Standard");
        Assert.Equal(4, (await Listed(admin, id)).Number("computers"));

        await admin.PostAsJsonAsync("/api/clients/group", new { clients = new[] { kiosk }, group = (string?) null, reason = "" }).Ok();
        await admin.PostAsync($"/api/devices/groups/{kiosks}/delete", null).Ok();
        job = await Listed(admin, id);
        Assert.Equal(("Servers and SHOP-PC", 3, 1), (job.Text("where"), job.Number("computers"), job.Items("groups").Count));
    }

    [Fact]
    public async Task A_job_runs_on_every_computer_only_when_that_is_asked_for()
    {
        var admin = await App.Admin();
        await App.Join("SHOP-PC");
        var steps = new object[] { new { kind = "gpupdate" } };
        async Task<string> Problem(object job) => await admin.PostAsJsonAsync("/api/jobs", job).Error();

        Assert.Equal("Add at least one computer or group.", await Problem(new { name = "Nothing", steps, when = "day", at = "02:00" }));
        Assert.Equal("Add at least one computer or group.", await Problem(new
        {
            name = "Empty",
            steps,
            groups = Array.Empty<string>(),
            clients = Array.Empty<string>(),
            when = "day",
            at = "02:00",
        }));
        Assert.Equal("Add at least one computer or group.", await Problem(new
        {
            name = "Gone",
            steps,
            clients = new[] { "gone" },
            when = "day",
            at = "02:00",
        }));
        Assert.Equal("One of the groups no longer exists. Remove it from the job.", await Problem(new
        {
            name = "No group",
            steps,
            groups = new[] { "gone", DeviceGroups.Servers },
            when = "hand",
        }));

        // One with no schedule can have none, for a workflow to run it. It does not run by itself.
        var none = await admin.PostAsJsonAsync("/api/jobs", new { name = "For workflows", steps, when = "hand" }).Id();
        Assert.Equal("No computers", (await Listed(admin, none)).Text("where"));
        Assert.StartsWith("This job has no computers of its own.", await admin.PostAsync($"/api/jobs/{none}/run", null).Error());

        var id = await admin.PostAsJsonAsync("/api/jobs", new { name = "All", steps, all = true, when = "hand" }).Id();
        var job = await Listed(admin, id);
        Assert.Equal(("All computers", 1, true), (job.Text("where"), job.Number("computers"), job.Is("all")));
    }

    [Fact]
    public async Task Someone_adds_only_groups_and_computers_where_their_roles_can_run_the_steps()
    {
        var admin = await App.Admin();
        var (shop, _) = await App.Join("SHOP-PC");
        var (files, _) = await App.Join("FS01", "Windows Server 2022 Standard");
        App.Services.GetRequiredService<Accounts>().Add("pat", "pat password", Roles.User);
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = "Schedulers", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Schedulers",
            color = "#5FD4A0",
            tier = 2,
            permissions = new[] { Permissions.JobsView, Permissions.JobsManage, Permissions.SeatsView, Permissions.SeatsActions },
            levels = new Dictionary<string, int>
            {
                [DeviceGroups.Workstations] = DeviceGroups.Run,
                [DeviceGroups.Servers] = DeviceGroups.View,
            },
        }).Ok();
        await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "pat" }).Ok();
        var pat = App.Page();
        await pat.PostAsJsonAsync("/api/signin", new { username = "pat", password = "pat password" }).Ok();
        await pat.Confirm("pat password");
        Task<HttpResponseMessage> Save(string[] groups, params string[] clients) => pat.PostAsJsonAsync("/api/jobs", new
        {
            name = "Restart",
            steps = new object[] { new { kind = "restart", pick = "always" } },
            groups,
            clients,
            when = "day",
            at = "02:00",
        });

        foreach (var (groups, clients, says) in new[] { (new[] { DeviceGroups.Workstations, DeviceGroups.Servers }, Array.Empty<string>(), "every computer in Servers"), ([DeviceGroups.Workstations], [files], "every computer you added") })
        {
            var refused = await Save(groups, clients);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Contains(says, await refused.Error());
        }

        await Save([DeviceGroups.Workstations], shop).Id();
    }

    [Fact]
    public async Task A_job_from_when_it_had_one_group_keeps_it()
    {
        var admin = await App.Admin();
        var (shop, _) = await App.Join("SHOP-PC");
        await App.Join("FS01", "Windows Server 2022 Standard");
        foreach (var name in new[] { "Grouped", "Picked", "Everyone" })
        {
            await admin.PostAsJsonAsync("/api/jobs", new
            {
                name,
                steps = new object[] { new { kind = "gpupdate" } },
                all = true,
                when = "hand",
            }).Id();
        }

        App.Dispose();
        var path = Path.Combine(Data, "jobs.json");
        var file = JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var (name, group, clients) in new[] { ("Grouped", DeviceGroups.Servers, (string[]?) null), ("Picked", null, [shop]), ("Everyone", null, null) })
        {
            var job = file["jobs"]!.AsArray().Single(j => j!["name"]!.GetValue<string>() == name)!.AsObject();
            job.Remove("groups");
            (job["group"], job["clients"]) = (group, clients is null ? null : new JsonArray([.. clients.Select(c => (JsonNode) c)]));
        }

        File.WriteAllText(path, file.ToJsonString());

        Restart();
        admin = await App.SignedIn();
        var jobs = (await admin.GetJson("/api/jobs")).Items("jobs").ToDictionary(
            j => j.Text("name"), j => (j.Text("where"), j.Number("computers")));
        Assert.Equal((("Servers", 1), ("SHOP-PC", 1), ("All computers", 2)), (jobs["Grouped"], jobs["Picked"], jobs["Everyone"]));

        // The list of computers is written too, empty: an older version takes that as none, not as every computer.
        var kept = JsonNode.Parse(File.ReadAllText(path))!["jobs"]!.AsArray().Single(j => j!["name"]!.GetValue<string>() == "Grouped")!;
        Assert.Equal(
            (DeviceGroups.Servers, 0, null),
            (kept["groups"]![0]!.GetValue<string>(), kept["clients"]!.AsArray().Count, kept["group"]));
    }

    // A Scan the network step with these ranges, listed under a site.
    private static object ScanOf(string site, params string[] cidrs) => new
    {
        kind = "scan",
        scan = new { targets = cidrs.Select(c => new { cidr = c, name = c, site }).ToArray() },
    };

    [Fact]
    public async Task A_scan_step_needs_its_ranges_and_runs_on_this_server()
    {
        var admin = await App.Admin();
        var none = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Scan",
            steps = new object[] { new { kind = "scan" } },
            when = "hour",
        });
        Assert.Equal("Choose the ranges each Scan the network step scans.", await none.Error());

        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Scan HQ",
            steps = new[] { ScanOf("HQ-ATL", "10.10.1.9/24") },
            when = "hour",
            on = false,
        }).Id();
        var job = await Listed(admin, id);

        Assert.Equal(JsonValueKind.Null, job.GetProperty("computers").ValueKind);

        var step = job.GetProperty("steps")[0];
        Assert.Equal("Scan HQ-ATL", step.Text("title"));
        Assert.Equal("10.10.1.0/24", step.GetProperty("scan").GetProperty("targets")[0].Text("cidr")); // kept the usual way
    }

    [Fact]
    public async Task A_scan_step_waits_for_the_scan_to_finish()
    {
        var admin = await App.Admin();

        // Turned off, so the clock passing the hour while the test runs doesn't start a second run of its own.
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Scan the lab",
            steps = new[] { ScanOf("This server", "10.9.8.0/30") },
            when = "hour",
            on = false,
        }).Id();

        var run = await admin.PostAsync($"/api/jobs/{id}/run", null).Json();
        Assert.Equal("running", run.Text("state"));

        for (var i = 0; i < 100 && (await Listed(admin, id)).GetProperty("last").ValueKind == JsonValueKind.Null; i++)
        {
            await Task.Delay(50);
            Engine.Tick();
        }

        var step = Assert.Single(Assert.Single(await Runs(admin, id)).Items("steps"));
        Assert.Equal("done", step.Text("state"));
        Assert.Equal("Scan This server", step.Text("title"));
        Assert.StartsWith("The scan finished: 0 devices answered.", step.Text("note"));
    }

    [Fact]
    public async Task A_scan_waits_its_turn_while_another_runs()
    {
        var admin = await App.Admin();
        App.Net.Hold = new TaskCompletionSource(); // the first scan's empty addresses don't finish until released
        var first = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Scan one",
            steps = new[] { ScanOf("This server", "10.9.8.0/30") },
            when = "hand",
        }).Id();
        var second = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Scan two",
            steps = new[] { ScanOf("HQ-ATL", "10.9.9.0/30") },
            when = "hand",
        }).Id();

        await admin.PostAsync($"/api/jobs/{first}/run", null).Ok();
        await admin.PostAsync($"/api/jobs/{second}/run", null).Ok();
        var waiting = Assert.Single(Assert.Single(await Runs(admin, second)).Items("steps"));

        Assert.Equal("waiting", waiting.Text("state"));
        Assert.Equal("Waiting for the scan running now to finish.", waiting.Text("note"));

        App.Net.Hold.SetResult();
        for (var i = 0; i < 200 && (await Listed(admin, second)).GetProperty("last").ValueKind == JsonValueKind.Null; i++)
        {
            await Task.Delay(50);
            Engine.Tick();
        }

        Assert.Equal("done", (await Listed(admin, first)).GetProperty("last").Text("state"));
        Assert.Equal("done", (await Listed(admin, second)).GetProperty("last").Text("state"));
    }

    [Fact]
    public async Task A_job_can_run_only_when_someone_selects_run_now()
    {
        Assert.Null(JobSchedule.Next(Plan(JobSchedule.Manual), new DateTime(2026, 12, 16, 10, 7, 0)));
        Assert.False(JobSchedule.Repeats(JobSchedule.Manual));

        var admin = await App.Admin();
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "By hand",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "hand",
        }).Id();

        var job = await Listed(admin, id);

        Assert.Equal("hand", job.Text("when"));
        Assert.Equal(JsonValueKind.Null, job.GetProperty("next").ValueKind);
    }

    [Fact]
    public async Task Network_lists_its_scan_jobs_and_a_range_of_one_scans_without_running_it()
    {
        var admin = await App.Admin();
        var scanJob = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Scan HQ",
            steps = new[] { ScanOf("HQ-ATL", "10.9.8.0/30") },
            when = "hand",
        }).Id();
        await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Not a scan",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "hand",
        }).Id();

        var page = await admin.GetJson("/api/network");
        var scanNow = await admin.PostAsJsonAsync("/api/network/scan", new { range = "10.9.8.0/30" });

        Assert.Equal(["Scan HQ"], page.GetProperty("jobs").Items("list").Select(j => j.Text("name")));
        Assert.True(page.GetProperty("jobs").Is("canMake"));
        Assert.Equal("10.9.8.0/30", page.GetProperty("ranges")[0].Text("cidr")); // the ranges its scan jobs cover
        Assert.Equal(HttpStatusCode.OK, scanNow.StatusCode);
        Assert.Empty(await Runs(admin, scanJob));
    }

    [Fact]
    public async Task Saving_a_job_checks_every_part_of_it()
    {
        var admin = await App.Admin();
        async Task<string> Problem(object job) => await admin.PostAsJsonAsync("/api/jobs", job).Error();

        Assert.Equal("Add at least one step.", await Problem(new
        {
            name = "Empty",
            steps = Array.Empty<object>(),
            when = "day",
            at = "02:00",
        }));
        Assert.Equal("Select a script for each Run a script step.", await Problem(new
        {
            name = "No script",
            steps = new object[] { new { kind = "script", pick = "gone" } },
            when = "day",
            at = "02:00",
        }));
        Assert.Equal("Enter the time as HH:mm, for example 02:00.", await Problem(new
        {
            name = "No time",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "day",
            at = "2am",
        }));
        Assert.Equal("Select a day and time that haven't passed.", await Problem(new
        {
            name = "Past",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "once",
            date = "2020-01-01",
            at = "02:00",
        }));
        Assert.Equal("Select the day of the month it runs.", await Problem(new
        {
            name = "31st",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "month",
            monthDay = "31",
            at = "02:00",
        }));
        Assert.Equal("Enter a message.", await Problem(new
        {
            name = "Say",
            steps = new object[] { new { kind = "message", pick = " " } },
            when = "day",
            at = "02:00",
        }));

        await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Fine",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "day",
            at = "02:00",
        }).Id();
        Assert.Equal("A job named fine already exists.", await Problem(new
        {
            name = "fine",
            steps = new object[] { new { kind = "gpupdate" } },
            all = true,
            when = "day",
            at = "02:00",
        }));
    }

    [Fact]
    public async Task Save_and_run_says_so_when_there_was_no_computer_to_run_on()
    {
        var admin = await App.Admin();
        var answer = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Refresh the laptops",
            steps = new object[] { new { kind = "gpupdate" } },
            groups = new[] { DeviceGroups.Laptops },
            when = "now",
        }).Json();

        // with a run id the page would say it started
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("run").ValueKind);
        Assert.Equal("No approved computers are in Laptops.", answer.Text("problem"));

        var row = Assert.Single((await admin.GetJson("/api/queue")).Items("rows"));
        Assert.Equal("failed", row.Text("state"));
        Assert.Equal("No computers", row.Text("on"));

        var log = (await admin.GetJson("/api/activity?count=50")).ToString();
        Assert.Contains("on no computers", log);
    }

    [Fact]
    public async Task Steps_that_never_went_out_do_not_blame_a_step_before_them()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("SHOP-PC");
        var package = await admin.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }).Id();
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Update and install",
            steps = new object[] { new { kind = "gpupdate" }, new { kind = "install", pick = package }, new { kind = "updates" } },
            groups = new[] { DeviceGroups.Workstations },
            when = "hand",
        }).Id();

        // straight from the store, the page won't delete a package a job still uses
        App.Services.GetRequiredService<DeviceApps>().Delete(package);

        await admin.PostAsJsonAsync($"/api/jobs/{id}/run", new { }).Ok();

        Assert.Empty(await pc.TakeJobs());

        var notes = (await Runs(admin, id))[0].Items("steps").Select(step => step.Text("note")).ToList();
        Assert.Equal("Not run: a step sent with it could not run.", notes[0]);
        Assert.Contains("was deleted", notes[1]);
        Assert.Equal("Not run: a step before it failed.", notes[2]);
    }

    [Fact]
    public async Task Stopping_a_job_while_it_waits_leaves_nothing_for_the_computer()
    {
        var admin = await App.Admin();
        var (client, pc) = await App.Join("SHOP-PC");
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Refresh",
            steps = new object[] { new { kind = "gpupdate" }, new { kind = "restart", pick = "always" }, new { kind = "gpupdate" } },
            clients = new[] { client },
            when = "hand",
            run = true,
        }).Id();
        var history = App.Services.GetRequiredService<JobHistory>();
        var run = Assert.Single(history.Of(id));

        Assert.Null(Engine.Stop(run.Id, "admin"));

        Assert.Empty(await pc.TakeJobs());
        Assert.Equal(JobRunner.Stopped, run.State);
        Assert.Equal([client], run.OffOn);
        Assert.Empty(run.Clients);
        Assert.All(run.Steps, step => Assert.Equal("Stopped by admin.", step.Note));
        Assert.Equal("This run has already finished.", Engine.Stop(run.Id, "admin"));
    }
}
