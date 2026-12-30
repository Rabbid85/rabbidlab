using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>what is run on computers, and what comes back</summary>
public sealed class DevicesTests : DevicesTestsBase
{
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

        // it ends up inside a single-quoted string on one line
        Assert.Contains("/TIME:3600 'Bob''s ''server'' restarts at 6. Save your work.'", Text(said));

        var log = (await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync()).Replace("\\u0027", "'");
        Assert.Contains("Locked SHOP-PC", log);
        Assert.Contains("Signed everyone out of SHOP-PC", log);
        Assert.Contains("Shut down SHOP-PC with a timer of 5 minutes", log);
        Assert.Contains("Restarted SHOP-PC with a timer of 2 hours", log);
        Assert.Contains("Shut down SHOP-PC immediately", log);
        Assert.Contains("Sent a message to SHOP-PC", log);

        // an offline computer must not shut down hours later, these expire after 15 minutes
        var (late, _) = await App.Join("LATE-PC");
        var later = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "lock", clients = new[] { late } }).Id();

        // no warning means now, a timer can wait for the computer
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

        // the page is told what to ask for
        var first = await admin.PostAsJsonAsync("/api/devices/run", run);
        Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        Assert.Equal("code", (await first.Refusal()).Text("confirm")); // MFA is on for everyone
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/confirm", new { password = "wrong" }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await admin.PostAsJsonAsync("/api/devices/run", run).Status());

        await admin.Confirm("correct horse");
        await admin.PostAsJsonAsync("/api/devices/run", run).Id();

        await App.Later(admin, 11);
        Assert.Equal(HttpStatusCode.Forbidden, await admin.PostAsJsonAsync("/api/devices/run", run).Status());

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

        // the client's open request says jobs wait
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
}
