using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Scripts, jobs and workflows on Devices computers: who can run what, how a job reaches its computer, and what starts a workflow.</summary>
public sealed class DevicesTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-devices-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public DevicesTests()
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

    private static async Task<string> Id(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    /// <summary>An administrator who has just confirmed who they are, with computers joining without approval.</summary>
    private async Task<HttpClient> Admin(bool approve = false)
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        return admin;
    }

    /// <summary>Advances the clock with the page open so its session stays alive: a session ends 5 minutes after its page was last heard from.</summary>
    private async Task Later(HttpClient page, int minutes)
    {
        for (; minutes > 0; minutes -= 2)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(Math.Min(2, minutes)));
            (await page.GetAsync("/api/confirm")).EnsureSuccessStatusCode();
        }
    }

    /// <summary>A computer's client: joined, and signing what it sends.</summary>
    private async Task<(string Id, HttpClient Client)> Computer(string computer = "SHOP-PC")
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version = "1.1.168" }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{j.GetProperty("id").GetString()}:{j.GetProperty("secret").GetString()}");
        return (j.GetProperty("id").GetString()!, client);
    }

    private static async Task<List<JsonElement>> Take(HttpClient client) =>
        [.. (await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray()];

    private static async Task<List<JsonElement>> Jobs(HttpClient admin) => [.. (await admin.GetFromJsonAsync<JsonElement>("/api/devices/jobs")).EnumerateArray()];

    private static async Task<string> Script(HttpClient admin, string name = "Flush DNS", string text = "ipconfig /flushdns") =>
        await Id(await admin.PostAsJsonAsync("/api/devices/scripts", new { name, language = "cmd", text, minutes = 5 }));

    [Fact]
    public async Task Built_in_scripts_are_in_the_library_to_run_but_not_to_change()
    {
        var admin = await Admin();
        var (id, client) = await Computer();

        var all = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/scripts")).EnumerateArray().ToList();
        var queue = all.Single(s => s.GetProperty("id").GetString() == "builtin-clear-print-queue");
        var ran = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "script", clients = new[] { id }, script = "builtin-clear-print-queue" }));
        var change = await admin.PostAsJsonAsync("/api/devices/scripts", new { id = "builtin-flush-dns", name = "Flush DNS", language = "cmd", text = "del C:\\*", minutes = 5 });
        var delete = await admin.PostAsync("/api/devices/scripts/builtin-flush-dns/delete", null);
        var taken = await Take(client);

        Assert.True(queue.GetProperty("builtIn").GetBoolean());
        Assert.True(all.Count(s => s.GetProperty("builtIn").GetBoolean()) >= 10);
        Assert.Contains("Stop-Service -Name Spooler", taken.Single(j => j.GetProperty("id").GetString() == ran).GetProperty("steps")[0].GetProperty("text").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.Equal("ipconfig /flushdns\r\n", app.Services.GetRequiredService<DeviceScripts>().Find("builtin-flush-dns")!.Text);
    }

    [Fact]
    public async Task A_printer_goes_out_as_a_job_with_what_was_typed_checked_and_quoted()
    {
        var admin = await Admin();
        var (id, client) = await Computer();

        var ipp = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "printer", clients = new[] { id }, printer = new { action = "add", way = "ipp", name = "Bob's printer", address = "192.168.3.20" } }));
        var share = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "printer", clients = new[] { id }, printer = new { action = "add", way = "share", share = @"\\dc01\Office" } }));
        var badShare = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "printer", clients = new[] { id }, printer = new { action = "add", way = "share", share = "dc01; Remove-Item" } });
        var badHost = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "printer", clients = new[] { id }, printer = new { action = "add", way = "tcpip", name = "X", address = "1.2.3.4; calc", driver = "Generic / Text Only" } });
        var noDriver = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "printer", clients = new[] { id }, printer = new { action = "add", way = "lpr", name = "X", address = "printer.amw.com", queue = "lp" } });
        var taken = await Take(client);
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();

        var first = taken.Single(j => j.GetProperty("id").GetString() == ipp).GetProperty("steps")[0].GetProperty("text").GetString()!;
        Assert.Contains("-IppURL 'http://192.168.3.20:631/ipp/print'", first);
        Assert.Contains("$name = 'Bob''s printer'", first); // a quote in the name stays inside the string
        Assert.Contains("/ga", taken.Single(j => j.GetProperty("id").GetString() == share).GetProperty("steps")[0].GetProperty("text").GetString()!);
        Assert.Equal(HttpStatusCode.BadRequest, badShare.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badHost.StatusCode);
        Assert.Contains("driver", await noDriver.Content.ReadAsStringAsync());
        Assert.Contains("Add the printer Bob's printer on SHOP-PC", log.Replace("\\u0027", "'"));
    }

    [Fact]
    public async Task Update_the_client_clears_the_wait_and_restarts_it_from_outside_the_job()
    {
        var admin = await Admin();
        var (id, client) = await Computer();
        var job = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "client", clients = new[] { id } }));
        var text = (await Take(client)).Single(j => j.GetProperty("id").GetString() == job).GetProperty("steps")[0].GetProperty("text").GetString()!;
        Assert.Contains("last-update.txt", text);
        Assert.Contains("net stop RabbidLabClient & net start RabbidLabClient", text);
        Assert.Contains("Start-Process", text); // the restart runs outside the job, so stopping the service doesn't stop it
        Assert.Contains("Updated the client on SHOP-PC", await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Lock_sign_out_shut_down_and_a_message_go_out_as_jobs_that_are_for_now()
    {
        var admin = await Admin();
        var (id, client) = await Computer();

        var locked = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "lock", clients = new[] { id } }));
        await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "signout", clients = new[] { id } }));
        var warned = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "shutdown", clients = new[] { id } }));
        var atOnce = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "shutdown", clients = new[] { id }, timer = 0 }));
        var restarted = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id }, timer = 120 }));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id }, timer = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id }, timer = 1441 })).StatusCode);
        var said = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "message", clients = new[] { id }, text = "Bob's \"server\" restarts at 6.\r\nSave your work." }));
        var empty = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "message", clients = new[] { id }, text = "  " });
        var tooLong = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "message", clients = new[] { id }, text = new string('x', 251) });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

        var taken = await Take(client);
        Assert.Equal(6, taken.Count);
        string Text(string job) => taken.Single(j => j.GetProperty("id").GetString() == job).GetProperty("steps")[0].GetProperty("text").GetString()!;
        Assert.Contains("tsdiscon.exe", Text(locked));
        Assert.Contains("shutdown.exe /s /t 300", Text(warned));
        Assert.Contains("shutdown.exe /s /f /t 5 /d", Text(atOnce));
        Assert.Contains("shutdown.exe /r /t 7200 /c \"Your administrator is restarting this computer in 2 hours. Save your work.\" /d", Text(restarted));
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
        var (late, _) = await Computer("LATE-PC");
        var later = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "lock", clients = new[] { late } }));
        // A restart with no warning is for now too; one on a timer waits for the computer.
        var restartNow = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { late }, timer = 0 }));
        var restartLater = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { late } }));
        await Later(admin, 16);
        app.Services.GetRequiredService<DeviceJobs>().Sweep();
        async Task<string?> State(string of) => (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{of}")).GetProperty("targets")[0].GetProperty("state").GetString();
        Assert.Equal("expired", await State(later));
        Assert.Equal("expired", await State(restartNow));
        Assert.Equal("waiting", await State(restartLater));
    }

    [Fact]
    public async Task Running_a_script_takes_the_right_to_and_confirming_who_you_are()
    {
        var admin = await app.SignedIn(confirmed: false);
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        var (id, _) = await Computer();
        var run = new { kind = "script", clients = new[] { id }, language = "powershell", text = "Get-Date" };

        // Signed in isn't enough: the page is told what to ask for.
        var first = await admin.PostAsJsonAsync("/api/devices/run", run);
        Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        Assert.Equal("code", (await Json(first)).GetProperty("confirm").GetString()); // MFA is on for everyone
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/confirm", new { password = "wrong" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/devices/run", run)).StatusCode);
        await TestApp.Confirm(admin, "correct horse");
        await Id(await admin.PostAsJsonAsync("/api/devices/run", run));

        // Ten minutes later it's asked again.
        await Later(admin, 11);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/devices/run", run)).StatusCode);

        // Someone whose roles don't allow it gets nowhere, confirmed or not.
        app.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = app.Page();
        (await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(user, "user password");
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/devices/run", run)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/devices/jobs")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/devices/scripts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/devices/scripts", new { name = "x", language = "cmd", text = "ver" })).StatusCode);
    }

    [Fact]
    public async Task With_MFA_on_the_confirmation_is_a_code_from_the_app()
    {
        var admin = await app.SignedIn(confirmed: false); // MFA is on for everyone, set up at this first sign-in

        Assert.Equal("code", (await admin.GetFromJsonAsync<JsonElement>("/api/confirm")).GetProperty("method").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/confirm", new { password = "correct horse" })).StatusCode); // the password isn't asked for any more
        (await admin.PostAsJsonAsync("/api/confirm", new { code = app.MfaCode("admin") })).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.String, (await admin.GetFromJsonAsync<JsonElement>("/api/confirm")).GetProperty("until").ValueKind);
    }

    [Fact]
    public async Task A_job_is_handed_to_its_computer_once_and_keeps_what_each_step_wrote()
    {
        var admin = await Admin();
        var (id, client) = await Computer();
        var script = await Script(admin);
        var job = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "script", clients = new[] { id }, script }));

        // The client's open request is told jobs wait, and it takes them.
        var order = await Json(await client.PostAsync("/api/clients/next?jobs=1", null));
        Assert.Equal("jobs", order.GetProperty("action").GetString());
        var taken = await Take(client);
        Assert.Equal(job, Assert.Single(taken).GetProperty("id").GetString());
        var step = Assert.Single(taken[0].GetProperty("steps").EnumerateArray());
        Assert.Equal("cmd", step.GetProperty("language").GetString());
        Assert.Equal("ipconfig /flushdns\r\n", step.GetProperty("text").GetString());
        Assert.Empty(await Take(client));
        Assert.False(app.Services.GetRequiredService<DeviceJobs>().Waits(id));
        Assert.Equal(1, (await Jobs(admin))[0].GetProperty("states").GetProperty("running").GetInt32());

        // Its answer: the job is done, and the output can be read.
        (await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job, steps = new[] { new { exit = 0, output = "Successfully flushed the DNS Resolver Cache.", seconds = 0.4 } } })).EnsureSuccessStatusCode();
        var detail = await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{job}");
        Assert.Equal("done", detail.GetProperty("targets")[0].GetProperty("state").GetString());
        Assert.Equal("ipconfig /flushdns\r\n", detail.GetProperty("steps")[0].GetProperty("text").GetString());
        Assert.Equal("Successfully flushed the DNS Resolver Cache.", (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{job}/output/{id}")).GetProperty("output")[0].GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job })).StatusCode); // answered once

        // Who ran what is in the activity log, with the script's SHA-256.
        var ran = (await admin.GetFromJsonAsync<JsonElement>("/api/activity")).EnumerateArray().First(e => e.GetProperty("action").GetString() == "job.run");
        Assert.Equal("Ran the script Flush DNS on SHOP-PC", ran.GetProperty("title").GetString());
        Assert.Contains("SHA-256", ran.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_failed_step_a_refusal_and_another_computers_answer_each_show_as_what_they_are()
    {
        var admin = await Admin();
        var (one, first) = await Computer("ONE");
        var (two, second) = await Computer("TWO");
        var job = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "updates", clients = new[] { one, two } }));
        Assert.Single(await Take(first));
        Assert.Single(await Take(second));

        (await first.PostAsJsonAsync("/api/clients/jobs/done", new { id = job, steps = new[] { new { exit = 1, output = "Failed (0x80240017)", seconds = 9 } } })).EnsureSuccessStatusCode();
        (await second.PostAsJsonAsync("/api/clients/jobs/done", new { id = job, refused = true, problem = "Scripts and actions are disabled by Group Policy on TWO." })).EnsureSuccessStatusCode();

        var targets = (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{job}")).GetProperty("targets").EnumerateArray().ToDictionary(t => t.GetProperty("computer").GetString()!);
        Assert.Equal("failed", targets["ONE"].GetProperty("state").GetString());
        Assert.Equal("Install Windows updates failed with exit code 1.", targets["ONE"].GetProperty("problem").GetString());
        Assert.Equal("refused", targets["TWO"].GetProperty("state").GetString());
        Assert.Equal("refused", (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs?client={two}"))[0].GetProperty("state").GetString());
    }

    [Fact]
    public async Task More_than_ten_computers_takes_typing_how_many()
    {
        var admin = await Admin();
        List<string> ids = [];
        for (var i = 1; i <= 11; i++)
        {
            ids.Add((await Computer($"PC-{i:00}")).Id);
        }
        var held = await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = ids });
        Assert.Equal(HttpStatusCode.BadRequest, held.StatusCode);
        Assert.Equal(11, (await Json(held)).GetProperty("count").GetInt32());
        Assert.Empty(await Jobs(admin));

        await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = ids, count = 11 }));
        Assert.Equal(11, Assert.Single(await Jobs(admin)).GetProperty("computers").GetInt32());
    }

    [Fact]
    public async Task A_job_nobody_takes_expires_one_never_answered_is_given_up_on_and_waiting_ones_can_be_cancelled()
    {
        var admin = await Admin();
        var (id, client) = await Computer();
        var jobs = app.Services.GetRequiredService<DeviceJobs>();
        async Task<string?> State(string job) => (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{job}")).GetProperty("targets")[0].GetProperty("state").GetString();

        var cancelled = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id } }));
        Assert.Equal(1, (await Json(await admin.PostAsync($"/api/devices/jobs/{cancelled}/cancel", null))).GetProperty("cancelled").GetInt32());
        Assert.Equal("cancelled", await State(cancelled));
        Assert.Empty(await Take(client));

        var late = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id } }));
        app.Clock.Advance(TimeSpan.FromHours(25));
        jobs.Sweep();
        admin = await Admin(); // a day on, signed in again
        Assert.Equal("expired", await State(late));
        Assert.Empty(await Take(client));

        var silent = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { id } }));
        Assert.Single(await Take(client));
        await Later(admin, 5);
        jobs.Sweep();
        Assert.Equal("running", await State(silent));
        await Later(admin, 10); // its two minutes and the ten of grace are up
        jobs.Sweep();
        Assert.Equal("noanswer", await State(silent));
    }

    [Fact]
    public async Task A_workflow_runs_its_jobs_in_order_when_a_computer_is_approved()
    {
        var admin = await Admin(approve: true);
        var script = await Script(admin, "Install Chrome", "winget install Google.Chrome");
        var chrome = await TestApp.Job(admin, "Chrome", new { kind = "script", pick = script });
        var patch = await TestApp.Job(admin, "Patch", new { kind = "updates" }, new { kind = "restart", pick = "pending" });
        await Id(await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "New computer", on = true, when = "approved", all = true, jobs = new[] { chrome, patch } }));
        await TestApp.Flow(admin, "Off", "approved", on: false, new { kind = "restart" });

        var (id, client) = await Computer();
        Assert.Empty(await Jobs(admin)); // waiting for approval
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();

        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("New computer", job.GetProperty("title").GetString());
        var steps = Assert.Single(await Take(client)).GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(3, steps.Count);
        Assert.Equal("winget install Google.Chrome\r\n", steps[0].GetProperty("text").GetString());
        Assert.Contains("Microsoft.Update.Session", steps[1].GetProperty("text").GetString());

        // A script a job runs can't be deleted from under it, and neither can a job a workflow runs.
        var delete = await admin.PostAsync($"/api/devices/scripts/{script}/delete", null);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.Contains("The job Chrome", (await Json(delete)).GetProperty("error").GetString());
        Assert.Contains("The workflow New computer", (await Json(await admin.PostAsJsonAsync("/api/jobs/delete", new { ids = new[] { chrome } }))).GetProperty("error").GetString());
        var listed = (await admin.GetFromJsonAsync<JsonElement>("/api/jobs")).GetProperty("jobs").EnumerateArray().Single(j => j.GetProperty("id").GetString() == chrome);
        Assert.Equal("New computer", Assert.Single(listed.GetProperty("workflows").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal("No computers", listed.GetProperty("where").GetString()); // only the workflow runs it
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/jobs/{chrome}/run", null)).StatusCode);
    }

    [Fact]
    public async Task A_draft_changes_nothing_computers_run_until_it_is_published()
    {
        var admin = await Admin(approve: true);
        var script = await Script(admin, "Install Chrome", "winget install Google.Chrome");
        var (restart, chrome) = (await TestApp.Job(admin, "Restart it", new { kind = "restart", pick = "always" }), await TestApp.Job(admin, "Chrome", new { kind = "script", pick = script }));
        var flow = await Id(await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "New computer", on = true, when = "approved", publish = true, all = true, jobs = new[] { restart } }));
        var change = new { id = flow, name = "New computer", on = true, when = "approved", publish = false, all = true, jobs = new[] { chrome, restart } };
        Assert.False((await Json(await admin.PostAsJsonAsync("/api/devices/workflows", change))).GetProperty("published").GetBoolean());

        var listed = Assert.Single((await Json(await admin.GetAsync("/api/devices/workflows"))).EnumerateArray());
        Assert.Single(listed.GetProperty("jobs").EnumerateArray());
        Assert.Equal(1, listed.GetProperty("draft").GetProperty("changes").GetInt32()); // one job added
        Assert.Equal(2, listed.GetProperty("draft").GetProperty("jobs").GetArrayLength());

        // Computers still get the published job.
        var (id, client) = await Computer();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        Assert.Single(Assert.Single(await Take(client)).GetProperty("steps").EnumerateArray());

        // The draft can be thrown away, and published.
        (await admin.PostAsync($"/api/devices/workflows/{flow}/discard", null)).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, Assert.Single((await Json(await admin.GetAsync("/api/devices/workflows"))).EnumerateArray()).GetProperty("draft").ValueKind);
        await Id(await admin.PostAsJsonAsync("/api/devices/workflows", change));
        Assert.True((await Json(await admin.PostAsJsonAsync("/api/devices/workflows", new { change.id, change.name, change.on, change.when, change.all, change.jobs, publish = true }))).GetProperty("published").GetBoolean());
        var live = Assert.Single((await Json(await admin.GetAsync("/api/devices/workflows"))).EnumerateArray());
        Assert.Equal(2, live.GetProperty("jobs").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, live.GetProperty("draft").ValueKind);
    }

    [Fact]
    public async Task A_workflow_never_published_runs_nowhere()
    {
        var admin = await Admin(approve: true);
        var restart = await TestApp.Job(admin, "Restart it", new { kind = "restart" });
        var flow = await Id(await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Not yet", on = true, when = "approved", publish = false, all = true, jobs = new[] { restart } }));
        Assert.True(Assert.Single((await Json(await admin.GetAsync("/api/devices/workflows"))).EnumerateArray()).GetProperty("unpublished").GetBoolean());

        var (id, client) = await Computer();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        Assert.Empty(await Take(client));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/devices/workflows/{flow}/run", null)).StatusCode);
    }

    [Fact]
    public async Task Only_a_workflow_s_own_computers_that_match_start_it()
    {
        var admin = await Admin(approve: true);
        var restart = await TestApp.Job(admin, "Restart it", new { kind = "restart" });
        var nowhere = await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Shops", on = true, when = "approved", jobs = new[] { restart } });
        Assert.Equal("Add at least one computer or group.", (await Json(nowhere)).GetProperty("error").GetString());
        var scan = await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Shops", on = true, when = "schedule", all = true, jobs = new[] { restart } });
        Assert.Equal("Select what starts the workflow.", (await Json(scan)).GetProperty("error").GetString());
        await Id(await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Shops", on = true, when = "approved", groups = new[] { "workstations" }, @if = "name", ifText = "shop-*", jobs = new[] { restart } }));
        Assert.Equal("Workstations named shop-*", Assert.Single((await Json(await admin.GetAsync("/api/devices/workflows"))).EnumerateArray()).GetProperty("where").GetString());

        foreach (var (name, gets) in new[] { ("SHOP-1", 1), ("OFFICE-1", 0) })
        {
            var (id, client) = await Computer(name);
            (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
            Assert.Equal(gets, (await Take(client)).Count);
        }
    }

    [Fact]
    public async Task Low_disk_space_starts_its_workflow_when_the_drive_drops_below_and_not_again_while_it_stays_there()
    {
        var admin = await Admin();
        var (_, client) = await Computer();
        await TestApp.Flow(admin, "Clean up", "disk", on: true, new { kind = "script", pick = await Script(admin, "Clear temp", "del /q %TEMP%\\*") });
        static object Disk(long free) => new { disks = new[] { new { name = "C:", total = 100L, free } } };

        (await client.PostAsJsonAsync("/api/clients/inventory", Disk(50))).EnsureSuccessStatusCode();
        Assert.Empty(await Jobs(admin));
        (await client.PostAsJsonAsync("/api/clients/inventory", Disk(5))).EnsureSuccessStatusCode();
        Assert.Single(await Jobs(admin));
        app.Clock.Advance(TimeSpan.FromHours(1));
        (await client.PostAsJsonAsync("/api/clients/inventory", Disk(4))).EnsureSuccessStatusCode();
        Assert.Single(await Jobs(await Admin()));
    }

    [Fact]
    public async Task An_inventory_with_empty_entries_in_its_lists_keeps_the_rest()
    {
        var admin = await Admin();
        var (id, client) = await Computer();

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
        Assert.Equal(40, Assert.Single(app.Services.GetRequiredService<Inventories>().Get(id)!.Disks).Free);
        Assert.Single(app.Services.GetRequiredService<Clients>().Find(id)!.Problems!);
    }

    [Fact]
    public async Task A_job_whose_result_has_an_empty_step_failed()
    {
        var admin = await Admin();
        var (id, client) = await Computer();
        var job = await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "script", clients = new[] { id }, script = await Script(admin) }));
        await Take(client);

        var done = await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job, steps = new object?[] { null } });

        done.EnsureSuccessStatusCode();
        var target = app.Services.GetRequiredService<DeviceJobs>().Read(jobs => jobs.Single(ran => ran.Id == job).Targets.Single());
        Assert.Equal(DeviceJobs.Failed, target.State);
        Assert.Equal("The job stopped before all steps completed.", target.Problem);
    }

    [Fact]
    public async Task A_workflow_can_only_run_jobs_its_maker_may_run_by_hand_and_run_now_takes_confirming()
    {
        var admin = await Admin();
        var (id, _) = await Computer();
        var script = await Script(admin);
        var patch = await TestApp.Flow(admin, "Patch", "updates", on: false, new { kind = "updates" });
        var flush = await TestApp.Job(admin, "Flush DNS", new { kind = "script", pick = script });
        var restart = await TestApp.Job(admin, "Restart it", new { kind = "restart" });

        // A role with workflows and restarts, but not scripts.
        var made = await admin.PostAsJsonAsync("/api/roles", new { name = "Patchers", color = "#5FD4A0" });
        var role = (await Json(made)).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Patchers", color = "#5FD4A0", permissions = new[] { "seats.view", "seats.actions", "seats.workflows" }, levels = TestApp.Everywhere })).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add("pat", "patch password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "pat" })).EnsureSuccessStatusCode();
        var pat = app.Page();
        (await pat.PostAsJsonAsync("/api/signin", new { username = "pat", password = "patch password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(pat, "patch password");

        Assert.Equal(HttpStatusCode.Forbidden, (await pat.PostAsJsonAsync("/api/devices/workflows", new { name = "Sneaky", on = true, when = "online", all = true, jobs = new[] { flush } })).StatusCode);
        await Id(await pat.PostAsJsonAsync("/api/devices/workflows", new { name = "Restarts", on = true, when = "restart", all = true, jobs = new[] { restart } }));
        // The page offers the same person only the jobs whose steps they may run.
        var offered = (await pat.GetFromJsonAsync<JsonElement>("/api/devices/workflows/catalog")).GetProperty("jobs").EnumerateArray().Select(j => j.GetProperty("name").GetString()).ToList();
        Assert.Contains("Restart it", offered);
        Assert.DoesNotContain("Flush DNS", offered);

        // Run now starts it on every approved computer it fits, by the person who clicked.
        await Later(admin, 11);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync($"/api/devices/workflows/{patch}/run", null)).StatusCode);
        await TestApp.Confirm(admin, "correct horse");
        (await admin.PostAsync($"/api/devices/workflows/{patch}/run", null)).EnsureSuccessStatusCode();
        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("admin", job.GetProperty("by").GetString());
        Assert.Equal(id, (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{job.GetProperty("id").GetString()}")).GetProperty("targets")[0].GetProperty("client").GetString());
    }

    private static async Task<List<JsonElement>> Apps(HttpClient admin) => [.. (await admin.GetFromJsonAsync<JsonElement>("/api/devices/apps")).EnumerateArray()];

    private static JsonElement App(List<JsonElement> apps, string id) => apps.Single(a => a.GetProperty("id").GetString() == id);

    [Fact]
    public async Task Installs_lists_the_apps_with_the_computers_that_have_each_by_its_name_under_Installed_apps()
    {
        var admin = await Admin();
        var (id, client) = await Computer();
        var software = new[] { new { name = "Microsoft Visual Studio Code", version = "1.146.0" }, new { name = "Git", version = "2.56.0" }, new { name = "GitHub Copilot CLI", version = "1.0" }, new { name = "7-Zip 26.06 (x64)", version = "26.06" } };
        (await client.PostAsJsonAsync("/api/clients/inventory", new { software })).EnsureSuccessStatusCode();

        var apps = await Apps(admin);
        var code = App(apps, "builtin-vscode");
        Assert.Equal("Microsoft.VisualStudioCode", code.GetProperty("winget").GetString());
        Assert.Equal("anthropic.claude-code", Assert.Single(code.GetProperty("extensions").EnumerateArray()).GetProperty("id").GetString());
        var on = Assert.Single(code.GetProperty("on").EnumerateArray());
        Assert.Equal(id, on.GetProperty("id").GetString());
        Assert.Equal("1.146.0", on.GetProperty("version").GetString());
        Assert.Single(App(apps, "builtin-git").GetProperty("on").EnumerateArray());
        Assert.Single(App(apps, "builtin-7zip").GetProperty("on").EnumerateArray());
        Assert.Empty(App(apps, "builtin-github-cli").GetProperty("on").EnumerateArray()); // GitHub Copilot CLI isn't GitHub CLI
        Assert.Empty(App(apps, "builtin-chrome").GetProperty("on").EnumerateArray());

        // A new inventory is looked at again.
        (await client.PostAsJsonAsync("/api/clients/inventory", new { software = new[] { new { name = "Google Chrome", version = "157.0" } } })).EnsureSuccessStatusCode();
        apps = await Apps(admin);
        Assert.Single(App(apps, "builtin-chrome").GetProperty("on").EnumerateArray());
        Assert.Empty(App(apps, "builtin-vscode").GetProperty("on").EnumerateArray());
    }

    [Fact]
    public async Task An_install_goes_out_as_a_job_with_a_step_for_each_app_and_VS_Code_brings_Claude_Code()
    {
        var admin = await Admin();
        var (id, client) = await Computer();

        await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", apps = new[] { "builtin-vscode", "builtin-7zip" }, clients = new[] { id } }));

        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("install", job.GetProperty("kind").GetString());
        Assert.Equal("Install Visual Studio Code, 7-Zip", job.GetProperty("title").GetString());
        var steps = Assert.Single(await Take(client)).GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("text").GetString()!).ToList();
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
        var script = await admin.GetFromJsonAsync<JsonElement>("/api/devices/apps/builtin-vscode/script");
        Assert.Equal(steps[0], script.GetProperty("text").GetString());

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", apps = new[] { "builtin-nothing" }, clients = new[] { id } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", clients = new[] { id } })).StatusCode);
    }

    [Fact]
    public async Task Installing_takes_its_own_right_and_confirming_who_you_are()
    {
        var admin = await app.SignedIn(confirmed: false);
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        var (id, _) = await Computer();
        var run = new { kind = "install", apps = new[] { "builtin-vscode" }, clients = new[] { id } };

        Assert.Equal("code", (await Json(await admin.PostAsJsonAsync("/api/devices/run", run))).GetProperty("confirm").GetString()); // MFA is on for everyone
        await TestApp.Confirm(admin, "correct horse");

        // Restarting and updating computers doesn't come with installing apps.
        var made = await admin.PostAsJsonAsync("/api/roles", new { name = "Patchers", color = "#5FD4A0" });
        var role = (await Json(made)).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Patchers", color = "#5FD4A0", permissions = new[] { "seats.view", "seats.actions", "seats.workflows" }, levels = TestApp.Everywhere })).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add("pat", "patch password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "pat" })).EnsureSuccessStatusCode();
        var pat = app.Page();
        (await pat.PostAsJsonAsync("/api/signin", new { username = "pat", password = "patch password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(pat, "patch password");
        Assert.Equal(HttpStatusCode.Forbidden, (await pat.PostAsJsonAsync("/api/devices/run", run)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pat.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pat.PostAsJsonAsync("/api/devices/workflows", new { name = "Sneaky", on = true, when = "online", all = true, jobs = new[] { await TestApp.Job(admin, "VS Code", new { kind = "install", pick = "builtin-vscode" }) } })).StatusCode);

        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Patchers", color = "#5FD4A0", permissions = new[] { "seats.view", "seats.actions", "seats.workflows", "seats.installs" }, levels = TestApp.Everywhere })).EnsureSuccessStatusCode();
        await Id(await pat.PostAsJsonAsync("/api/devices/run", run));
    }

    [Fact]
    public async Task An_app_added_by_its_winget_ID_is_checked_and_goes_into_the_script_as_a_quoted_string()
    {
        var admin = await Admin();
        var (id, client) = await Computer();

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Bad", winget = "Vendor.App'; Remove-Item C:\\ -Recurse" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Bad", winget = "NoDots" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", new { name = "", winget = "Vendor.App" })).StatusCode);
        var again = await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Chrome again", winget = "google.chrome" });
        Assert.Contains("Google Chrome already uses the winget ID", (await Json(again)).GetProperty("error").GetString());

        var mine = await Id(await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Sam's player", winget = "OBSProject.OBSStudio", category = "Media", shows = "OBS Studio" }));
        (await client.PostAsJsonAsync("/api/clients/inventory", new { software = new[] { new { name = "OBS Studio 33.0.0" } } })).EnsureSuccessStatusCode();
        var listed = App(await Apps(admin), mine);
        Assert.False(listed.GetProperty("builtIn").GetBoolean());
        Assert.Equal("Media", listed.GetProperty("category").GetString());
        Assert.Single(listed.GetProperty("on").EnumerateArray());

        await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", apps = new[] { mine }, clients = new[] { id } }));
        var text = Assert.Single(Assert.Single(await Take(client)).GetProperty("steps").EnumerateArray()).GetProperty("text").GetString()!;
        Assert.Contains("$id = 'OBSProject.OBSStudio'", text);
        Assert.Contains("$name = 'Sam''s player'", text);

        // A job can install it, and then it can't be deleted from under the job.
        await TestApp.Job(admin, "New computer", new { kind = "install", pick = mine }, new { kind = "install", pick = "builtin-vscode" });
        var held = await admin.PostAsync($"/api/devices/apps/{mine}/delete", null);
        Assert.Equal(HttpStatusCode.BadRequest, held.StatusCode);
        Assert.Contains("New computer", (await Json(held)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/devices/apps/builtin-vscode/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", new { id = "builtin-vscode", name = "Mine now", winget = "Evil.App" })).StatusCode);
    }

    [Fact]
    public async Task A_software_group_keeps_its_packages_in_order_and_a_deleted_package_leaves_it()
    {
        var admin = await Admin();
        var mine = await Id(await admin.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }));
        async Task<List<JsonElement>> Groups() => [.. (await admin.GetFromJsonAsync<JsonElement>("/api/devices/swgroups")).EnumerateArray()];
        static string[] Order(JsonElement g) => [.. g.GetProperty("apps").EnumerateArray().Select(a => a.GetString()!)];

        // A name, and between one and 20 packages that exist.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "", apps = new[] { "builtin-7zip" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Help desk", apps = Array.Empty<string>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Help desk", apps = new[] { "builtin-7zip", "nothing-here" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Too many", apps = BuiltInApps.All.Take(21).Select(a => a.Id) })).StatusCode);

        // The order is kept as given, once each, and two groups can't share a name.
        var help = await Id(await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Help desk", about = "Tools for the help desk.", apps = new[] { "builtin-putty", mine, "builtin-7zip", "builtin-putty" } }));
        var same = await admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "help DESK", apps = new[] { "builtin-7zip" } });
        Assert.Contains("already exists", (await Json(same)).GetProperty("error").GetString());
        var group = Assert.Single(await Groups());
        Assert.Equal(new[] { "builtin-putty", mine, "builtin-7zip" }, Order(group));
        Assert.Equal("Tools for the help desk.", group.GetProperty("about").GetString());
        await Id(await admin.PostAsJsonAsync("/api/devices/swgroups", new { id = help, name = "Help desk", apps = new[] { "builtin-7zip", "builtin-putty", mine } }));
        Assert.Equal(new[] { "builtin-7zip", "builtin-putty", mine }, Order(Assert.Single(await Groups())));

        // A deleted package leaves the group; a deleted group leaves its packages in Software.
        (await admin.PostAsync($"/api/devices/apps/{mine}/delete", null)).EnsureSuccessStatusCode();
        Assert.Equal(new[] { "builtin-7zip", "builtin-putty" }, Order(Assert.Single(await Groups())));
        (await admin.PostAsync($"/api/devices/swgroups/{help}/delete", null)).EnsureSuccessStatusCode();
        Assert.Empty(await Groups());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/devices/swgroups/{help}/delete", null)).StatusCode);
        Assert.Contains(await Apps(admin), a => a.GetProperty("id").GetString() == "builtin-putty");

        // Software groups come with Install apps.
        var made = await admin.PostAsJsonAsync("/api/roles", new { name = "Viewers", color = "#5FD4A0" });
        var role = (await Json(made)).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Viewers", color = "#5FD4A0", permissions = new[] { "seats.view" }, levels = TestApp.Everywhere })).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add("viv", "viewer password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "viv" })).EnsureSuccessStatusCode();
        var viv = app.Page();
        (await viv.PostAsJsonAsync("/api/signin", new { username = "viv", password = "viewer password" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await viv.GetAsync("/api/devices/swgroups")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viv.PostAsJsonAsync("/api/devices/swgroups", new { name = "Mine", apps = new[] { "builtin-7zip" } })).StatusCode);
    }

    [Fact]
    public async Task An_MSI_package_on_a_share_is_checked_and_its_install_script_copies_runs_and_detects_it()
    {
        var admin = await Admin();
        var (id, client) = await Computer();
        const string code = "{0DC51760-4FB7-41F3-8967-D3DEC9D320EB}";
        object Msi(string path, string? product = code) => new
        {
            name = "FortiClient VPN", type = "msi", path, version = "7.4.1", switches = "/qn /norestart TRANSFORMS=Company.mst",
            detect = product is null ? null : new { type = "product", value = product }, files = new[] { @"\\FS01\Software\FortiClient\Company.mst" },
            steps = new object[] { new { when = "before", type = "command", text = "taskkill /im FortiClient.exe /f" }, new { when = "after", type = "powershell", text = "Write-Output 'done'\nexit 0" } },
        };
        // The installer is a .msi on a share, and an MSI needs its product code.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"C:\Installers\FortiClientVPN.msi"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.exe"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.msi", "not-a-code"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Bad", type = "msi", path = @"\\FS01\Software\a.msi", detect = new { type = "product", value = code }, switches = "/qn\r\ndel C:\\" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Bad", type = "zip", path = @"\\FS01\Software\a.zip" })).StatusCode);

        var forti = await Id(await admin.PostAsJsonAsync("/api/devices/apps", Msi(@"\\FS01\Software\FortiClient\FortiClientVPN.msi")));
        var listed = App(await Apps(admin), forti);
        Assert.Equal("msi", listed.GetProperty("type").GetString());
        Assert.Equal($"msiexec /x {code} /qn", listed.GetProperty("uninstall").GetString()); // made from the product code
        Assert.Equal("msiexec /i \"FortiClientVPN.msi\" /qn /norestart TRANSFORMS=Company.mst", listed.GetProperty("commandLine").GetString());
        Assert.Equal(new[] { 0, 3010, 1641 }, listed.GetProperty("codes").EnumerateArray().Select(c => c.GetInt32()));

        await Id(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "install", apps = new[] { forti }, clients = new[] { id } }));
        var step = Assert.Single(Assert.Single(await Take(client)).GetProperty("steps").EnumerateArray());
        var text = step.GetProperty("text").GetString()!;
        Assert.Equal(DeviceApps.UsualTimeLimit, step.GetProperty("minutes").GetInt32());
        Assert.Contains(@"$source = '\\FS01\Software\FortiClient\FortiClientVPN.msi'", text);
        Assert.Contains(@"$files = @('\\FS01\Software\FortiClient\Company.mst')", text);
        Assert.Contains($"(Join-Path $root '{code}')", text); // detected by the product code under Uninstall
        Assert.Contains("'taskkill /im FortiClient.exe /f'", text);
        Assert.Contains("'msiexec /i \"FortiClientVPN.msi\" /qn /norestart TRANSFORMS=Company.mst'", text);
        Assert.Contains("$codes = @(0, 3010, 1641)", text);
        Assert.True(text.IndexOf("taskkill", StringComparison.Ordinal) < text.IndexOf("Installing $name", StringComparison.Ordinal));
        Assert.True(text.IndexOf("step2.ps1", StringComparison.Ordinal) > text.IndexOf("Installing $name", StringComparison.Ordinal)); // the PowerShell step comes after

        // Changing it to a winget package drops what only a package on a share has.
        await Id(await admin.PostAsJsonAsync("/api/devices/apps", new { id = forti, name = "FortiClient VPN", type = "winget", winget = "Fortinet.FortiClientVPN" }));
        listed = App(await Apps(admin), forti);
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("path").ValueKind);
        Assert.Empty(listed.GetProperty("steps").EnumerateArray());
    }

    [Fact]
    public async Task An_EXE_or_script_package_needs_a_detection_rule_and_the_right_to_edit_scripts()
    {
        var admin = await Admin();
        object Exe(object? detect) => new { name = "7-Zip 24.09", type = "exe", path = @"\\FS01\Software\7-Zip\7z2409-x64.exe", framework = "nsis", switches = "/S", detect, restart = "never" };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", Exe(null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", Exe(new { type = "file", value = "7z.exe" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", Exe(new { type = "file", value = @"%ProgramFiles%\7-Zip\7z.exe", version = "24.x" }))).StatusCode);
        var seven = await Id(await admin.PostAsJsonAsync("/api/devices/apps", Exe(new { type = "file", value = @"%ProgramFiles%\7-Zip\7z.exe", version = "24.9" })));
        var script = (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/apps/{seven}/script")).GetProperty("text").GetString()!;
        Assert.Contains("[version]'24.9.0.0'", script);
        Assert.Contains("'\"7z2409-x64.exe\" /S'", script);
        Assert.Contains("The restart behavior is Never restart", script);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Wallpaper", type = "script", path = @"\\FS01\Software\Set-Wallpaper.ps1", detect = new { type = "registry", value = @"HKCU\Software\Contoso" } })).StatusCode);
        await Id(await admin.PostAsJsonAsync("/api/devices/apps", new { name = "Wallpaper", type = "script", path = @"\\FS01\Software\Set-Wallpaper.ps1", detect = new { type = "registry", value = @"HKLM\SOFTWARE\Contoso\Wallpaper" } }));

        // Someone who can install apps but not edit scripts can add a winget package, but not one with command lines of its own, nor change one.
        var made = await admin.PostAsJsonAsync("/api/roles", new { name = "Installers", color = "#5FD4A0" });
        var role = (await Json(made)).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Installers", color = "#5FD4A0", permissions = new[] { "seats.view", "seats.installs" }, levels = TestApp.Everywhere })).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add("ina", "install password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "ina" })).EnsureSuccessStatusCode();
        var ina = app.Page();
        (await ina.PostAsJsonAsync("/api/signin", new { username = "ina", password = "install password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(ina, "install password");
        Assert.Equal(HttpStatusCode.Forbidden, (await ina.PostAsJsonAsync("/api/devices/apps", Exe(new { type = "file", value = @"C:\x.exe" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ina.PostAsJsonAsync("/api/devices/apps", new { id = seven, name = "7-Zip 24.09", type = "winget", winget = "7zip.7zip.Mine" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ina.PostAsJsonAsync("/api/devices/apps/read", new { path = @"\\FS01\Software\a.msi" })).StatusCode);
        await Id(await ina.PostAsJsonAsync("/api/devices/apps", new { name = "OBS Studio", winget = "OBSProject.OBSStudio" }));
    }

    [Fact]
    public async Task A_workflow_installs_apps_when_a_computer_is_approved()
    {
        var admin = await Admin(approve: true);
        await TestApp.Flow(admin, "Developer PC", "approved", on: true, new { kind = "install", pick = "builtin-vscode" }, new { kind = "install", pick = "builtin-git" });
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Nothing", on = true, when = "approved", all = true, jobs = new[] { "gone" } })).StatusCode);

        var (id, client) = await Computer();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();

        var steps = Assert.Single(await Take(client)).GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(2, steps.Count);
        Assert.Contains("'Microsoft.VisualStudioCode'", steps[0].GetProperty("text").GetString());
        Assert.Contains("'Git.Git'", steps[1].GetProperty("text").GetString());
        Assert.Equal("Developer PC", Assert.Single(App(await Apps(admin), "builtin-git").GetProperty("jobs").EnumerateArray()).GetString());
    }
}
