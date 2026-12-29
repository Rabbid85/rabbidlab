using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Automation, Queue: what each line says as a job runs, what can be done with it, and who sees it.</summary>
public sealed class QueueTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-queue-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public QueueTests()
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

    private static readonly object[] Refresh = [new { kind = "gpupdate" }];

    private JobRunner Engine => app.Services.GetRequiredService<JobRunner>();

    private JobHistory History => app.Services.GetRequiredService<JobHistory>();

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string Of(JsonElement row, string name) => row.GetProperty(name).GetString() ?? "";

    private static string Can(JsonElement row) => string.Join(" ", row.GetProperty("can").EnumerateArray().Select(x => x.GetString()));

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
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{Of(j, "id")}:{Of(j, "secret")}");
        return (Of(j, "id"), client);
    }

    private static async Task<List<JsonElement>> Take(HttpClient client) => [.. (await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray()];

    private static async Task Report(HttpClient client, JsonElement taken, int exit) =>
        (await client.PostAsJsonAsync("/api/clients/jobs/done", new
        {
            id = Of(taken, "id"), steps = taken.GetProperty("steps").EnumerateArray().Select(_ => new { exit, output = exit == 0 ? "Done." : "It failed.", seconds = 1 }),
        })).EnsureSuccessStatusCode();

    private static async Task<List<JsonElement>> Rows(HttpClient page) => [.. (await page.GetFromJsonAsync<JsonElement>("/api/queue")).GetProperty("rows").EnumerateArray()];

    private static async Task<int> Count(HttpClient page) => (await page.GetFromJsonAsync<JsonElement>("/api/queue/count")).GetProperty("count").GetInt32();

    private static async Task<string> Job(HttpClient page, object job) => Of(await Json(await page.PostAsJsonAsync("/api/jobs", job)), "id");

    private static Task<HttpResponseMessage> Do(HttpClient page, JsonElement row, string act) => page.PostAsJsonAsync($"/api/queue/{Of(row, "id").Replace(':', '/')}/{act}", new { });

    private static Task<JsonElement> Detail(HttpClient page, JsonElement row) => page.GetFromJsonAsync<JsonElement>($"/api/queue/{Of(row, "id").Replace(':', '/')}")!;

    /// <summary>Moves the clock on with the page open, so its session stays alive.</summary>
    private async Task Later(HttpClient page, int minutes)
    {
        for (; minutes > 0; minutes -= 2)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(Math.Min(2, minutes)));
            (await page.GetAsync("/api/confirm")).EnsureSuccessStatusCode();
        }
    }

    private async Task<HttpClient> Pat(HttpClient admin, string[] permissions, Dictionary<string, int> levels)
    {
        app.Services.GetRequiredService<Accounts>().Add("pat", "pat password", Roles.User);
        var role = Of(await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Help desk", color = "#5FD4A0" })), "id");
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Help desk", color = "#5FD4A0", tier = 2, permissions, levels })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "pat" })).EnsureSuccessStatusCode();
        var pat = app.Page();
        (await pat.PostAsJsonAsync("/api/signin", new { username = "pat", password = "pat password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(pat, "pat password");
        return pat;
    }

    [Fact]
    public async Task A_job_goes_from_waiting_to_running_to_failed_and_retry_is_only_for_the_computers_it_failed_on()
    {
        var admin = await Admin();
        var (_, good) = await Computer("SHOP-1");
        var (_, broken) = await Computer("SHOP-2");
        await Job(admin, new { name = "Clear temp files", steps = Refresh, all = true, when = "hand", run = true });

        var row = Assert.Single(await Rows(admin));
        Assert.Equal(("queued", "2 computers", "2 computers are offline", "cancel", 1), (Of(row, "state"), Of(row, "on"), Of(row, "detail"), Can(row), await Count(admin)));

        await Report(good, Assert.Single(await Take(good)), 0);
        var taken = Assert.Single(await Take(broken));
        row = Assert.Single(await Rows(admin));
        Assert.Equal(("running", "1 of 2 done", "stop"), (Of(row, "state"), Of(row, "detail"), Can(row)));

        await Report(broken, taken, 1);
        Engine.Tick();
        row = Assert.Single(await Rows(admin));
        Assert.Equal(("failed", "on 1 of 2", "retry resolve", 0), (Of(row, "state"), Of(row, "detail"), Can(row), await Count(admin)));
        Assert.Equal(("SHOP-2", "It failed."), (Of(row.GetProperty("errors")[0], "name"), Of(row.GetProperty("errors")[0], "text")));
        var detail = await Detail(admin, row);
        Assert.Equal(("SHOP-2", "failed"), (Of(detail.GetProperty("computers")[0], "name"), Of(detail.GetProperty("computers")[0], "state")));
        Assert.Equal((1, 2), (detail.GetProperty("steps")[0].GetProperty("done").GetInt32(), detail.GetProperty("steps")[0].GetProperty("of").GetInt32()));

        await Json(await Do(admin, row, "retry"));
        Assert.Empty(await Take(good));
        await Report(broken, Assert.Single(await Take(broken)), 1);
        Engine.Tick();
        var rows = await Rows(admin);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => Of(r, "state") == "failed" && Of(r, "on") == "SHOP-2" && Can(r) == "retry resolve");
        Assert.Contains(rows, r => Of(r, "state") == "retried" && Of(r, "detail") == "by admin" && Can(r) == "again");

        // Marked as resolved, it is no longer under Failed and says who said so.
        (await Do(admin, rows.Single(r => Of(r, "state") == "failed"), "resolve")).EnsureSuccessStatusCode();
        rows = await Rows(admin);
        Assert.Equal(["by admin", "marked as resolved by admin"], rows.Select(r => Of(r, "detail")).Order());
        Assert.Equal(["done", "retried"], rows.Select(r => Of(r, "state")).Order());
    }

    private static async Task<(string Jobs, List<string> Failed)> Now(HttpClient page)
    {
        var now = await page.GetFromJsonAsync<JsonElement>("/api/queue/now");
        int N(JsonElement j, string name) => j.GetProperty(name).GetInt32();
        return (string.Join("; ", now.GetProperty("running").EnumerateArray().Select(j => $"{Of(j, "name")} {N(j, "done")}/{N(j, "running")}/{N(j, "queued")}/{N(j, "failed")}")),
            [.. now.GetProperty("failed").EnumerateArray().Select(x => x.GetString()!)]);
    }

    [Fact]
    public async Task Overview_buttons_have_what_a_job_does_and_who_it_is_not_done_on()
    {
        var admin = await Admin();
        var (one, key) = await Computer("SHOP-1");
        var (two, _) = await Computer("SHOP-2");
        async Task<string> Work() => string.Join("; ", (await admin.GetFromJsonAsync<JsonElement>("/api/queue/now")).GetProperty("work").EnumerateArray()
            .Select(w => $"{Of(w, "kind")} {w.GetProperty("done")} of {w.GetProperty("of")} {w.GetProperty("running")} {string.Join(",", w.GetProperty("left").EnumerateArray().Select(x => x.GetString()))}"));
        Assert.Equal("", await Work());

        // Sent, and no computer has started it yet: Now leaves it out, the button does not.
        await Job(admin, new { name = "Restart both", steps = new[] { new { kind = "restart", pick = "always" } }, clients = new[] { one, two }, when = "hand", run = true });
        Assert.Equal(("", $"restart 0 of 2 False {one},{two}"), ((await Now(admin)).Jobs, await Work()));
        var taken = Assert.Single(await Take(key));
        Assert.StartsWith("restart 0 of 2 True ", await Work());
        await Report(key, taken, 0);
        Assert.Equal($"restart 1 of 2 False {two}", await Work());
    }

    [Fact]
    public async Task Overview_has_how_far_each_running_job_is_and_the_computers_a_job_failed_on()
    {
        var admin = await Admin();
        var (_, one) = await Computer("SHOP-1");
        var (two, broken) = await Computer("SHOP-2");
        await Computer("SHOP-3");
        var job = await Job(admin, new { name = "Two parts", steps = new object[] { new { kind = "restart", pick = "always" }, new { kind = "gpupdate" } }, all = true, when = "hand", run = true });
        Assert.Equal("", (await Now(admin)).Jobs); // no computer has started it

        // Done with the first of two steps isn't done with the job.
        var first = Assert.Single(await Take(one));
        Assert.Equal("Two parts 0/1/2/0", (await Now(admin)).Jobs);
        await Report(one, first, 0);
        await Report(broken, Assert.Single(await Take(broken)), 1);
        var now = await Now(admin);
        Assert.Matches("^Two parts [01]/[01]/1/1$", now.Jobs);
        Assert.Empty(now.Failed); // still running

        (await Do(admin, Assert.Single(await Rows(admin)), "stop")).EnsureSuccessStatusCode();
        Assert.Equal("", (await Now(admin)).Jobs);

        // Failed on one computer, until it works there.
        var refresh = await Job(admin, new { name = "Refresh", steps = Refresh, clients = new[] { two }, when = "hand", run = true });
        await Report(broken, (await Take(broken)).Single(), 1);
        Engine.Tick();
        Assert.Equal([two], (await Now(admin)).Failed);
        (await admin.PostAsJsonAsync($"/api/jobs/{refresh}/run", new { })).EnsureSuccessStatusCode();
        Assert.Equal([two], (await Now(admin)).Failed);
        await Report(broken, (await Take(broken)).Single(), 0);
        Engine.Tick();
        Assert.Empty((await Now(admin)).Failed);

        // Someone who sees neither jobs nor people has nothing to ask for.
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Pat(admin, ["seats.view"], [])).GetAsync("/api/queue/now")).StatusCode);
    }

    [Fact]
    public async Task Stop_ends_a_run_and_no_more_of_its_steps_go_out()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("SHOP-1");
        await Job(admin, new { name = "Two parts", steps = new object[] { new { kind = "restart", pick = "always" }, new { kind = "gpupdate" } }, all = true, when = "hand", run = true });
        var taken = Assert.Single(await Take(pc));

        (await Do(admin, Assert.Single(await Rows(admin)), "stop")).EnsureSuccessStatusCode();
        var row = Assert.Single(await Rows(admin));
        Assert.Equal(("stopped", "by admin", "again"), (Of(row, "state"), Of(row, "detail"), Can(row)));

        await Report(pc, taken, 0);
        await Later(admin, 8);
        Engine.Tick();
        Assert.Empty(await Take(pc));
        Assert.Equal(HttpStatusCode.BadRequest, (await Do(admin, row, "stop")).StatusCode);
    }

    [Fact]
    public async Task A_job_that_runs_many_times_a_day_is_one_line_with_how_many_times()
    {
        // The day the server is in changes at midnight, so start early in a day.
        while (app.Clock.GetLocalNow().Hour is 23)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(10));
        }
        var admin = await Admin();
        var (_, pc) = await Computer("PRN01", "Windows Server 2022 Standard");
        await Job(admin, new { name = "Watch the spooler", steps = Refresh, all = true, when = "m5" });
        Engine.Tick();
        await Drain(pc);
        Engine.Tick();
        for (var i = 0; i < 3; i++)
        {
            await Later(admin, 5);
            Engine.Tick();
            await Drain(pc);
            Engine.Tick();
        }
        // The server's own timer can send the last run a moment after the tick above.
        for (var i = 0; i < 40 && (await Rows(admin)).Any(r => Of(r, "state") is "queued" or "running"); i++)
        {
            await Task.Delay(25);
            await Drain(pc);
            Engine.Tick();
        }

        var rows = await Rows(admin);
        var done = Assert.Single(rows, r => Of(r, "state") == "done");
        Assert.Matches("^[34] times today$", Of(done, "detail"));
        var next = Assert.Single(rows, r => Of(r, "state") == "scheduled");
        Assert.Equal(("now skip", "m5"), (Can(next), Of(next.GetProperty("schedule"), "when")));
        Assert.Equal(2, rows.Count);
    }

    private static async Task Drain(HttpClient pc)
    {
        foreach (var taken in await Take(pc))
        {
            await Report(pc, taken, 0);
        }
    }

    [Fact]
    public async Task Two_ticks_at_once_start_a_due_job_once()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("PRN01", "Windows Server 2022 Standard");
        var job = await Job(admin, new { name = "Watch the spooler", steps = Refresh, all = true, when = "m5" });
        Engine.Tick();
        await Drain(pc);
        Engine.Tick();

        for (var i = 0; i < 4; i++)
        {
            var before = History.Of(job).Count;
            await Later(admin, 5);
            Parallel.For(0, 8, _ => Engine.Tick());
            Assert.Equal(before + 1, History.Of(job).Count);
            await Drain(pc);
            Engine.Tick();
        }
    }

    [Fact]
    public async Task Skip_leaves_out_the_next_run_only_and_a_job_that_runs_once_is_turned_off()
    {
        var admin = await Admin();
        await Computer("SHOP-1");
        await Job(admin, new { name = "Nightly", steps = Refresh, all = true, when = "day", at = "02:00" });
        var date = app.Clock.GetLocalNow().AddDays(3).ToString("yyyy-MM-dd");
        var once = await Job(admin, new { name = "One time", steps = Refresh, all = true, when = "once", at = "02:00", date });
        var rows = await Rows(admin);
        var (nightly, one) = (rows.Single(r => Of(r, "name") == "Nightly"), rows.Single(r => Of(r, "name") == "One time"));
        Assert.Equal(("now skip", "now cancel"), (Can(nightly), Can(one)));

        (await Do(admin, nightly, "skip")).EnsureSuccessStatusCode();
        (await Do(admin, one, "skip")).EnsureSuccessStatusCode();
        var after = Assert.Single(await Rows(admin));
        Assert.Equal(1, Math.Round((after.GetProperty("at").GetDateTime() - nightly.GetProperty("at").GetDateTime()).TotalDays));
        var off = (await admin.GetFromJsonAsync<JsonElement>("/api/jobs")).GetProperty("jobs").EnumerateArray().Single(j => Of(j, "id") == once);
        Assert.False(off.GetProperty("on").GetBoolean());

        // The time that was skipped comes and goes.
        app.Services.GetRequiredService<Jobs>();
        app.Clock.Advance(nightly.GetProperty("at").GetDateTime() - app.Clock.GetUtcNow().UtcDateTime);
        Engine.Tick();
        admin = await Admin();
        Assert.Equal("scheduled", Of(Assert.Single(await Rows(admin)), "state"));
    }

    [Fact]
    public async Task What_was_run_by_hand_is_listed_too_and_runs_again_on_the_same_computers()
    {
        var admin = await Admin();
        var (one, pc) = await Computer("SHOP-1");
        await Json(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "gpupdate", clients = new[] { one } }));
        var row = Assert.Single(await Rows(admin));
        Assert.Equal(("queued", "SHOP-1", "cancel"), (Of(row, "state"), Of(row, "on"), Can(row)));

        await Report(pc, Assert.Single(await Take(pc)), 1);
        row = Assert.Single(await Rows(admin));
        Assert.Equal(("failed", "retry resolve"), (Of(row, "state"), Can(row)));
        await Json(await Do(admin, row, "retry"));
        await Report(pc, Assert.Single(await Take(pc)), 0);
        Assert.Equal(["done", "retried"], (await Rows(admin)).Select(r => Of(r, "state")).Order());
    }

    [Fact]
    public async Task Someone_sees_only_what_ran_on_computers_they_cover_and_can_only_do_what_their_roles_allow()
    {
        var admin = await Admin();
        var (shop, pc) = await Computer("SHOP-1");
        var (server, _) = await Computer("FS01", "Windows Server 2022 Standard");
        await Json(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "gpupdate", clients = new[] { server } }));
        await Json(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "gpupdate", clients = new[] { shop, server } }));
        await Job(admin, new { name = "On the shop computer", steps = Refresh, clients = new[] { shop }, when = "hand", run = true });
        await Job(admin, new { name = "On the server", steps = Refresh, clients = new[] { server }, when = "hand", run = true });
        var hidden = (await Rows(admin)).Single(r => Of(r, "id").StartsWith("device:") && Of(r, "on") == "FS01");

        var pat = await Pat(admin, [Permissions.SeatsView, Permissions.SeatsActions], new() { [DeviceGroups.Workstations] = DeviceGroups.Run, [DeviceGroups.Servers] = DeviceGroups.None });
        var rows = await Rows(pat);
        Assert.Equal(["SHOP-1", "SHOP-1"], rows.Select(r => Of(r, "on")));
        Assert.Equal("", Can(rows.Single(r => Of(r, "name") == "On the shop computer"))); // it takes Manage jobs
        Assert.Equal(HttpStatusCode.Forbidden, (await Do(pat, rows.Single(r => Of(r, "name") == "On the shop computer"), "stop")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await pat.GetAsync($"/api/queue/{Of(hidden, "id").Replace(':', '/')}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Do(pat, hidden, "resolve")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await pat.GetAsync("/api/jobs")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/api/queue")).StatusCode);
    }

    [Fact]
    public async Task The_runs_of_a_deleted_job_stay_in_the_Queue()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("SHOP-1");
        var id = await Job(admin, new { name = "Old job", steps = Refresh, all = true, when = "hand", run = true });
        await Report(pc, Assert.Single(await Take(pc)), 0);
        Engine.Tick();
        (await admin.PostAsJsonAsync("/api/jobs/delete", new { ids = new[] { id } })).EnsureSuccessStatusCode();

        var row = Assert.Single(await Rows(admin));
        Assert.Equal(("Old job", "done", ""), (Of(row, "name"), Of(row, "state"), Can(row)));
        Assert.Equal(1, (await Detail(admin, row)).GetProperty("steps").GetArrayLength());
    }

    [Theory]
    [InlineData("Copying files\r\nAccess is denied.\r\n", "Access is denied.")]
    [InlineData("Remove-Item : Access to the path is denied.\r\nAt C:\\Temp\\job.ps1:3 char:1\r\n+ Remove-Item x\r\n    + FullyQualifiedErrorId : RemoveFile", "Remove-Item : Access to the path is denied.")]
    [InlineData(null, "")]
    public void The_line_that_says_what_went_wrong_is_the_error_and_not_where_it_happened(string? output, string line) => Assert.Equal(line, DeviceJobs.LineOf(output));
}
