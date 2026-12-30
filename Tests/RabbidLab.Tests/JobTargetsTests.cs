using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the computers a job runs on</summary>
public sealed class JobTargetsTests : JobsTestsBase
{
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

        // FS01 is in it twice, in Servers and by itself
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

        // a deleted group takes its computers out, it never lets every computer in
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

        // without a schedule only a workflow runs it, so it may have no computers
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

        var group = await Save([DeviceGroups.Workstations, DeviceGroups.Servers]);
        Assert.Equal(HttpStatusCode.Forbidden, group.StatusCode);
        Assert.Contains("every computer in Servers", await group.Error());

        var computer = await Save([DeviceGroups.Workstations], files);
        Assert.Equal(HttpStatusCode.Forbidden, computer.StatusCode);
        Assert.Contains("every computer you added", await computer.Error());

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
        static JsonObject Named(JsonNode file, string name) =>
            file["jobs"]!.AsArray().Single(j => j!["name"]!.GetValue<string>() == name)!.AsObject();
        void Age(string name, string? group, JsonArray? clients) => Rewrite("jobs.json", file =>
        {
            var job = Named(file, name);
            job.Remove("groups");
            job["group"] = group;
            job["clients"] = clients;
        });
        Age("Grouped", DeviceGroups.Servers, null);
        Age("Picked", null, [shop]);
        Age("Everyone", null, null);
        Restart();
        admin = await App.SignedIn();
        var jobs = (await admin.GetJson("/api/jobs")).Items("jobs").ToDictionary(
            j => j.Text("name"), j => (j.Text("where"), j.Number("computers")));
        Assert.Equal((("Servers", 1), ("SHOP-PC", 1), ("All computers", 2)), (jobs["Grouped"], jobs["Picked"], jobs["Everyone"]));

        // an older version reads an empty list as none, a missing one as every computer
        var kept = Named(Saved("jobs.json"), "Grouped");
        Assert.Equal(
            (DeviceGroups.Servers, 0, null),
            (kept["groups"]![0]!.GetValue<string>(), kept["clients"]!.AsArray().Count, kept["group"]));
    }
}
