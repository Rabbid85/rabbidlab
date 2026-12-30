using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class DevicesTests : AppTests
{
    private static async Task<List<JsonElement>> Jobs(HttpClient admin) => [.. (await admin.GetJson("/api/devices/jobs")).EnumerateArray()];

    private static async Task<string> Script(HttpClient admin, string name = "Flush DNS", string text = "ipconfig /flushdns") =>
        await admin.PostAsJsonAsync("/api/devices/scripts", new { name, language = "cmd", text, minutes = 5 }).Id();

    [Fact]
    public async Task Built_in_scripts_are_in_the_library_to_run_but_not_to_change()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();

        var all = (await admin.GetJson("/api/devices/scripts")).EnumerateArray().ToList();
        var queue = all.Single(s => s.Text("id") == "builtin-clear-print-queue");
        var ran = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "script",
            clients = new[] { id },
            script = "builtin-clear-print-queue",
        }).Id();
        var change = await admin.PostAsJsonAsync("/api/devices/scripts", new
        {
            id = "builtin-flush-dns",
            name = "Flush DNS",
            language = "cmd",
            text = "del C:\\*",
            minutes = 5,
        });
        var delete = await admin.PostAsync("/api/devices/scripts/builtin-flush-dns/delete", null);
        var taken = await client.TakeJobs();

        Assert.True(queue.Is("builtIn"));
        Assert.True(all.Count(s => s.Is("builtIn")) >= 10);
        Assert.Contains("Stop-Service -Name Spooler", taken.Single(j => j.Text("id") == ran).GetProperty("steps")[0].Text("text"));
        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.Equal("ipconfig /flushdns\r\n", App.Services.GetRequiredService<DeviceScripts>().Find("builtin-flush-dns")!.Text);
    }

    [Fact]
    public async Task A_printer_goes_out_as_a_job_with_what_was_typed_checked_and_quoted()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();

        var ipp = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "printer",
            clients = new[] { id },
            printer = new { action = "add", way = "ipp", name = "Bob's printer", address = "198.51.100.20" },
        }).Id();
        var share = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "printer",
            clients = new[] { id },
            printer = new { action = "add", way = "share", share = @"\\dc01\Office" },
        }).Id();
        var badShare = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "printer",
            clients = new[] { id },
            printer = new { action = "add", way = "share", share = "dc01; Remove-Item" },
        });
        var badHost = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "printer",
            clients = new[] { id },
            printer = new { action = "add", way = "tcpip", name = "X", address = "1.2.3.4; calc", driver = "Generic / Text Only" },
        });
        var noDriver = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "printer",
            clients = new[] { id },
            printer = new { action = "add", way = "lpr", name = "X", address = "printer.contoso.com", queue = "lp" },
        });
        var taken = await client.TakeJobs();
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();

        var first = taken.Single(j => j.Text("id") == ipp).GetProperty("steps")[0].Text("text");
        Assert.Contains("-IppURL 'http://198.51.100.20:631/ipp/print'", first);
        Assert.Contains("$name = 'Bob''s printer'", first); // a quote in the name stays inside the string
        Assert.Contains("/ga", taken.Single(j => j.Text("id") == share).GetProperty("steps")[0].Text("text"));
        Assert.Equal(HttpStatusCode.BadRequest, badShare.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badHost.StatusCode);
        Assert.Contains("driver", await noDriver.Content.ReadAsStringAsync());
        Assert.Contains("Add the printer Bob's printer on SHOP-PC", log.Replace("\\u0027", "'"));
    }

    [Fact]
    public async Task Update_the_client_clears_the_wait_and_restarts_it_from_outside_the_job()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();
        var job = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "client", clients = new[] { id } }).Id();
        var text = (await client.TakeJobs()).Single(j => j.Text("id") == job).GetProperty("steps")[0].Text("text");
        Assert.Contains("last-update.txt", text);
        Assert.Contains("net stop RabbidLabClient & net start RabbidLabClient", text);
        Assert.Contains("Start-Process", text); // the restart runs outside the job, so stopping the service doesn't stop it
        Assert.Contains("Updated the client on SHOP-PC", await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Lock_sign_out_shut_down_and_a_message_go_out_as_jobs_that_are_for_now()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();

        var locked = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "lock", clients = new[] { id } }).Id();
        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "signout", clients = new[] { id } }).Id();
        var warned = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "shutdown", clients = new[] { id } }).Id();
        var atOnce = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "shutdown", clients = new[] { id }, timer = 0 }).Id();
        var restarted = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id }, timer = 120 }).Id();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id }, timer = -1 }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id }, timer = 1441 }).Status());

        var said = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "message",
            clients = new[] { id },
            text = "Bob's \"server\" restarts at 6.\r\nSave your work.",
        }).Id();
        var empty = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "message", clients = new[] { id }, text = "  " });
        var tooLong = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "message",
            clients = new[] { id },
            text = new string('x', 251),
        });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

        var taken = await client.TakeJobs();
        Assert.Equal(6, taken.Count);

        string Text(string job) => taken.Single(j => j.Text("id") == job).GetProperty("steps")[0].Text("text");
        Assert.Contains("tsdiscon.exe", Text(locked));
        Assert.Contains("shutdown.exe /s /t 300", Text(warned));
        Assert.Contains("shutdown.exe /s /f /t 5 /d", Text(atOnce));
        Assert.Contains(
            "shutdown.exe /r /t 7200 /c \"Your administrator is restarting this computer in 2 hours. Save your work.\" /d",
            Text(restarted));

        // One line, the double quotes gone and the single quote doubled, inside a single-quoted string.
        Assert.Contains("/TIME:3600 'Bob''s ''server'' restarts at 6. Save your work.'", Text(said));

        var log = (await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync()).Replace("\\u0027", "'");
        Assert.Contains("Locked SHOP-PC", log);
        Assert.Contains("Signed everyone out of SHOP-PC", log);
        Assert.Contains("Shut down SHOP-PC with a timer of 5 minutes", log);
        Assert.Contains("Restarted SHOP-PC with a timer of 2 hours", log);
        Assert.Contains("Shut down SHOP-PC immediately", log);
        Assert.Contains("Sent a message to SHOP-PC", log);

        // An offline computer doesn't get them hours later: they expire after 15 minutes, not a day.
        var (late, _) = await App.Join("LATE-PC");
        var later = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "lock", clients = new[] { late } }).Id();

        // A restart with no warning is for now too; one on a timer waits for the computer.
        var restartNow = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "restart",
            clients = new[] { late },
            timer = 0,
        }).Id();
        var restartLater = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { late } }).Id();
        await App.Later(admin, 16);
        App.Services.GetRequiredService<DeviceJobs>().Sweep();
        async Task<string?> State(string job) => (await admin.GetJson($"/api/devices/jobs/{job}")).GetProperty("targets")[0].Text("state");
        Assert.Equal("expired", await State(later));
        Assert.Equal("expired", await State(restartNow));
        Assert.Equal("waiting", await State(restartLater));
    }

    [Fact]
    public async Task Running_a_script_takes_the_right_to_and_confirming_who_you_are()
    {
        var admin = await App.SignedIn(confirmed: false);
        await admin.LetComputersIn();
        var (id, _) = await App.Join();
        var run = new { kind = "script", clients = new[] { id }, language = "powershell", text = "Get-Date" };

        // Signed in isn't enough: the page is told what to ask for.
        var first = await admin.PostAsJsonAsync("/api/devices/run", run);
        Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        Assert.Equal("code", (await first.Refusal()).Text("confirm")); // MFA is on for everyone
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/confirm", new { password = "wrong" }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await admin.PostAsJsonAsync("/api/devices/run", run).Status());

        await admin.Confirm("correct horse");
        await admin.PostAsJsonAsync("/api/devices/run", run).Id();

        // Ten minutes later it's asked again.
        await App.Later(admin, 11);
        Assert.Equal(HttpStatusCode.Forbidden, await admin.PostAsJsonAsync("/api/devices/run", run).Status());

        // Someone whose roles don't allow it gets nowhere, confirmed or not.
        App.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Ok();
        await user.Confirm("user password");
        Assert.Equal(HttpStatusCode.Forbidden, await user.PostAsJsonAsync("/api/devices/run", run).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await user.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id } }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/devices/jobs").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/devices/scripts").Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await user.PostAsJsonAsync("/api/devices/scripts", new { name = "x", language = "cmd", text = "ver" }).Status());
    }

    [Fact]
    public async Task With_MFA_on_the_confirmation_is_a_code_from_the_app()
    {
        var admin = await App.SignedIn(confirmed: false); // MFA is on for everyone, set up at this first sign-in

        Assert.Equal("code", (await admin.GetJson("/api/confirm")).Text("method"));

        // the password isn't asked for any more
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/confirm", new { password = "correct horse" }).Status());

        await admin.PostAsJsonAsync("/api/confirm", new { code = App.MfaCode("admin") }).Ok();
        Assert.Equal(JsonValueKind.String, (await admin.GetJson("/api/confirm")).GetProperty("until").ValueKind);
    }

    [Fact]
    public async Task A_job_is_handed_to_its_computer_once_and_keeps_what_each_step_wrote()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();
        var script = await Script(admin);
        var job = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "script", clients = new[] { id }, script }).Id();

        // The client's open request is told jobs wait, and it takes them.
        var order = await client.PostAsync("/api/clients/next?jobs=1", null).Json();
        Assert.Equal("jobs", order.Text("action"));

        var taken = await client.TakeJobs();
        Assert.Equal(job, Assert.Single(taken).Text("id"));

        var step = Assert.Single(taken[0].Items("steps"));
        Assert.Equal("cmd", step.Text("language"));
        Assert.Equal("ipconfig /flushdns\r\n", step.Text("text"));
        Assert.Empty(await client.TakeJobs());
        Assert.False(App.Services.GetRequiredService<DeviceJobs>().Waits(id));
        Assert.Equal(1, (await Jobs(admin))[0].GetProperty("states").Number("running"));

        // Its answer: the job is done, and the output can be read.
        await client.PostAsJsonAsync("/api/clients/jobs/done", new
        {
            id = job,
            steps = new[] { new { exit = 0, output = "Successfully flushed the DNS Resolver Cache.", seconds = 0.4 } },
        }).Ok();
        var detail = await admin.GetJson($"/api/devices/jobs/{job}");
        Assert.Equal("done", detail.GetProperty("targets")[0].Text("state"));
        Assert.Equal("ipconfig /flushdns\r\n", detail.GetProperty("steps")[0].Text("text"));
        Assert.Equal(
            "Successfully flushed the DNS Resolver Cache.",
            (await admin.GetJson($"/api/devices/jobs/{job}/output/{id}")).GetProperty("output")[0].GetString());

        // answered once
        Assert.Equal(HttpStatusCode.NotFound, await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job }).Status());

        // Who ran what is in the activity log, with the script's SHA-256.
        var ran = (await admin.GetJson("/api/activity")).EnumerateArray().First(e => e.Text("action") == "job.run");
        Assert.Equal("Ran the script Flush DNS on SHOP-PC", ran.Text("title"));
        Assert.Contains("SHA-256", ran.Text("detail"));
    }

    [Fact]
    public async Task A_failed_step_a_refusal_and_another_computers_answer_each_show_as_what_they_are()
    {
        var admin = await App.Admin();
        var (one, first) = await App.Join("ONE");
        var (two, second) = await App.Join("TWO");
        var job = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "updates", clients = new[] { one, two } }).Id();
        Assert.Single(await first.TakeJobs());
        Assert.Single(await second.TakeJobs());

        await first.PostAsJsonAsync("/api/clients/jobs/done", new
        {
            id = job,
            steps = new[] { new { exit = 1, output = "Failed (0x80240017)", seconds = 9 } },
        }).Ok();
        await second.PostAsJsonAsync("/api/clients/jobs/done", new
        {
            id = job,
            refused = true,
            problem = "Scripts and actions are disabled by Group Policy on TWO.",
        }).Ok();

        var targets = (await admin.GetJson($"/api/devices/jobs/{job}")).Items("targets").ToDictionary(t => t.Text("computer"));
        Assert.Equal("failed", targets["ONE"].Text("state"));
        Assert.Equal("Install Windows updates failed with exit code 1.", targets["ONE"].Text("problem"));
        Assert.Equal("refused", targets["TWO"].Text("state"));
        Assert.Equal("refused", (await admin.GetJson($"/api/devices/jobs?client={two}"))[0].Text("state"));
    }

    [Fact]
    public async Task More_than_ten_computers_takes_typing_how_many()
    {
        var admin = await App.Admin();
        List<string> ids = [];
        for (var i = 1; i <= 11; i++)
        {
            ids.Add((await App.Join($"PC-{i:00}")).Id);
        }

        var held = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = ids });
        Assert.Equal(HttpStatusCode.BadRequest, held.StatusCode);
        Assert.Equal(11, (await held.Refusal()).Number("count"));
        Assert.Empty(await Jobs(admin));

        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = ids, count = 11 }).Id();
        Assert.Equal(11, Assert.Single(await Jobs(admin)).Number("computers"));
    }

    [Fact]
    public async Task A_job_nobody_takes_expires_one_never_answered_is_given_up_on_and_waiting_ones_can_be_cancelled()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();
        var jobs = App.Services.GetRequiredService<DeviceJobs>();
        async Task<string?> State(string job) => (await admin.GetJson($"/api/devices/jobs/{job}")).GetProperty("targets")[0].Text("state");

        var cancelled = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id } }).Id();
        Assert.Equal(1, (await admin.PostAsync($"/api/devices/jobs/{cancelled}/cancel", null).Json()).Number("cancelled"));
        Assert.Equal("cancelled", await State(cancelled));
        Assert.Empty(await client.TakeJobs());

        var late = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id } }).Id();
        App.Clock.Advance(TimeSpan.FromHours(25));
        jobs.Sweep();
        admin = await App.Admin(); // a day on, signed in again
        Assert.Equal("expired", await State(late));
        Assert.Empty(await client.TakeJobs());

        var silent = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id } }).Id();
        Assert.Single(await client.TakeJobs());

        await App.Later(admin, 5);
        jobs.Sweep();
        Assert.Equal("running", await State(silent));

        await App.Later(admin, 10); // its two minutes and the ten of grace are up
        jobs.Sweep();
        Assert.Equal("noanswer", await State(silent));
    }

    [Fact]
    public async Task A_workflow_runs_its_jobs_in_order_when_a_computer_is_approved()
    {
        var admin = await App.SignedIn();
        var script = await Script(admin, "Install Chrome", "winget install Google.Chrome");
        var chrome = await admin.AddJob("Chrome", new { kind = "script", pick = script });
        var patch = await admin.AddJob("Patch", new { kind = "updates" }, new { kind = "restart", pick = "pending" });
        await admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "New computer",
            on = true,
            when = "approved",
            all = true,
            jobs = new[] { chrome, patch },
        }).Id();
        await admin.AddWorkflow("Off", "approved", on: false, new { kind = "restart" });

        var (id, client) = await App.Join();
        Assert.Empty(await Jobs(admin)); // waiting for approval

        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();

        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("New computer", job.Text("title"));

        var steps = Assert.Single(await client.TakeJobs()).Items("steps");
        Assert.Equal(3, steps.Count);
        Assert.Equal("winget install Google.Chrome\r\n", steps[0].Text("text"));
        Assert.Contains("Microsoft.Update.Session", steps[1].Text("text"));

        // A script a job runs can't be deleted from under it, and neither can a job a workflow runs.
        var delete = await admin.PostAsync($"/api/devices/scripts/{script}/delete", null);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.Contains("The job Chrome", await delete.Error());
        Assert.Contains(
            "The workflow New computer",
            await admin.PostAsJsonAsync("/api/jobs/delete", new { ids = new[] { chrome } }).Error());

        var listed = (await admin.GetJson("/api/jobs")).Items("jobs").Single(j => j.Text("id") == chrome);
        Assert.Equal("New computer", Assert.Single(listed.Items("workflows")).Text("name"));
        Assert.Equal("No computers", listed.Text("where")); // only the workflow runs it
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsync($"/api/jobs/{chrome}/run", null).Status());
    }

    [Fact]
    public async Task A_draft_changes_nothing_computers_run_until_it_is_published()
    {
        var admin = await App.SignedIn();
        var script = await Script(admin, "Install Chrome", "winget install Google.Chrome");
        var (restart, chrome) = (
            await admin.AddJob("Restart it", new { kind = "restart", pick = "always" }),
            await admin.AddJob("Chrome", new { kind = "script", pick = script }));
        var flow = await admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "New computer",
            on = true,
            when = "approved",
            publish = true,
            all = true,
            jobs = new[] { restart },
        }).Id();
        var change = new
        {
            id = flow,
            name = "New computer",
            on = true,
            when = "approved",
            publish = false,
            all = true,
            jobs = new[] { chrome, restart },
        };
        Assert.False((await admin.PostAsJsonAsync("/api/devices/workflows", change).Json()).Is("published"));

        var listed = Assert.Single((await admin.GetJson("/api/devices/workflows")).EnumerateArray());
        Assert.Single(listed.Items("jobs"));
        Assert.Equal(1, listed.GetProperty("draft").Number("changes")); // one job added
        Assert.Equal(2, listed.GetProperty("draft").Items("jobs").Count);

        // Computers still get the published job.
        var (id, client) = await App.Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        Assert.Single(Assert.Single(await client.TakeJobs()).Items("steps"));

        // The draft can be thrown away, and published.
        await admin.PostAsync($"/api/devices/workflows/{flow}/discard", null).Ok();
        Assert.Equal(
            JsonValueKind.Null,
            Assert.Single((await admin.GetJson("/api/devices/workflows")).EnumerateArray()).GetProperty("draft").ValueKind);

        await admin.PostAsJsonAsync("/api/devices/workflows", change).Id();
        Assert.True(
            (await admin.PostAsJsonAsync("/api/devices/workflows", new
            {
                change.id,
                change.name,
                change.on,
                change.when,
                change.all,
                change.jobs,
                publish = true,
            }).Json()).Is("published"));

        var live = Assert.Single((await admin.GetJson("/api/devices/workflows")).EnumerateArray());
        Assert.Equal(2, live.Items("jobs").Count);
        Assert.Equal(JsonValueKind.Null, live.GetProperty("draft").ValueKind);
    }

    [Fact]
    public async Task A_workflow_never_published_runs_nowhere()
    {
        var admin = await App.SignedIn();
        var restart = await admin.AddJob("Restart it", new { kind = "restart" });
        var flow = await admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "Not yet",
            on = true,
            when = "approved",
            publish = false,
            all = true,
            jobs = new[] { restart },
        }).Id();
        Assert.True(Assert.Single((await admin.GetJson("/api/devices/workflows")).EnumerateArray()).Is("unpublished"));

        var (id, client) = await App.Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        Assert.Empty(await client.TakeJobs());
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsync($"/api/devices/workflows/{flow}/run", null).Status());
    }

    [Fact]
    public async Task Only_a_workflow_s_own_computers_that_match_start_it()
    {
        var admin = await App.SignedIn();
        var restart = await admin.AddJob("Restart it", new { kind = "restart" });
        var nowhere = await admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "Shops",
            on = true,
            when = "approved",
            jobs = new[] { restart },
        });
        Assert.Equal("Add at least one computer or group.", await nowhere.Error());

        var scan = await admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "Shops",
            on = true,
            when = "schedule",
            all = true,
            jobs = new[] { restart },
        });
        Assert.Equal("Select what starts the workflow.", await scan.Error());

        await admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "Shops",
            on = true,
            when = "approved",
            groups = new[] { "workstations" },
            @if = "name",
            ifText = "shop-*",
            jobs = new[] { restart },
        }).Id();
        Assert.Equal(
            "Workstations named shop-*",
            Assert.Single((await admin.GetJson("/api/devices/workflows")).EnumerateArray()).Text("where"));

        foreach (var (name, gets) in new[] { ("SHOP-1", 1), ("OFFICE-1", 0) })
        {
            var (id, client) = await App.Join(name);
            await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
            Assert.Equal(gets, (await client.TakeJobs()).Count);
        }
    }

    [Fact]
    public async Task Low_disk_space_starts_its_workflow_when_the_drive_drops_below_and_not_again_while_it_stays_there()
    {
        var admin = await App.Admin();
        var (_, client) = await App.Join();
        await admin.AddWorkflow("Clean up", "disk", on: true, new
        {
            kind = "script",
            pick = await Script(admin, "Clear temp", "del /q %TEMP%\\*"),
        });
        static object Disk(long free) => new { disks = new[] { new { name = "C:", total = 100L, free } } };

        await client.PostAsJsonAsync("/api/clients/inventory", Disk(50)).Ok();
        Assert.Empty(await Jobs(admin));

        await client.PostAsJsonAsync("/api/clients/inventory", Disk(5)).Ok();
        Assert.Single(await Jobs(admin));

        App.Clock.Advance(TimeSpan.FromHours(1));
        await client.PostAsJsonAsync("/api/clients/inventory", Disk(4)).Ok();
        Assert.Single(await Jobs(await App.Admin()));
    }

    [Fact]
    public async Task An_inventory_with_empty_entries_in_its_lists_keeps_the_rest()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();

        var full = await client.PostAsJsonAsync("/api/clients/inventory", new
        {
            serial = "S-1",
            disks = new object?[] { null, new { name = "C:", total = 100L, free = 50L } },
            software = new object?[] { null, new { name = "Contoso VPN", version = "1.0" } },
            updates = new object?[] { null },
            missing = new object?[] { null },
            admins = new object?[] { null },
            locals = new object?[] { null },
            printers = new object?[] { null },
            printerDrivers = new object?[] { null },
            nics = new object?[] { null },
            history = new object?[] { null },
        });
        var checkIn = await client.PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = "SHOP-PC",
            os = "Windows 11 Pro",
            version = "1.1.168",
            problems = new object?[] { null, new { area = "update", message = "Could not install the update", count = 1 } },
            disks = new object?[] { null, new { name = "C:", total = 100L, free = 40L } },
        });

        full.EnsureSuccessStatusCode();
        checkIn.EnsureSuccessStatusCode();
        var saved = await admin.GetStringAsync($"/api/clients/{id}/inventory");
        Assert.Contains("Contoso VPN", saved);
        Assert.Equal(40, Assert.Single(App.Services.GetRequiredService<Inventories>().Get(id)!.Disks).Free);
        Assert.Single(App.Services.GetRequiredService<Clients>().Find(id)!.Problems!);
    }

    [Fact]
    public async Task A_job_whose_result_has_an_empty_step_failed()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();
        var job = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "script",
            clients = new[] { id },
            script = await Script(admin),
        }).Id();
        await client.TakeJobs();

        var done = await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job, steps = new object?[] { null } });

        done.EnsureSuccessStatusCode();
        var target = App.Services.GetRequiredService<DeviceJobs>().Read(jobs => jobs.Single(ran => ran.Id == job).Targets.Single());
        Assert.Equal(DeviceJobs.Failed, target.State);
        Assert.Equal("The job stopped before all steps completed.", target.Problem);
    }

    [Fact]
    public async Task A_workflow_can_only_run_jobs_its_maker_may_run_by_hand_and_run_now_takes_confirming()
    {
        var admin = await App.Admin();
        var (id, _) = await App.Join();
        var script = await Script(admin);
        var patch = await admin.AddWorkflow("Patch", "updates", on: false, new { kind = "updates" });
        var flush = await admin.AddJob("Flush DNS", new { kind = "script", pick = script });
        var restart = await admin.AddJob("Restart it", new { kind = "restart" });

        // A role with workflows and restarts, but not scripts.
        var role = await admin.AddRole("Patchers", TestPeople.Everywhere, ["seats.view", "seats.actions", "seats.workflows"]);
        var pat = await admin.AddPerson("pat", role);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            await pat.PostAsJsonAsync("/api/devices/workflows", new
            {
                name = "Sneaky",
                on = true,
                when = "online",
                all = true,
                jobs = new[] { flush },
            }).Status());

        await pat.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "Restarts",
            on = true,
            when = "restart",
            all = true,
            jobs = new[] { restart },
        }).Id();

        // The page offers the same person only the jobs whose steps they may run.
        var offered = (await pat.GetJson("/api/devices/workflows/catalog")).Items("jobs").Select(j => j.Text("name")).ToList();
        Assert.Contains("Restart it", offered);
        Assert.DoesNotContain("Flush DNS", offered);

        // Run now starts it on every approved computer it fits, by the person who clicked.
        await App.Later(admin, 11);
        Assert.Equal(HttpStatusCode.Forbidden, await admin.PostAsync($"/api/devices/workflows/{patch}/run", null).Status());

        await admin.Confirm("correct horse");
        await admin.PostAsync($"/api/devices/workflows/{patch}/run", null).Ok();
        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("admin", job.Text("by"));
        Assert.Equal(id, (await admin.GetJson($"/api/devices/jobs/{job.Text("id")}")).GetProperty("targets")[0].Text("client"));
    }

    private static async Task<List<JsonElement>> Apps(HttpClient admin) => [.. (await admin.GetJson("/api/devices/apps")).EnumerateArray()];

    private static JsonElement AppOf(List<JsonElement> apps, string id) => apps.Single(a => a.Text("id") == id);

    [Fact]
    public async Task Installs_lists_the_apps_with_the_computers_that_have_each_by_its_name_under_Installed_apps()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();
        var software = new[]
        {
            new { name = "Microsoft Visual Studio Code", version = "1.146.0" },
            new { name = "Git", version = "2.56.0" },
            new { name = "GitHub Copilot CLI", version = "1.0" },
            new { name = "7-Zip 26.06 (x64)", version = "26.06" },
        };
        await client.PostAsJsonAsync("/api/clients/inventory", new { software }).Ok();

        var apps = await Apps(admin);
        var code = AppOf(apps, "builtin-vscode");
        Assert.Equal("Microsoft.VisualStudioCode", code.Text("winget"));
        Assert.Equal("anthropic.claude-code", Assert.Single(code.Items("extensions")).Text("id"));

        var on = Assert.Single(code.Items("on"));
        Assert.Equal(id, on.Text("id"));
        Assert.Equal("1.146.0", on.Text("version"));
        Assert.Single(AppOf(apps, "builtin-git").Items("on"));
        Assert.Single(AppOf(apps, "builtin-7zip").Items("on"));
        Assert.Empty(AppOf(apps, "builtin-github-cli").Items("on")); // GitHub Copilot CLI isn't GitHub CLI
        Assert.Empty(AppOf(apps, "builtin-chrome").Items("on"));

        // A new inventory is looked at again.
        await client.PostAsJsonAsync("/api/clients/inventory", new
        {
            software = new[] { new { name = "Google Chrome", version = "157.0" } },
        }).Ok();
        apps = await Apps(admin);
        Assert.Single(AppOf(apps, "builtin-chrome").Items("on"));
        Assert.Empty(AppOf(apps, "builtin-vscode").Items("on"));
    }

    [Fact]
    public async Task An_install_goes_out_as_a_job_with_a_step_for_each_app_and_VS_Code_brings_Claude_Code()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();

        await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "install",
            apps = new[] { "builtin-vscode", "builtin-7zip" },
            clients = new[] { id },
        }).Id();

        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("install", job.Text("kind"));
        Assert.Equal("Install Visual Studio Code, 7-Zip", job.Text("title"));

        var steps = Assert.Single(await client.TakeJobs()).Items("steps").Select(s => s.Text("text")).ToList();
        Assert.Equal(2, steps.Count);
        Assert.Contains("$id = 'Microsoft.VisualStudioCode'", steps[0]);
        Assert.Contains("install --id $id --exact --source winget --scope machine --silent", steps[0]);

        // The extension goes in as each person, by VS Code's own command.
        Assert.Contains("$extensions = @('anthropic.claude-code')", steps[0]);
        Assert.Contains("--install-extension $e", steps[0]);
        Assert.Contains("$id = '7zip.7zip'", steps[1]);
        Assert.DoesNotContain("install-extension", steps[1]);
        Assert.DoesNotContain("{{", steps[0]);

        // What runs is there to read before anything is installed.
        var script = await admin.GetJson("/api/devices/apps/builtin-vscode/script");
        Assert.Equal(steps[0], script.Text("text"));

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/run", new
            {
                kind = "install",
                apps = new[] { "builtin-nothing" },
                clients = new[] { id },
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", clients = new[] { id } }).Status());
    }

    [Fact]
    public async Task Installing_takes_its_own_right_and_confirming_who_you_are()
    {
        var admin = await App.SignedIn(confirmed: false);
        await admin.LetComputersIn();
        var (id, _) = await App.Join();
        var run = new { kind = "install", apps = new[] { "builtin-vscode" }, clients = new[] { id } };

        Assert.Equal("code", (await admin.PostAsJsonAsync("/api/devices/run", run).Refusal()).Text("confirm")); // MFA is on for everyone

        await admin.Confirm("correct horse");

        // Restarting and updating computers doesn't come with installing apps.
        var role = await admin.AddRole("Patchers", TestPeople.Everywhere, ["seats.view", "seats.actions", "seats.workflows"]);
        var pat = await admin.AddPerson("pat", role);
        Assert.Equal(HttpStatusCode.Forbidden, await pat.PostAsJsonAsync("/api/devices/run", run).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await pat.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await pat.PostAsJsonAsync("/api/devices/workflows", new
            {
                name = "Sneaky",
                on = true,
                when = "online",
                all = true,
                jobs = new[] { await admin.AddJob("VS Code", new { kind = "install", pick = "builtin-vscode" }) },
            }).Status());

        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Patchers",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "seats.actions", "seats.workflows", "seats.installs" },
            levels = TestPeople.Everywhere,
        }).Ok();
        await pat.PostAsJsonAsync("/api/devices/run", run).Id();
    }

    [Fact]
    public async Task An_app_added_by_its_winget_ID_is_checked_and_goes_into_the_script_as_a_quoted_string()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();

        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new
            {
                name = "Bad",
                winget = "Vendor.App'; Remove-Item C:\\ -Recurse",
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Bad", winget = "NoDots" }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new { name = "", winget = "Vendor.App" }).Status());

        var again = await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Chrome again", winget = "google.chrome" });
        Assert.Contains("Google Chrome already uses the winget ID", await again.Error());

        var mine = await admin.PostAsJsonAsync("/api/devices/apps", new
        {
            name = "Sam's player",
            winget = "OBSProject.OBSStudio",
            category = "Media",
            shows = "OBS Studio",
        }).Id();
        await client.PostAsJsonAsync("/api/clients/inventory", new { software = new[] { new { name = "OBS Studio 33.0.0" } } }).Ok();
        var listed = AppOf(await Apps(admin), mine);
        Assert.False(listed.Is("builtIn"));
        Assert.Equal("Media", listed.Text("category"));
        Assert.Single(listed.Items("on"));

        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", apps = new[] { mine }, clients = new[] { id } }).Id();
        var text = Assert.Single(Assert.Single(await client.TakeJobs()).Items("steps")).Text("text");
        Assert.Contains("$id = 'OBSProject.OBSStudio'", text);
        Assert.Contains("$name = 'Sam''s player'", text);

        // A job can install it, and then it can't be deleted from under the job.
        await admin.AddJob("New computer", new { kind = "install", pick = mine }, new { kind = "install", pick = "builtin-vscode" });
        var held = await admin.PostAsync($"/api/devices/apps/{mine}/delete", null);
        Assert.Equal(HttpStatusCode.BadRequest, held.StatusCode);
        Assert.Contains("New computer", await held.Error());
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsync("/api/devices/apps/builtin-vscode/delete", null).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new
            {
                id = "builtin-vscode",
                name = "Mine now",
                winget = "Evil.App",
            }).Status());
    }

    [Fact]
    public async Task A_software_group_keeps_its_packages_in_order_and_a_deleted_package_leaves_it()
    {
        var admin = await App.Admin();
        var mine = await admin.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }).Id();
        async Task<List<JsonElement>> Groups() => [.. (await admin.GetJson("/api/devices/swgroups")).EnumerateArray()];
        static string[] Order(JsonElement group) => [.. group.Items("apps").Select(a => a.GetString()!)];

        // A name, and between one and 20 packages that exist.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "", apps = new[] { "builtin-7zip" } }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Help desk", apps = Array.Empty<string>() }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/swgroups", new
            {
                name = "Help desk",
                apps = new[] { "builtin-7zip", "nothing-here" },
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/swgroups", new
            {
                name = "Too many",
                apps = BuiltInApps.All.Take(21).Select(a => a.Id),
            }).Status());

        // The order is kept as given, once each, and two groups can't share a name.
        var help = await admin.PostAsJsonAsync("/api/devices/swgroups", new
        {
            name = "Help desk",
            about = "Tools for the help desk.",
            apps = new[] { "builtin-putty", mine, "builtin-7zip", "builtin-putty" },
        }).Id();
        var same = await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "help DESK", apps = new[] { "builtin-7zip" } });
        Assert.Contains("already exists", await same.Error());

        var group = Assert.Single(await Groups());
        Assert.Equal(new[] { "builtin-putty", mine, "builtin-7zip" }, Order(group));
        Assert.Equal("Tools for the help desk.", group.Text("about"));

        await admin.PostAsJsonAsync("/api/devices/swgroups", new
        {
            id = help,
            name = "Help desk",
            apps = new[] { "builtin-7zip", "builtin-putty", mine },
        }).Id();
        Assert.Equal(new[] { "builtin-7zip", "builtin-putty", mine }, Order(Assert.Single(await Groups())));

        // A deleted package leaves the group; a deleted group leaves its packages in Software.
        await admin.PostAsync($"/api/devices/apps/{mine}/delete", null).Ok();
        Assert.Equal(new[] { "builtin-7zip", "builtin-putty" }, Order(Assert.Single(await Groups())));

        await admin.PostAsync($"/api/devices/swgroups/{help}/delete", null).Ok();
        Assert.Empty(await Groups());
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync($"/api/devices/swgroups/{help}/delete", null).Status());
        Assert.Contains(await Apps(admin), a => a.Text("id") == "builtin-putty");

        // Software groups come with Install apps.
        var role = await admin.AddRole("Viewers", TestPeople.Everywhere, ["seats.view"]);
        var viv = await admin.AddPerson("viv", role);
        Assert.Equal(HttpStatusCode.Forbidden, await viv.GetAsync("/api/devices/swgroups").Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await viv.PostAsJsonAsync("/api/devices/swgroups", new { name = "Mine", apps = new[] { "builtin-7zip" } }).Status());
    }

    [Fact]
    public async Task An_MSI_package_on_a_share_is_checked_and_its_install_script_copies_runs_and_detects_it()
    {
        var admin = await App.Admin();
        var (id, client) = await App.Join();
        const string code = "{0DC51760-4FB7-41F3-8967-D3DEC9D320EB}";
        object Msi(string path, string? product = code) => new
        {
            name = "FortiClient VPN",
            type = "msi",
            path,
            version = "7.4.1",
            switches = "/qn /norestart TRANSFORMS=Company.mst",
            detect = product is null ? null : new { type = "product", value = product },
            files = new[] { @"\\FS01\Software\FortiClient\Company.mst" },
            steps = new object[]
            {
                new { when = "before", type = "command", text = "taskkill /im FortiClient.exe /f" },
                new { when = "after", type = "powershell", text = "Write-Output 'done'\nexit 0" },
            },
        };

        // The installer is a .msi on a share, and an MSI needs its product code.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"C:\Installers\FortiClientVPN.msi")).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.exe")).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.msi", "not-a-code")).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new
            {
                name = "Bad",
                type = "msi",
                path = @"\\FS01\Software\a.msi",
                detect = new { type = "product", value = code },
                switches = "/qn\r\ndel C:\\",
            }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Bad", type = "zip", path = @"\\FS01\Software\a.zip" }).Status());

        var forti = await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.msi")).Id();
        var listed = AppOf(await Apps(admin), forti);
        Assert.Equal("msi", listed.Text("type"));
        Assert.Equal($"msiexec /x {code} /qn", listed.Text("uninstall")); // made from the product code
        Assert.Equal("msiexec /i \"FortiClientVPN.msi\" /qn /norestart TRANSFORMS=Company.mst", listed.Text("commandLine"));
        Assert.Equal(new[] { 0, 3010, 1641 }, listed.Items("codes").Select(c => c.GetInt32()));

        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", apps = new[] { forti }, clients = new[] { id } }).Id();
        var step = Assert.Single(Assert.Single(await client.TakeJobs()).Items("steps"));
        var text = step.Text("text");
        Assert.Equal(DeviceApps.UsualTimeLimit, step.Number("minutes"));
        Assert.Contains(@"$source = '\\FS01\Software\FortiClient\FortiClientVPN.msi'", text);
        Assert.Contains(@"$files = @('\\FS01\Software\FortiClient\Company.mst')", text);
        Assert.Contains($"(Join-Path $root '{code}')", text); // detected by the product code under Uninstall
        Assert.Contains("'taskkill /im FortiClient.exe /f'", text);
        Assert.Contains("'msiexec /i \"FortiClientVPN.msi\" /qn /norestart TRANSFORMS=Company.mst'", text);
        Assert.Contains("$codes = @(0, 3010, 1641)", text);
        Assert.True(text.IndexOf("taskkill", StringComparison.Ordinal) < text.IndexOf("Installing $name", StringComparison.Ordinal));

        // the PowerShell step comes after
        Assert.True(text.IndexOf("step2.ps1", StringComparison.Ordinal) > text.IndexOf("Installing $name", StringComparison.Ordinal));

        // Changing it to a winget package drops what only a package on a share has.
        await admin.PostAsJsonAsync("/api/devices/apps", new
        {
            id = forti,
            name = "FortiClient VPN",
            type = "winget",
            winget = "Fortinet.FortiClientVPN",
        }).Id();
        listed = AppOf(await Apps(admin), forti);
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("path").ValueKind);
        Assert.Empty(listed.Items("steps"));
    }

    [Fact]
    public async Task An_EXE_or_script_package_needs_a_detection_rule_and_the_right_to_edit_scripts()
    {
        var admin = await App.Admin();
        object Exe(object? detect) => new
        {
            name = "7-Zip 24.09",
            type = "exe",
            path = @"\\FS01\Software\7-Zip\7z2409-x64.exe",
            framework = "nsis",
            switches = "/S",
            detect,
            restart = "never",
        };
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/devices/apps", Exe(null)).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", Exe(new { type = "file", value = "7z.exe" })).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", Exe(new
            {
                type = "file",
                value = @"%ProgramFiles%\7-Zip\7z.exe",
                version = "24.x",
            })).Status());

        var seven = await admin.PostAsJsonAsync("/api/devices/apps", Exe(new
        {
            type = "file",
            value = @"%ProgramFiles%\7-Zip\7z.exe",
            version = "24.9",
        })).Id();
        var script = (await admin.GetJson($"/api/devices/apps/{seven}/script")).Text("text");
        Assert.Contains("[version]'24.9.0.0'", script);
        Assert.Contains("'\"7z2409-x64.exe\" /S'", script);
        Assert.Contains("The restart behavior is Never restart", script);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/apps", new
            {
                name = "Wallpaper",
                type = "script",
                path = @"\\FS01\Software\Set-Wallpaper.ps1",
                detect = new { type = "registry", value = @"HKCU\Software\Contoso" },
            }).Status());

        await admin.PostAsJsonAsync("/api/devices/apps", new
        {
            name = "Wallpaper",
            type = "script",
            path = @"\\FS01\Software\Set-Wallpaper.ps1",
            detect = new { type = "registry", value = @"HKLM\SOFTWARE\Contoso\Wallpaper" },
        }).Id();

        // Someone who can install apps but not edit scripts can add a winget package, but not one with command lines of its own, nor change one.
        var role = await admin.AddRole("Installers", TestPeople.Everywhere, ["seats.view", "seats.installs"]);
        var ina = await admin.AddPerson("ina", role);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await ina.PostAsJsonAsync("/api/devices/apps", Exe(new { type = "file", value = @"C:\x.exe" })).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await ina.PostAsJsonAsync("/api/devices/apps", new
            {
                id = seven,
                name = "7-Zip 24.09",
                type = "winget",
                winget = "7zip.7zip.Mine",
            }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await ina.PostAsJsonAsync("/api/devices/apps/read", new { path = @"\\FS01\Software\a.msi" }).Status());

        await ina.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }).Id();
    }

    [Fact]
    public async Task A_workflow_installs_apps_when_a_computer_is_approved()
    {
        var admin = await App.SignedIn();
        await admin.AddWorkflow("Developer PC", "approved", on: true, new { kind = "install", pick = "builtin-vscode" }, new
        {
            kind = "install",
            pick = "builtin-git",
        });
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/workflows", new
            {
                name = "Nothing",
                on = true,
                when = "approved",
                all = true,
                jobs = new[] { "gone" },
            }).Status());

        var (id, client) = await App.Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();

        var steps = Assert.Single(await client.TakeJobs()).Items("steps");
        Assert.Equal(2, steps.Count);
        Assert.Contains("'Microsoft.VisualStudioCode'", steps[0].Text("text"));
        Assert.Contains("'Git.Git'", steps[1].Text("text"));
        Assert.Equal("Developer PC", Assert.Single(AppOf(await Apps(admin), "builtin-git").Items("jobs")).GetString());
    }
}
