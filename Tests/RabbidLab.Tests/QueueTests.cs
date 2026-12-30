using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class QueueTests : AppTests
{
    private static readonly object[] Refresh = [new { kind = "gpupdate" }];

    private JobRunner Engine => App.Services.GetRequiredService<JobRunner>();

    private JobHistory History => App.Services.GetRequiredService<JobHistory>();

    private static string Of(JsonElement row, string name) => row.GetProperty(name).GetString() ?? "";

    private static string Can(JsonElement row) => string.Join(" ", row.Items("can").Select(x => x.GetString()));

    private static async Task<List<JsonElement>> Rows(HttpClient page) => [.. (await page.GetJson("/api/queue")).Items("rows")];

    private static async Task<int> Count(HttpClient page) => (await page.GetJson("/api/queue/count")).Number("count");

    private static async Task<string> Job(HttpClient page, object job) => Of(await page.PostAsJsonAsync("/api/jobs", job).Json(), "id");

    private static Task<HttpResponseMessage> Do(HttpClient page, JsonElement row, string act) =>
        page.PostAsJsonAsync($"/api/queue/{Of(row, "id").Replace(':', '/')}/{act}", new { });

    private static Task<JsonElement> Detail(HttpClient page, JsonElement row) =>
        page.GetJson($"/api/queue/{Of(row, "id").Replace(':', '/')}")!;

    private async Task<HttpClient> Pat(HttpClient admin, string[] permissions, Dictionary<string, int> levels)
    {
        App.Services.GetRequiredService<Accounts>().Add("pat", "pat password", Roles.User);
        var role = Of(await admin.PostAsJsonAsync("/api/roles", new { name = "Help desk", color = "#5FD4A0" }).Json(), "id");
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Help desk",
            color = "#5FD4A0",
            tier = 2,
            permissions,
            levels,
        }).Ok();
        await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "pat" }).Ok();
        var pat = App.Page();
        await pat.PostAsJsonAsync("/api/signin", new { username = "pat", password = "pat password" }).Ok();
        await pat.Confirm("pat password");
        return pat;
    }

    [Fact]
    public async Task A_job_goes_from_waiting_to_running_to_failed_and_retry_is_only_for_the_computers_it_failed_on()
    {
        var admin = await App.Admin();
        var (_, good) = await App.Join("SHOP-1");
        var (_, broken) = await App.Join("SHOP-2");
        await Job(admin, new { name = "Clear temp files", steps = Refresh, all = true, when = "hand", run = true });

        var row = Assert.Single(await Rows(admin));
        Assert.Equal(
            ("queued", "2 computers", "2 computers are offline", "cancel", 1),
            (Of(row, "state"), Of(row, "on"), Of(row, "detail"), Can(row), await Count(admin)));

        await good.ReportJob(Assert.Single(await good.TakeJobs()), 0).Ok();
        var taken = Assert.Single(await broken.TakeJobs());
        row = Assert.Single(await Rows(admin));
        Assert.Equal(("running", "1 of 2 done", "stop"), (Of(row, "state"), Of(row, "detail"), Can(row)));

        await broken.ReportJob(taken, 1).Ok();
        Engine.Tick();
        row = Assert.Single(await Rows(admin));
        Assert.Equal(("failed", "on 1 of 2", "retry resolve", 0), (Of(row, "state"), Of(row, "detail"), Can(row), await Count(admin)));
        Assert.Equal(("SHOP-2", "It failed."), (Of(row.GetProperty("errors")[0], "name"), Of(row.GetProperty("errors")[0], "text")));

        var detail = await Detail(admin, row);
        Assert.Equal(
            ("SHOP-2", "failed"),
            (Of(detail.GetProperty("computers")[0], "name"), Of(detail.GetProperty("computers")[0], "state")));
        Assert.Equal((1, 2), (detail.GetProperty("steps")[0].Number("done"), detail.GetProperty("steps")[0].Number("of")));

        await Do(admin, row, "retry").Json();
        Assert.Empty(await good.TakeJobs());

        await broken.ReportJob(Assert.Single(await broken.TakeJobs()), 1).Ok();
        Engine.Tick();
        var rows = await Rows(admin);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => Of(r, "state") == "failed" && Of(r, "on") == "SHOP-2" && Can(r) == "retry resolve");
        Assert.Contains(rows, r => Of(r, "state") == "retried" && Of(r, "detail") == "by admin" && Can(r) == "again");

        // Marked as resolved, it is no longer under Failed and says who said so.
        await Do(admin, rows.Single(r => Of(r, "state") == "failed"), "resolve").Ok();
        rows = await Rows(admin);
        Assert.Equal(["by admin", "marked as resolved by admin"], rows.Select(r => Of(r, "detail")).Order());
        Assert.Equal(["done", "retried"], rows.Select(r => Of(r, "state")).Order());
    }

    private static async Task<(string Jobs, List<string> Failed)> Now(HttpClient page)
    {
        var now = await page.GetJson("/api/queue/now");
        int N(JsonElement j, string name) => j.Number(name);
        return (
            string.Join(
                "; ",
                now.Items("running").Select(j => $"{Of(j, "name")} {N(j, "done")}/{N(j, "running")}/{N(j, "queued")}/{N(j, "failed")}")),
            [.. now.Items("failed").Select(x => x.GetString()!)]);
    }

    [Fact]
    public async Task Overview_buttons_have_what_a_job_does_and_who_it_is_not_done_on()
    {
        var admin = await App.Admin();
        var (one, key) = await App.Join("SHOP-1");
        var (two, _) = await App.Join("SHOP-2");
        async Task<string> Work() =>
            string.Join(
                "; ",
                (await admin.GetJson("/api/queue/now"))
                    .Items("work")
                    .Select(
                        row =>
                            $"{Of(row, "kind")} {row.GetProperty("done")} of {row.GetProperty("of")} {row.GetProperty("running")} {string.Join(",", row.Items("left").Select(x => x.GetString()))}"));
        Assert.Equal("", await Work());

        // Sent, and no computer has started it yet: Now leaves it out, the button does not.
        await Job(admin, new
        {
            name = "Restart both",
            steps = new[] { new { kind = "restart", pick = "always" } },
            clients = new[] { one, two },
            when = "hand",
            run = true,
        });
        Assert.Equal(("", $"restart 0 of 2 False {one},{two}"), ((await Now(admin)).Jobs, await Work()));

        var taken = Assert.Single(await key.TakeJobs());
        Assert.StartsWith("restart 0 of 2 True ", await Work());

        await key.ReportJob(taken, 0).Ok();
        Assert.Equal($"restart 1 of 2 False {two}", await Work());
    }

    [Fact]
    public async Task Overview_has_how_far_each_running_job_is_and_the_computers_a_job_failed_on()
    {
        var admin = await App.Admin();
        var (_, one) = await App.Join("SHOP-1");
        var (two, broken) = await App.Join("SHOP-2");
        await App.Join("SHOP-3");
        await Job(admin, new
        {
            name = "Two parts",
            steps = new object[] { new { kind = "restart", pick = "always" }, new { kind = "gpupdate" } },
            all = true,
            when = "hand",
            run = true,
        });
        Assert.Equal("", (await Now(admin)).Jobs); // no computer has started it

        // Done with the first of two steps isn't done with the job.
        var first = Assert.Single(await one.TakeJobs());
        Assert.Equal("Two parts 0/1/2/0", (await Now(admin)).Jobs);

        await one.ReportJob(first, 0).Ok();
        await broken.ReportJob(Assert.Single(await broken.TakeJobs()), 1).Ok();
        var now = await Now(admin);
        Assert.Matches("^Two parts [01]/[01]/1/1$", now.Jobs);
        Assert.Empty(now.Failed); // still running

        await Do(admin, Assert.Single(await Rows(admin)), "stop").Ok();
        Assert.Equal("", (await Now(admin)).Jobs);

        // Failed on one computer, until it works there.
        var refresh = await Job(admin, new { name = "Refresh", steps = Refresh, clients = new[] { two }, when = "hand", run = true });
        await broken.ReportJob((await broken.TakeJobs()).Single(), 1).Ok();
        Engine.Tick();
        Assert.Equal([two], (await Now(admin)).Failed);

        await admin.PostAsJsonAsync($"/api/jobs/{refresh}/run", new { }).Ok();
        Assert.Equal([two], (await Now(admin)).Failed);

        await broken.ReportJob((await broken.TakeJobs()).Single(), 0).Ok();
        Engine.Tick();
        Assert.Empty((await Now(admin)).Failed);

        // Someone who sees neither jobs nor people has nothing to ask for.
        Assert.Equal(HttpStatusCode.Forbidden, await (await Pat(admin, ["seats.view"], [])).GetAsync("/api/queue/now").Status());
    }

    [Fact]
    public async Task Stop_ends_a_run_and_no_more_of_its_steps_go_out()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("SHOP-1");
        await Job(admin, new
        {
            name = "Two parts",
            steps = new object[] { new { kind = "restart", pick = "always" }, new { kind = "gpupdate" } },
            all = true,
            when = "hand",
            run = true,
        });
        var taken = Assert.Single(await pc.TakeJobs());

        await Do(admin, Assert.Single(await Rows(admin)), "stop").Ok();
        var row = Assert.Single(await Rows(admin));
        Assert.Equal(("stopped", "by admin", "again"), (Of(row, "state"), Of(row, "detail"), Can(row)));

        await pc.ReportJob(taken, 0).Ok();
        await App.Later(admin, 8);
        Engine.Tick();
        Assert.Empty(await pc.TakeJobs());
        Assert.Equal(HttpStatusCode.BadRequest, await Do(admin, row, "stop").Status());
    }

    [Fact]
    public async Task A_job_that_runs_many_times_a_day_is_one_line_with_how_many_times()
    {
        // The day the server is in changes at midnight, so start early in a day.
        while (App.Clock.GetLocalNow().Hour is 23)
        {
            App.Clock.Advance(TimeSpan.FromMinutes(10));
        }

        var admin = await App.Admin();
        var (_, pc) = await App.Join("PRN01", "Windows Server 2022 Standard");
        await Job(admin, new { name = "Watch the spooler", steps = Refresh, all = true, when = "m5" });
        Engine.Tick();
        await Drain(pc);
        Engine.Tick();
        for (var i = 0; i < 3; i++)
        {
            await App.Later(admin, 5);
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
        foreach (var taken in await pc.TakeJobs())
        {
            await pc.ReportJob(taken, 0).Ok();
        }
    }

    [Fact]
    public async Task Two_ticks_at_once_start_a_due_job_once()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("PRN01", "Windows Server 2022 Standard");
        var job = await Job(admin, new { name = "Watch the spooler", steps = Refresh, all = true, when = "m5" });
        Engine.Tick();
        await Drain(pc);
        Engine.Tick();

        for (var i = 0; i < 4; i++)
        {
            var before = History.Of(job).Count;
            await App.Later(admin, 5);
            Parallel.For(0, 8, _ => Engine.Tick());
            Assert.Equal(before + 1, History.Of(job).Count);

            await Drain(pc);
            Engine.Tick();
        }
    }

    [Fact]
    public async Task Skip_leaves_out_the_next_run_only_and_a_job_that_runs_once_is_turned_off()
    {
        var admin = await App.Admin();
        await App.Join("SHOP-1");
        await Job(admin, new { name = "Nightly", steps = Refresh, all = true, when = "day", at = "02:00" });
        var date = App.Clock.GetLocalNow().AddDays(3).ToString("yyyy-MM-dd");
        var once = await Job(admin, new { name = "One time", steps = Refresh, all = true, when = "once", at = "02:00", date });
        var rows = await Rows(admin);
        var (nightly, one) = (rows.Single(r => Of(r, "name") == "Nightly"), rows.Single(r => Of(r, "name") == "One time"));
        Assert.Equal(("now skip", "now cancel"), (Can(nightly), Can(one)));

        await Do(admin, nightly, "skip").Ok();
        await Do(admin, one, "skip").Ok();
        var after = Assert.Single(await Rows(admin));
        Assert.Equal(1, Math.Round((after.GetProperty("at").GetDateTime() - nightly.GetProperty("at").GetDateTime()).TotalDays));

        var off = (await admin.GetJson("/api/jobs")).Items("jobs").Single(j => Of(j, "id") == once);
        Assert.False(off.Is("on"));

        // The time that was skipped comes and goes.
        App.Services.GetRequiredService<Jobs>();
        App.Clock.Advance(nightly.GetProperty("at").GetDateTime() - App.Clock.GetUtcNow().UtcDateTime);
        Engine.Tick();
        admin = await App.Admin();
        Assert.Equal("scheduled", Of(Assert.Single(await Rows(admin)), "state"));
    }

    [Fact]
    public async Task What_was_run_by_hand_is_listed_too_and_runs_again_on_the_same_computers()
    {
        var admin = await App.Admin();
        var (one, pc) = await App.Join("SHOP-1");
        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "gpupdate", clients = new[] { one } }).Json();
        var row = Assert.Single(await Rows(admin));
        Assert.Equal(("queued", "SHOP-1", "cancel"), (Of(row, "state"), Of(row, "on"), Can(row)));

        await pc.ReportJob(Assert.Single(await pc.TakeJobs()), 1).Ok();
        row = Assert.Single(await Rows(admin));
        Assert.Equal(("failed", "retry resolve"), (Of(row, "state"), Can(row)));

        await Do(admin, row, "retry").Json();
        await pc.ReportJob(Assert.Single(await pc.TakeJobs()), 0).Ok();
        Assert.Equal(["done", "retried"], (await Rows(admin)).Select(r => Of(r, "state")).Order());
    }

    [Fact]
    public async Task Someone_sees_only_what_ran_on_computers_they_cover_and_can_only_do_what_their_roles_allow()
    {
        var admin = await App.Admin();
        var (shop, pc) = await App.Join("SHOP-1");
        var (server, _) = await App.Join("FS01", "Windows Server 2022 Standard");
        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "gpupdate", clients = new[] { server } }).Json();
        await admin.PostAsJsonAsync("/api/devices/run", new { kind = "gpupdate", clients = new[] { shop, server } }).Json();
        await Job(admin, new { name = "On the shop computer", steps = Refresh, clients = new[] { shop }, when = "hand", run = true });
        await Job(admin, new { name = "On the server", steps = Refresh, clients = new[] { server }, when = "hand", run = true });
        var hidden = (await Rows(admin)).Single(r => Of(r, "id").StartsWith("device:") && Of(r, "on") == "FS01");

        var pat = await Pat(admin, [Permissions.SeatsView, Permissions.SeatsActions], new()
        {
            [DeviceGroups.Workstations] = DeviceGroups.Run,
            [DeviceGroups.Servers] = DeviceGroups.None,
        });
        var rows = await Rows(pat);
        Assert.Equal(["SHOP-1", "SHOP-1"], rows.Select(r => Of(r, "on")));
        Assert.Equal("", Can(rows.Single(r => Of(r, "name") == "On the shop computer"))); // it takes Manage jobs
        Assert.Equal(HttpStatusCode.Forbidden, await Do(pat, rows.Single(r => Of(r, "name") == "On the shop computer"), "stop").Status());
        Assert.Equal(HttpStatusCode.NotFound, await pat.GetAsync($"/api/queue/{Of(hidden, "id").Replace(':', '/')}").Status());
        Assert.Equal(HttpStatusCode.NotFound, await Do(pat, hidden, "resolve").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await pat.GetAsync("/api/jobs").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await App.CreateClient().GetAsync("/api/queue").Status());
    }

    [Fact]
    public async Task The_runs_of_a_deleted_job_stay_in_the_Queue()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("SHOP-1");
        var id = await Job(admin, new { name = "Old job", steps = Refresh, all = true, when = "hand", run = true });
        await pc.ReportJob(Assert.Single(await pc.TakeJobs()), 0).Ok();
        Engine.Tick();
        await admin.PostAsJsonAsync("/api/jobs/delete", new { ids = new[] { id } }).Ok();

        var row = Assert.Single(await Rows(admin));
        Assert.Equal(("Old job", "done", ""), (Of(row, "name"), Of(row, "state"), Can(row)));
        Assert.Single((await Detail(admin, row)).Items("steps"));
    }

    [Theory]
    [InlineData("Copying files\r\nAccess is denied.\r\n", "Access is denied.")]
    [InlineData(
        "Remove-Item : Access to the path is denied.\r\nAt C:\\Temp\\job.ps1:3 char:1\r\n+ Remove-Item x\r\n    + FullyQualifiedErrorId : RemoveFile",
        "Remove-Item : Access to the path is denied.")]
    [InlineData(null, "")]
    public void The_line_that_says_what_went_wrong_is_the_error_and_not_where_it_happened(string? output, string line) =>
        Assert.Equal(line, DeviceJobs.LineOf(output));
}
