using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>jobs that scan the network</summary>
public sealed class JobScansTests : JobsTestsBase
{
    // these ranges, listed under a site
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

    private Task HasRun(HttpClient admin, string job) => Wait.Until(
        async () =>
        {
            Engine.Tick();
            return (await Listed(admin, job)).GetProperty("last").ValueKind != JsonValueKind.Null;
        },
        "the scan to finish");

    [Fact]
    public async Task A_scan_step_waits_for_the_scan_to_finish()
    {
        var admin = await App.Admin();

        // off, or the clock passing the hour would start a run of its own
        var id = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Scan the lab",
            steps = new[] { ScanOf("This server", "10.9.8.0/30") },
            when = "hour",
            on = false,
        }).Id();

        var run = await admin.PostAsync($"/api/jobs/{id}/run", null).Json();
        Assert.Equal("running", run.Text("state"));

        await HasRun(admin, id);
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
        await HasRun(admin, second);
        Assert.Equal("done", (await Listed(admin, first)).GetProperty("last").Text("state"));
        Assert.Equal("done", (await Listed(admin, second)).GetProperty("last").Text("state"));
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
}
