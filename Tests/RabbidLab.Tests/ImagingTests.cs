using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Imaging: setups made of blocks that setups share, running one on the computers picked, the steps after a restart waiting for it, and the setup steps in jobs.</summary>
public sealed class ImagingTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-imaging-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public ImagingTests()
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

    private JobRunner Engine => app.Services.GetRequiredService<JobRunner>();

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        return admin;
    }

    private async Task<(string Id, HttpClient Client)> Computer(string computer)
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version = "1.1.553" }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{j.GetProperty("id").GetString()}:{j.GetProperty("secret").GetString()}");
        return (j.GetProperty("id").GetString()!, client);
    }

    private static async Task<List<JsonElement>> Take(HttpClient client) =>
        [.. (await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray()];

    private static Task<HttpResponseMessage> Report(HttpClient client, JsonElement taken) =>
        client.PostAsJsonAsync("/api/clients/jobs/done", new { id = taken.GetProperty("id").GetString(), steps = taken.GetProperty("steps").EnumerateArray().Select(_ => new { exit = 0, output = "Done.", seconds = 1 }) });

    private static async Task<string> Saved(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    private static string Texts(JsonElement taken) => string.Join("\n----\n", taken.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("text").GetString()));

    [Fact]
    public async Task A_setup_of_shared_blocks_runs_on_the_computers_picked_and_waits_after_a_restart()
    {
        var admin = await Admin();
        var (a, pcA) = await Computer("FRONT-01");
        var (_, pcB) = await Computer("FRONT-02");
        var front = await Saved(await admin.PostAsJsonAsync("/api/imaging/setups", new
        {
            name = "Front office",
            blocks = new object[]
            {
                new { name = "Every computer", steps = new object[] { new { kind = "updates" }, new { kind = "restart", pick = "always" }, new { kind = "power", pick = "high" } } },
                new { name = "Office software", steps = new object[] { new { kind = "install", pick = "builtin-7zip" }, new { kind = "install", pick = "builtin-chrome" } } },
            },
        }));
        var listed = await admin.GetFromJsonAsync<JsonElement>("/api/imaging");
        var office = listed.GetProperty("blocks").EnumerateArray().Single(b => b.GetProperty("name").GetString() == "Office software");
        Assert.Equal(5, listed.GetProperty("setups").EnumerateArray().Single().GetProperty("steps").GetInt32());

        // A second setup uses the same block; changing it there changes Front office too.
        await Saved(await admin.PostAsJsonAsync("/api/imaging/setups", new
        {
            name = "Accounting",
            blocks = new object[]
            {
                new { id = office.GetProperty("id").GetString(), name = "Office software", steps = new object[] { new { kind = "install", pick = "builtin-7zip" } } },
                new { name = "Locked down", steps = new object[] { new { kind = "bitlocker" }, new { kind = "apps", pick = "all" } } },
            },
        }));
        listed = await admin.GetFromJsonAsync<JsonElement>("/api/imaging");
        Assert.Equal(4, listed.GetProperty("setups").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Front office").GetProperty("steps").GetInt32());
        office = listed.GetProperty("blocks").EnumerateArray().Single(b => b.GetProperty("name").GetString() == "Office software");
        Assert.Equal(["Accounting", "Front office"], office.GetProperty("used").EnumerateArray().Select(n => n.GetString()).Order());

        // Run on FRONT-01 only: the steps up to and with the restart go out; the rest wait for it.
        var ran = await Json(await admin.PostAsJsonAsync($"/api/imaging/setups/{front}/run", new { clients = new[] { a } }));
        Assert.False(string.IsNullOrEmpty(ran.GetProperty("run").GetString()));
        Assert.Empty(await Take(pcB));
        var first = Assert.Single(await Take(pcA));
        Assert.Equal(2, first.GetProperty("steps").GetArrayLength());
        Assert.Contains("shutdown.exe /r", Texts(first));
        // Run history keeps it by the setup's name.
        Assert.Contains((await admin.GetFromJsonAsync<JsonElement>("/api/devices/jobs")).EnumerateArray(), j => j.GetProperty("title").GetString() == "Set up with Front office");
        (await Report(pcA, first)).EnsureSuccessStatusCode();
        Engine.Tick();
        Assert.Empty(await Take(pcA));

        app.Clock.Advance(JobRunner.AfterRestart + TimeSpan.FromSeconds(5)); // the admin's session is idle past its limit after this, so the rest is read from the history itself
        Engine.Tick();
        var second = Assert.Single(await Take(pcA));
        var texts = Texts(second);
        Assert.Equal(2, second.GetProperty("steps").GetArrayLength());
        Assert.Contains("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", texts); // High performance
        Assert.Contains("'7zip.7zip'", texts);
        (await Report(pcA, second)).EnsureSuccessStatusCode();
        Engine.Tick();
        var (last, going) = app.Services.GetRequiredService<JobHistory>().Latest(Server.Imaging.RunPrefix + front);
        Assert.Null(going);
        Assert.Equal(JobRunner.Done, last!.State);
        Assert.Equal("Set up with Front office", last.Name);
    }

    [Fact]
    public async Task A_setup_only_has_steps_for_computers_that_its_maker_may_run()
    {
        var admin = await Admin();
        object Setup(object step, string name = "Bad") => new { name, blocks = new object[] { new { name = "Block " + name, steps = new[] { step } } } };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/imaging/setups", Setup(new { kind = "wake" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/imaging/setups", Setup(new { kind = "script", pick = "no-such-script" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/imaging/setups", new { name = "Empty", blocks = Array.Empty<object>() })).StatusCode);
        var made = await Saved(await admin.PostAsJsonAsync("/api/imaging/setups", Setup(new { kind = "updates" }, "Patch")));

        // A block a setup uses can't be deleted; once no setup uses it, it can.
        var block = (await admin.GetFromJsonAsync<JsonElement>("/api/imaging")).GetProperty("blocks").EnumerateArray().Single().GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/imaging/blocks/{block}/delete", null)).StatusCode);
        (await admin.PostAsync($"/api/imaging/setups/{made}/delete", null)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/imaging/blocks/{block}/delete", null)).EnsureSuccessStatusCode();

        // Someone who can't manage jobs can't make or run a setup.
        app.Services.GetRequiredService<Accounts>().Add("viv", "view password", Roles.User);
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Viewers", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Viewers", color = "#5FD4A0", permissions = new[] { "seats.view", "jobs.view", "seats.actions" }, levels = TestApp.Everywhere })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = "viv" })).EnsureSuccessStatusCode();
        var viv = app.Page();
        (await viv.PostAsJsonAsync("/api/signin", new { username = "viv", password = "view password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(viv, "view password");
        (await viv.GetAsync("/api/imaging")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await viv.PostAsJsonAsync("/api/imaging/setups", Setup(new { kind = "updates" }, "Mine"))).StatusCode);
    }

    [Fact]
    public async Task What_is_wrong_with_a_setup_is_said()
    {
        var admin = await Admin();
        object Block(string name, int steps = 1, string? id = null) => new { id, name, steps = Enumerable.Repeat(new { kind = "updates" }, steps) };
        async Task<string> Problem(object form)
        {
            var answer = await admin.PostAsJsonAsync("/api/imaging/setups", form);
            Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
            return (await Json(answer)).GetProperty("error").GetString()!;
        }

        await Saved(await admin.PostAsJsonAsync("/api/imaging/setups", new { name = "Office", blocks = new[] { Block("Updates") } }));
        var id = (await admin.GetFromJsonAsync<JsonElement>("/api/imaging")).GetProperty("blocks")[0].GetProperty("id").GetString();

        Assert.Equal("Name is required.", await Problem(new { name = " ", blocks = new[] { Block("A") } }));
        Assert.Equal("Names can be up to 80 characters.", await Problem(new { name = new string('x', 81), blocks = new[] { Block("A") } }));
        Assert.Equal("The description can be up to 200 characters.", await Problem(new { name = "A", about = new string('x', 201), blocks = new[] { Block("A") } }));
        Assert.Equal("A setup can have up to 10 blocks.", await Problem(new { name = "A", blocks = Enumerable.Range(0, 11).Select(i => Block($"B{i}")) }));
        Assert.Equal("A block can be in a setup only once.", await Problem(new { name = "A", blocks = new[] { Block("A", id: id), Block("B", id: id) } }));
        Assert.Equal("Each block needs a name.", await Problem(new { name = "A", blocks = new[] { Block("") } }));
        Assert.Equal("Add at least one step to A.", await Problem(new { name = "A", blocks = new[] { Block("A", 0) } }));
        Assert.Equal("A block can have up to 20 steps.", await Problem(new { name = "A", blocks = new[] { Block("A", 21) } }));
        Assert.Equal("A setup can have up to 60 steps.", await Problem(new { name = "A", blocks = Enumerable.Range(0, 4).Select(i => Block($"B{i}", 20)) }));
        Assert.Equal("That image no longer exists. Select another one.", await Problem(new { name = "A", image = "gone", blocks = new[] { Block("A") } }));
        Assert.Equal("A setup named office already exists.", await Problem(new { name = "office", blocks = new[] { Block("A") } }));
        Assert.Equal("That setup no longer exists.", await Problem(new { id = "gone", name = "A", blocks = new[] { Block("A") } }));
        Assert.Equal("One of its blocks no longer exists.", await Problem(new { name = "A", blocks = new[] { Block("A", id: "gone") } }));
        Assert.Equal("Two of its blocks have the same name.", await Problem(new { name = "A", blocks = new[] { Block("A"), Block("a ") } }));
        Assert.Equal("Another block is named updates.", await Problem(new { name = "A", blocks = new[] { Block("updates") } }));
        Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/imaging")).GetProperty("setups").EnumerateArray());
    }

    [Fact]
    public async Task A_job_can_turn_on_BitLocker_set_the_power_plan_and_remove_built_in_apps()
    {
        var admin = await Admin();
        var (_, pc) = await Computer("SHOP-PC");
        var r = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Lock it down", steps = new object[] { new { kind = "bitlocker" }, new { kind = "power", pick = "nonsense" }, new { kind = "apps" } }, all = true, when = "now",
        });
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        var texts = Texts(Assert.Single(await Take(pc)));
        Assert.Contains("Backup-BitLockerKeyProtector", texts); // the recovery key goes to Active Directory before BitLocker is turned on
        Assert.True(texts.IndexOf("Backup-BitLockerKeyProtector", StringComparison.Ordinal) < texts.IndexOf("Enable-BitLocker", StringComparison.Ordinal));
        Assert.Contains("381b4222-f694-41f0-9685-ff5bb260df2e", texts); // a setting it doesn't know is Balanced
        Assert.Contains("'Microsoft.BingNews'", texts); // games and consumer apps unless set otherwise
        Assert.DoesNotContain("Microsoft.DesktopAppInstaller", texts);
    }
}
