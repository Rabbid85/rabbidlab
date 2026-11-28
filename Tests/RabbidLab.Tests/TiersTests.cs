using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Computer tiers: the tier a computer gets by itself, who may work on it, and putting one in another tier by hand.</summary>
public sealed class TiersTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-tiers-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public TiersTests()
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

    private static async Task<string> Error(HttpResponseMessage r) => (await Json(r)).GetProperty("error").GetString()!;

    /// <summary>An administrator who has just confirmed who they are, with computers joining without approval.</summary>
    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        return admin;
    }

    private async Task<string> Computer(string computer, string os)
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.459" }));
        return j.GetProperty("id").GetString()!;
    }

    /// <summary>Someone signed in with one role of their own, in this tier, who has just confirmed who they are.</summary>
    private async Task<HttpClient> With(HttpClient admin, string name, int tier, params string[] permissions)
    {
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = $"{name}s", color = "#5FD4A0", tier, permissions })).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name })).EnsureSuccessStatusCode();
        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(page, $"{name} password");
        return page;
    }

    private static async Task<JsonElement> Listed(HttpClient page, string id) =>
        (await page.GetFromJsonAsync<JsonElement>("/api/clients")).EnumerateArray().Single(c => c.GetProperty("id").GetString() == id);

    private static Task<HttpResponseMessage> Restart(HttpClient page, params string[] clients) => page.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients });

    private static Task<HttpResponseMessage> Move(HttpClient page, int? tier, string? reason, params string[] clients) => page.PostAsJsonAsync("/api/clients/tier", new { clients, tier, reason });

    [Fact]
    public async Task A_Windows_Server_starts_in_tier_0_and_every_other_computer_in_tier_2()
    {
        var admin = await Admin();
        var dc = await Computer("DC01", "Windows Server 2016 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");

        var (server, shop) = (await Listed(admin, dc), await Listed(admin, pc));
        Assert.Equal((0, 0), (server.GetProperty("tier").GetInt32(), server.GetProperty("tierAuto").GetInt32()));
        Assert.Equal((2, 2), (shop.GetProperty("tier").GetInt32(), shop.GetProperty("tierAuto").GetInt32()));
        Assert.Equal(JsonValueKind.Null, shop.GetProperty("tierBy").ValueKind); // nobody put it there
    }

    [Fact]
    public async Task A_role_works_on_computers_in_its_own_tier_and_below_and_not_above()
    {
        var admin = await Admin();
        var dc = await Computer("DC01", "Windows Server 2016 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.actions", "seats.wmi", "seats.remove", "windows.view", "windows.change");

        // The page is told how far each of their device permissions reaches.
        var me = (await desk.GetFromJsonAsync<JsonElement>("/api/signin")).GetProperty("user").GetProperty("tiers");
        Assert.Equal(2, me.GetProperty("seats.actions").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await Restart(desk, pc)).StatusCode);
        var refused = await Restart(desk, dc);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("DC01", await Error(refused));
        Assert.Equal(HttpStatusCode.Forbidden, (await Restart(desk, pc, dc)).StatusCode); // one above them stops the lot
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/devices/wake", new { clients = new[] { dc } })).StatusCode);

        // A WMI query answers for that computer with why, like one that's offline.
        var wmi = (await Json(await desk.PostAsJsonAsync("/api/devices/wmi", new { clients = new[] { dc }, query = "SELECT * FROM Win32_OperatingSystem" }))).GetProperty("results")[0];
        Assert.False(wmi.GetProperty("ok").GetBoolean());
        Assert.Contains("tier 0", wmi.GetProperty("error").GetString());

        // Its accounts, its uninstall lock and removing it are work on it too. Seeing it is not.
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync($"/api/windows/{dc}/accounts/guest/enable", new { on = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync($"/api/clients/{dc}/removal", new { allow = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsync($"/api/clients/{dc}/code", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsync($"/api/clients/{dc}/remove", null)).StatusCode);
        Assert.Equal("DC01", (await Listed(desk, dc)).GetProperty("computer").GetString());

        Assert.Equal(HttpStatusCode.OK, (await Restart(admin, pc, dc)).StatusCode);
    }

    [Fact]
    public async Task A_computer_is_put_in_another_tier_by_hand_and_goes_back_to_its_own()
    {
        var admin = await Admin();
        var pc = await Computer("PC-LATHE", "Windows 7 Professional");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.actions");
        Assert.Equal(HttpStatusCode.OK, (await Restart(desk, pc)).StatusCode);

        // It decides who runs code where, so it takes confirming who's asking.
        var cold = await app.SignedIn(confirmed: false);
        var asked = await Move(cold, 0, null, pc);
        Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);
        Assert.True((await Json(asked)).TryGetProperty("confirm", out _));

        (await Move(admin, 0, "Runs the lathe. Do not touch.", pc)).EnsureSuccessStatusCode();
        var lathe = await Listed(admin, pc);
        Assert.Equal((0, 2), (lathe.GetProperty("tier").GetInt32(), lathe.GetProperty("tierAuto").GetInt32()));
        Assert.Equal(("admin", "Runs the lathe. Do not touch."), (lathe.GetProperty("tierBy").GetString(), lathe.GetProperty("tierWhy").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await Restart(desk, pc)).StatusCode);
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "client.tier" && e.Title.Contains("PC-LATHE") && e.Title.Contains("tier 0"));

        // Back in the tier it gets by itself, with nothing to say why, it follows the rule again.
        (await Move(admin, 2, null, pc)).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await Listed(admin, pc)).GetProperty("tierBy").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await Restart(desk, pc)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await Move(admin, 3, null, pc)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Move(desk, 1, null, pc)).StatusCode); // the role doesn't allow changing tiers
    }

    [Fact]
    public async Task Someone_moves_a_computer_only_between_the_tiers_their_own_roles_work_on()
    {
        var admin = await Admin();
        var fs = await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var lead = await With(admin, "lead", 1, "seats.view", "seats.actions", "seats.tiers");

        (await Move(lead, 1, "The shop's till.", pc)).EnsureSuccessStatusCode();
        Assert.Equal(1, (await Listed(admin, pc)).GetProperty("tier").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await Move(lead, 0, null, pc)).StatusCode); // above their own tier
        Assert.Equal(HttpStatusCode.Forbidden, (await Move(lead, 1, null, fs)).StatusCode); // a computer above them
        Assert.Equal(0, (await Listed(admin, fs)).GetProperty("tier").GetInt32());

        // A server moved down a tier is theirs to work on from then.
        Assert.Equal(HttpStatusCode.Forbidden, (await Restart(lead, fs)).StatusCode);
        (await Move(admin, 1, null, fs)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await Restart(lead, fs)).StatusCode);
    }

    [Fact]
    public async Task A_workflow_runs_only_on_the_computers_its_maker_reaches()
    {
        var admin = await Admin();
        var fs = await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.actions", "seats.workflows");

        var mine = (await Json(await desk.PostAsJsonAsync("/api/devices/workflows", new { name = "Restarts", on = true, when = "restart", steps = new object[] { new { kind = "restart" } } }))).GetProperty("id").GetString();
        var ran = await Json(await desk.PostAsync($"/api/devices/workflows/{mine}/run", null));
        Assert.Equal(1, ran.GetProperty("computers").GetInt32());
        var job = await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{ran.GetProperty("id").GetString()}");
        Assert.Equal(pc, job.GetProperty("targets")[0].GetProperty("client").GetString());

        // An administrator's reaches every tier, and someone below can't change it or turn it on. Turning it off is never held up.
        var theirs = (await Json(await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Patch", on = false, when = "updates", steps = new object[] { new { kind = "updates" } } }))).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync($"/api/devices/workflows/{theirs}/on", new { on = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/devices/workflows", new { id = theirs, name = "Patch", on = true, when = "updates", steps = new object[] { new { kind = "updates" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await desk.PostAsJsonAsync($"/api/devices/workflows/{theirs}/on", new { on = false })).StatusCode);
        Assert.Equal(2, (await Json(await admin.PostAsync($"/api/devices/workflows/{theirs}/run", null))).GetProperty("computers").GetInt32());
        Assert.NotEqual(fs, pc);
    }
}
