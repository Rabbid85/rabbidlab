using System.Net;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>workflows that something on a computer starts</summary>
public sealed class DeviceWorkflowsTests : DevicesTestsBase
{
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

        await admin.Approve(id);

        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("New computer", job.Text("title"));

        var steps = Assert.Single(await client.TakeJobs()).Items("steps");
        Assert.Equal(3, steps.Count);
        Assert.Equal("winget install Google.Chrome\r\n", steps[0].Text("text"));
        Assert.Contains("Microsoft.Update.Session", steps[1].Text("text"));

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
        var restart = await admin.AddJob("Restart it", new { kind = "restart", pick = "always" });
        var chrome = await admin.AddJob("Chrome", new { kind = "script", pick = script });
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
        Assert.Equal(1, listed.GetProperty("draft").Number("changes"));
        Assert.Equal(2, listed.GetProperty("draft").Items("jobs").Count);

        // computers still get the published job
        var (id, client) = await App.Join();
        await admin.Approve(id);
        Assert.Single(Assert.Single(await client.TakeJobs()).Items("steps"));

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
        await admin.Approve(id);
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
            await admin.Approve(id);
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
    public async Task A_workflow_can_only_run_jobs_its_maker_may_run_by_hand_and_run_now_takes_confirming()
    {
        var admin = await App.Admin();
        var (id, _) = await App.Join();
        var script = await Script(admin);
        var patch = await admin.AddWorkflow("Patch", "updates", on: false, new { kind = "updates" });
        var flush = await admin.AddJob("Flush DNS", new { kind = "script", pick = script });
        var restart = await admin.AddJob("Restart it", new { kind = "restart" });

        // workflows and restarts, but no scripts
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

        var offered = (await pat.GetJson("/api/devices/workflows/catalog")).Items("jobs").Select(j => j.Text("name")).ToList();
        Assert.Contains("Restart it", offered);
        Assert.DoesNotContain("Flush DNS", offered);

        await App.Later(admin, 11);
        Assert.Equal(HttpStatusCode.Forbidden, await admin.PostAsync($"/api/devices/workflows/{patch}/run", null).Status());

        await admin.Confirm("correct horse");
        await admin.PostAsync($"/api/devices/workflows/{patch}/run", null).Ok();
        var job = Assert.Single(await Jobs(admin));
        Assert.Equal("admin", job.Text("by"));
        Assert.Equal(id, (await admin.GetJson($"/api/devices/jobs/{job.Text("id")}")).GetProperty("targets")[0].Text("client"));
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
        await admin.Approve(id);

        var steps = Assert.Single(await client.TakeJobs()).Items("steps");
        Assert.Equal(2, steps.Count);
        Assert.Contains("'Microsoft.VisualStudioCode'", steps[0].Text("text"));
        Assert.Contains("'Git.Git'", steps[1].Text("text"));
        Assert.Equal("Developer PC", Assert.Single(AppOf(await Apps(admin), "builtin-git").Items("jobs")).GetString());
    }
}
