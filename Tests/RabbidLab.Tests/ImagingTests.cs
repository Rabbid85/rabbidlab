using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ImagingTests : AppTests
{
    private JobRunner Engine => App.Services.GetRequiredService<JobRunner>();

    private static string Texts(JsonElement taken) => string.Join("\n----\n", taken.Items("steps").Select(s => s.Text("text")));

    [Fact]
    public async Task A_setup_of_shared_blocks_runs_on_the_computers_picked_and_waits_after_a_restart()
    {
        var admin = await App.Admin();
        var (one, pcA) = await App.Join("FRONT-01");
        var (_, pcB) = await App.Join("FRONT-02");
        var front = await admin.PostAsJsonAsync("/api/imaging/setups", new
        {
            name = "Front office",
            blocks = new object[]
            {
                new
                {
                    name = "Every computer",
                    steps = new object[]
                    {
                        new { kind = "updates" },
                        new { kind = "restart", pick = "always" },
                        new { kind = "power", pick = "high" },
                    },
                },
                new
                {
                    name = "Office software",
                    steps = new object[]
                    {
                        new { kind = "install", pick = "builtin-7zip" },
                        new { kind = "install", pick = "builtin-chrome" },
                    },
                },
            },
        }).Id();
        var listed = await admin.GetJson("/api/imaging");
        var office = listed.Items("blocks").Single(b => b.Text("name") == "Office software");
        Assert.Equal(5, listed.Items("setups").Single().Number("steps"));

        // the same block in a second setup, so changing it there changes Front office too
        await admin.PostAsJsonAsync("/api/imaging/setups", new
        {
            name = "Accounting",
            blocks = new object[]
            {
                new
                {
                    id = office.Text("id"),
                    name = "Office software",
                    steps = new object[] { new { kind = "install", pick = "builtin-7zip" } },
                },
                new { name = "Locked down", steps = new object[] { new { kind = "bitlocker" }, new { kind = "apps", pick = "all" } } },
            },
        }).Id();
        listed = await admin.GetJson("/api/imaging");
        Assert.Equal(4, listed.Items("setups").Single(s => s.Text("name") == "Front office").Number("steps"));

        office = listed.Items("blocks").Single(b => b.Text("name") == "Office software");
        Assert.Equal(["Accounting", "Front office"], office.Items("used").Select(n => n.GetString()).Order());

        // the steps after the restart wait for it
        var ran = await admin.PostAsJsonAsync($"/api/imaging/setups/{front}/run", new { clients = new[] { one } }).Json();
        Assert.False(string.IsNullOrEmpty(ran.Text("run")));
        Assert.Empty(await pcB.TakeJobs());

        var first = Assert.Single(await pcA.TakeJobs());
        Assert.Equal(2, first.Items("steps").Count);
        Assert.Contains("shutdown.exe /r", Texts(first));

        var jobs = await admin.GetJson("/api/devices/jobs");
        Assert.Contains(jobs.EnumerateArray(), job => job.Text("title") == "Set up with Front office");

        await pcA.ReportJob(first).Ok();
        Engine.Tick();
        Assert.Empty(await pcA.TakeJobs());

        // the admin's session is idle past its limit after this, so the rest is read from the history itself
        App.Clock.Advance(JobRunner.AfterRestart + TimeSpan.FromSeconds(5));
        Engine.Tick();
        var second = Assert.Single(await pcA.TakeJobs());
        var texts = Texts(second);
        Assert.Equal(2, second.Items("steps").Count);
        Assert.Contains("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", texts);
        Assert.Contains("'7zip.7zip'", texts);

        await pcA.ReportJob(second).Ok();
        Engine.Tick();
        var (last, going) = App.Services.GetRequiredService<JobHistory>().Latest(Server.Imaging.RunPrefix + front);
        Assert.Null(going);
        Assert.Equal(JobRunner.Done, last!.State);
        Assert.Equal("Set up with Front office", last.Name);
    }

    [Fact]
    public async Task A_setup_only_has_steps_for_computers_that_its_maker_may_run()
    {
        var admin = await App.Admin();
        object Setup(object step, string name = "Bad") => new
        {
            name,
            blocks = new object[] { new { name = "Block " + name, steps = new[] { step } } },
        };
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/imaging/setups", Setup(new { kind = "wake" })).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/imaging/setups", Setup(new { kind = "script", pick = "no-such-script" })).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/imaging/setups", new { name = "Empty", blocks = Array.Empty<object>() }).Status());

        var made = await admin.PostAsJsonAsync("/api/imaging/setups", Setup(new { kind = "updates" }, "Patch")).Id();

        var block = (await admin.GetJson("/api/imaging")).Items("blocks").Single().Text("id");
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsync($"/api/imaging/blocks/{block}/delete", null).Status());

        await admin.PostAsync($"/api/imaging/setups/{made}/delete", null).Ok();
        await admin.PostAsync($"/api/imaging/blocks/{block}/delete", null).Ok();

        var viv = await admin.AddPersonWith("viv", "seats.view", "jobs.view", "seats.actions");
        await viv.GetAsync("/api/imaging").Ok();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await viv.PostAsJsonAsync("/api/imaging/setups", Setup(new { kind = "updates" }, "Mine")).Status());
    }

    [Fact]
    public async Task What_is_wrong_with_a_setup_is_said()
    {
        var admin = await App.Admin();
        object Block(string name, int steps = 1, string? id = null) => new
        {
            id,
            name,
            steps = Enumerable.Repeat(new { kind = "updates" }, steps),
        };
        async Task<string> Problem(object form)
        {
            var answer = await admin.PostAsJsonAsync("/api/imaging/setups", form);
            Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);

            return await answer.Error();
        }

        await admin.PostAsJsonAsync("/api/imaging/setups", new { name = "Office", blocks = new[] { Block("Updates") } }).Id();
        var id = (await admin.GetJson("/api/imaging")).GetProperty("blocks")[0].Text("id");

        Assert.Equal("Name is required.", await Problem(new { name = " ", blocks = new[] { Block("A") } }));
        Assert.Equal("Names can be up to 80 characters.", await Problem(new { name = new string('x', 81), blocks = new[] { Block("A") } }));
        Assert.Equal("The description can be up to 200 characters.", await Problem(new
        {
            name = "A",
            about = new string('x', 201),
            blocks = new[] { Block("A") },
        }));
        Assert.Equal("A setup can have up to 10 blocks.", await Problem(new
        {
            name = "A",
            blocks = Enumerable.Range(0, 11).Select(i => Block($"B{i}")),
        }));
        Assert.Equal("A block can be in a setup only once.", await Problem(new
        {
            name = "A",
            blocks = new[] { Block("A", id: id), Block("B", id: id) },
        }));
        Assert.Equal("Each block needs a name.", await Problem(new { name = "A", blocks = new[] { Block("") } }));
        Assert.Equal("Add at least one step to A.", await Problem(new { name = "A", blocks = new[] { Block("A", 0) } }));
        Assert.Equal("A block can have up to 20 steps.", await Problem(new { name = "A", blocks = new[] { Block("A", 21) } }));
        Assert.Equal("A setup can have up to 60 steps.", await Problem(new
        {
            name = "A",
            blocks = Enumerable.Range(0, 4).Select(i => Block($"B{i}", 20)),
        }));
        Assert.Equal("That image no longer exists. Select another one.", await Problem(new
        {
            name = "A",
            image = "gone",
            blocks = new[] { Block("A") },
        }));
        Assert.Equal("A setup named office already exists.", await Problem(new { name = "office", blocks = new[] { Block("A") } }));
        Assert.Equal("That setup no longer exists.", await Problem(new { id = "gone", name = "A", blocks = new[] { Block("A") } }));
        Assert.Equal("One of its blocks no longer exists.", await Problem(new { name = "A", blocks = new[] { Block("A", id: "gone") } }));
        Assert.Equal("Two of its blocks have the same name.", await Problem(new
        {
            name = "A",
            blocks = new[] { Block("A"), Block("a ") },
        }));
        Assert.Equal("Another block is named updates.", await Problem(new { name = "A", blocks = new[] { Block("updates") } }));
        Assert.Single((await admin.GetJson("/api/imaging")).Items("setups"));
    }

    [Fact]
    public async Task A_job_can_turn_on_BitLocker_set_the_power_plan_and_remove_built_in_apps()
    {
        var admin = await App.Admin();
        var (_, pc) = await App.Join("SHOP-PC");
        var response = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Lock it down",
            steps = new object[] { new { kind = "bitlocker" }, new { kind = "power", pick = "nonsense" }, new { kind = "apps" } },
            all = true,
            when = "now",
        });
        await response.Ok();

        var texts = Texts(Assert.Single(await pc.TakeJobs()));
        // the recovery key goes to Active Directory before BitLocker is turned on
        Assert.Matches(new Regex("Backup-BitLockerKeyProtector.*Enable-BitLocker", RegexOptions.Singleline), texts);

        // Balanced, for a power plan it does not know
        Assert.Contains("381b4222-f694-41f0-9685-ff5bb260df2e", texts);
        Assert.Contains("'Microsoft.BingNews'", texts);
        Assert.DoesNotContain("Microsoft.DesktopAppInstaller", texts);
    }
}
