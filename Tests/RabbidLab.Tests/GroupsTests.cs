using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Groups of computers: the group a computer gets by itself, a role's level in each group, moving a computer by hand, and tiers turned into groups.</summary>
public sealed class GroupsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-groups-" + Guid.NewGuid().ToString("N"));
    private TestApp app;

    public GroupsTests()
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

    private async Task<(string Id, string Secret)> Joined(string computer, string os)
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.539" }));
        return (j.GetProperty("id").GetString()!, j.GetProperty("secret").GetString()!);
    }

    private async Task<string> Computer(string computer, string os) => (await Joined(computer, os)).Id;

    /// <summary>A role with these levels in the groups (by group id) and these permissions. Its id.</summary>
    private static async Task<string> Role(HttpClient admin, string name, int tier, Dictionary<string, int> levels, params string[] permissions)
    {
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name, color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name, color = "#5FD4A0", tier, permissions, levels })).EnsureSuccessStatusCode();
        return role;
    }

    /// <summary>Someone signed in with these roles, who has just confirmed who they are.</summary>
    private async Task<HttpClient> SignedIn(HttpClient admin, string name, params string[] roles)
    {
        app.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        foreach (var role in roles)
        {
            (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name })).EnsureSuccessStatusCode();
        }
        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(page, $"{name} password");
        return page;
    }

    /// <summary>Someone signed in with one role of their own, in role tier 2.</summary>
    private async Task<HttpClient> With(HttpClient admin, string name, Dictionary<string, int> levels, params string[] permissions) =>
        await SignedIn(admin, name, await Role(admin, $"{name}s", 2, levels, permissions));

    private static async Task<JsonElement[]> List(HttpClient page) => [.. (await page.GetFromJsonAsync<JsonElement>("/api/clients")).EnumerateArray()];

    private static async Task<JsonElement> Listed(HttpClient page, string id) => (await List(page)).Single(c => c.GetProperty("id").GetString() == id);

    private static async Task<JsonElement> Group(HttpClient page, string id) =>
        (await page.GetFromJsonAsync<JsonElement>("/api/devices/groups")).GetProperty("groups").EnumerateArray().Single(g => g.GetProperty("id").GetString() == id);

    private static Task<HttpResponseMessage> Restart(HttpClient page, params string[] clients) => page.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients });

    private static Task<HttpResponseMessage> Move(HttpClient page, string? group, string? reason, params string[] clients) => page.PostAsJsonAsync("/api/clients/group", new { clients, group, reason });

    private static Task<HttpResponseMessage> Levels(HttpClient page, string role, string name, Dictionary<string, int> levels, int? newGroups = null) =>
        page.PostAsJsonAsync($"/api/roles/{role}", new { name, color = "#5FD4A0", levels, newGroups });

    [Fact]
    public async Task A_computer_goes_in_the_group_that_what_it_is_gives_it()
    {
        var admin = await Admin();
        var (dc, dcSecret) = await Joined("DC01", "Windows Server 2016 Standard");
        var (lt, ltSecret) = await Joined("SALES-LT", "Windows 11 Pro");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");

        // A Windows Server is in Servers and everything else in Workstations, until its client says more.
        Assert.Equal(("servers", "workstations", "workstations"),
            ((await Listed(admin, dc)).GetProperty("group").GetString(), (await Listed(admin, lt)).GetProperty("group").GetString(), (await Listed(admin, pc)).GetProperty("group").GetString()));

        async Task CheckIn(string id, string secret, object said)
        {
            var client = app.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
            (await client.PostAsJsonAsync("/api/clients/checkin", said)).EnsureSuccessStatusCode();
        }
        await CheckIn(dc, dcSecret, new { computer = "DC01", os = "Windows Server 2016 Standard", version = "1.1.539", dc = true });
        await CheckIn(lt, ltSecret, new { computer = "SALES-LT", os = "Windows 11 Pro", version = "1.1.539", laptop = true });

        var (controller, laptop) = (await Listed(admin, dc), await Listed(admin, lt));
        Assert.Equal(("dcs", "dcs"), (controller.GetProperty("group").GetString(), controller.GetProperty("groupAuto").GetString()));
        Assert.Equal("laptops", laptop.GetProperty("group").GetString());
        Assert.Equal(JsonValueKind.Null, laptop.GetProperty("groupBy").ValueKind); // nobody put it there

        // The four groups computers go into by themselves are always there, one inside another, each with its rule and what it holds.
        var groups = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/groups")).GetProperty("groups").EnumerateArray().ToList();
        Assert.Equal(["servers", "dcs", "workstations", "laptops"], groups.Select(g => g.GetProperty("id").GetString()));
        Assert.Equal(("servers", "It is a domain controller", 1), (groups[1].GetProperty("parent").GetString(), groups[1].GetProperty("rule").GetString(), groups[1].GetProperty("computers").GetInt32()));
        Assert.Equal((0, 1, 1), (groups[0].GetProperty("computers").GetInt32(), groups[2].GetProperty("computers").GetInt32(), groups[3].GetProperty("computers").GetInt32()));
    }

    [Fact]
    public async Task A_level_caps_what_a_role_s_own_permissions_do_in_a_group()
    {
        var admin = await Admin();
        var fs = await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        // View on servers, View and run on workstations.
        var desk = await With(admin, "desk", new() { ["servers"] = 1, ["workstations"] = 2 }, "seats.view", "seats.actions", "seats.wmi", "seats.remove", "seats.fields", "windows.view", "windows.change");

        // The page is told which of their device permissions work in each group. A group inside another follows it.
        async Task<string[]> Works(string group) => [.. (await Group(desk, group)).GetProperty("works").EnumerateArray().Select(p => p.GetString()!)];
        Assert.Equal(["seats.view", "windows.view"], await Works("servers"));
        Assert.Equal(await Works("servers"), await Works("dcs"));
        Assert.Contains("seats.actions", await Works("laptops"));
        Assert.DoesNotContain("seats.remove", await Works("workstations"));

        // Run: restarts, WMI and local accounts on a workstation. Not on a server it only views.
        Assert.Equal(HttpStatusCode.OK, (await Restart(desk, pc)).StatusCode);
        var refused = await Restart(desk, fs);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("FS01", await Error(refused));
        Assert.Contains("Servers", await Error(await Restart(desk, fs)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Restart(desk, pc, fs)).StatusCode); // one beyond their level stops the lot
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/devices/wake", new { clients = new[] { fs } })).StatusCode);
        var wmi = (await Json(await desk.PostAsJsonAsync("/api/devices/wmi", new { clients = new[] { fs }, query = "SELECT * FROM Win32_OperatingSystem" }))).GetProperty("results")[0];
        Assert.False(wmi.GetProperty("ok").GetBoolean());
        Assert.Contains("Servers", wmi.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync($"/api/windows/{fs}/accounts/guest/enable", new { on = false })).StatusCode);

        // Change and Remove are further up than View and run, on the workstation too, whatever the role's permissions say.
        var tag = (await Json(await admin.PostAsJsonAsync("/api/devices/fields", new { name = "Asset tag", kind = "text", on = "all" }))).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync($"/api/clients/{pc}/fields", new { field = tag, value = "AMW-1" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsync($"/api/clients/{pc}/remove", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/notes", new { on = $"seat:{pc}", text = "Fan is loud" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await desk.GetAsync($"/api/notes?on=seat:{pc}")).StatusCode);

        // Seeing the server is not working on it.
        Assert.Equal("FS01", (await Listed(desk, fs)).GetProperty("computer").GetString());
        Assert.Equal(HttpStatusCode.OK, (await desk.GetAsync($"/api/clients/{fs}/inventory")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Restart(admin, pc, fs)).StatusCode);
    }

    [Fact]
    public async Task A_decommissioned_computer_is_only_removed_by_a_role_that_reaches_its_group()
    {
        var admin = await Admin();
        var id = await Computer("PC-01", "Windows 11 Pro");
        (await admin.PostAsync($"/api/clients/{id}/decommission", null)).EnsureSuccessStatusCode();
        var viewer = await With(admin, "viewer", new() { [DeviceGroups.Workstations] = DeviceGroups.View }, "seats.view", "seats.remove");

        var refused = await viewer.PostAsync($"/api/clients/{id}/remove", null);
        var allowed = await admin.PostAsync($"/api/clients/{id}/remove", null);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task No_access_hides_a_computer_everywhere_and_one_role_s_permission_never_joins_another_s_level()
    {
        var admin = await Admin();
        var fs = await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var runs = await Role(admin, "Runners", 2, new() { ["workstations"] = 4 }, "seats.view", "seats.actions", "seats.wmi", "windows.view");
        var desk = await SignedIn(admin, "desk", runs);
        var job = (await Json(await Restart(admin, fs))).GetProperty("id").GetString();
        (await admin.PostAsJsonAsync("/api/notes", new { on = $"seat:{fs}", text = "Holds the payroll share" })).EnsureSuccessStatusCode();

        // Not in any list, and every route that names it answers as if it weren't there.
        Assert.Equal(["SHOP-PC"], (await List(desk)).Select(c => c.GetProperty("computer").GetString()));
        Assert.DoesNotContain("FS01", await desk.GetStringAsync("/api/windows/computers"));
        Assert.DoesNotContain("FS01", await desk.GetStringAsync("/api/devices/jobs"));
        Assert.Equal(0, (await Group(desk, "servers")).GetProperty("computers").GetInt32());
        foreach (var hidden in new[] { await desk.GetAsync($"/api/clients/{fs}/inventory"), await desk.GetAsync($"/api/clients/{fs}/activity"), await desk.GetAsync($"/api/clients/{fs}/tools/processes"),
            await desk.GetAsync($"/api/windows/{fs}/accounts"), await desk.GetAsync($"/api/notes?on=seat:{fs}"), await desk.GetAsync($"/api/devices/jobs/{job}"), await Restart(desk, fs) })
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }
        var wmi = (await Json(await desk.PostAsJsonAsync("/api/devices/wmi", new { clients = new[] { fs }, query = "SELECT * FROM Win32_OperatingSystem" }))).GetProperty("results")[0];
        Assert.Equal("", wmi.GetProperty("computer").GetString()); // not even its name

        // cancelling a job on both only cancels it for the one they can see
        var shared = (await Json(await Restart(admin, pc, fs))).GetProperty("id").GetString();
        var cancelled = await Json(await desk.PostAsync($"/api/devices/jobs/{shared}/cancel", null));
        Assert.Equal(1, cancelled.GetProperty("cancelled").GetInt32());
        var states = (await Json(await admin.GetAsync($"/api/devices/jobs/{shared}"))).GetProperty("targets").EnumerateArray();
        Assert.Equal(["cancelled", "waiting"], states.Select(target => target.GetProperty("state").GetString()));

        // A second role that sees the servers, and has no restart of its own, does not lend its level to the first role's restart.
        var looks = await Role(admin, "Lookers", 2, new() { ["servers"] = 4 }, "seats.view");
        var both = await SignedIn(admin, "both", runs, looks);
        Assert.Equal(["FS01", "SHOP-PC"], (await List(both)).Select(c => c.GetProperty("computer").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await Restart(both, fs)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Restart(both, pc)).StatusCode);
    }

    [Fact]
    public async Task A_new_group_is_closed_to_every_role_until_one_is_given_a_level_there()
    {
        var admin = await Admin();
        var pc = await Computer("CEO-PC", "Windows 11 Pro");
        var role = await Role(admin, "Desk", 2, new() { ["workstations"] = 4 }, "seats.view", "seats.actions", "seats.groups");
        var desk = await SignedIn(admin, "desk", role);

        // It decides who runs code where, so moving a computer takes confirming who's asking.
        var cold = await app.SignedIn(confirmed: false);
        var asked = await Move(cold, "servers", null, pc);
        Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);
        Assert.True((await Json(asked)).TryGetProperty("confirm", out _));

        // A group of its own starts with nobody in it but Administrator. The computer put there is gone for the help desk.
        var ceo = (await Json(await admin.PostAsJsonAsync("/api/devices/groups", new { name = "CEO computers" }))).GetProperty("id").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await Restart(desk, pc)).StatusCode);
        (await Move(admin, ceo, "The owner's own PC.", pc)).EnsureSuccessStatusCode();
        var moved = await Listed(admin, pc);
        Assert.Equal((ceo, "workstations"), (moved.GetProperty("group").GetString(), moved.GetProperty("groupAuto").GetString()));
        Assert.Equal(("admin", "The owner's own PC."), (moved.GetProperty("groupBy").GetString(), moved.GetProperty("groupWhy").GetString()));
        Assert.Empty(await List(desk));
        Assert.Equal(HttpStatusCode.NotFound, (await Restart(desk, pc)).StatusCode);
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "client.group" && e.Title == "Moved CEO-PC from Workstations to CEO computers");

        // Given View and run there, the role works on it again, and still cannot move it: that takes View, run and change, where it is and where it goes.
        (await Levels(admin, role, "Desk", new() { ["workstations"] = 4, [ceo] = 2 })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await Restart(desk, pc)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Move(desk, null, null, pc)).StatusCode);
        (await Levels(admin, role, "Desk", new() { ["workstations"] = 4, [ceo] = 3 })).EnsureSuccessStatusCode();
        var into = await Move(desk, "servers", null, pc);
        Assert.Equal(HttpStatusCode.Forbidden, into.StatusCode);
        Assert.Contains("Servers", await Error(into));
        Assert.Equal(HttpStatusCode.BadRequest, (await Move(desk, "no-such-group", null, pc)).StatusCode);

        // No group: back where it belongs by itself, with nobody's name on it.
        (await Move(desk, null, null, pc)).EnsureSuccessStatusCode();
        var back = await Listed(admin, pc);
        Assert.Equal("workstations", back.GetProperty("group").GetString());
        Assert.Equal(JsonValueKind.Null, back.GetProperty("groupBy").ValueKind);
    }

    [Fact]
    public async Task A_level_is_set_only_up_to_the_setter_s_own_and_raising_one_takes_confirming()
    {
        var admin = await Admin();
        var lead = await SignedIn(admin, "lead", await Role(admin, "Leads", 1, new() { ["servers"] = 1, ["workstations"] = 2 }, "access.view", "access.roles", "seats.view", "seats.actions"));
        var desk = await Role(admin, "Desk", 2, [], "seats.view");

        (await Levels(lead, desk, "Desk", new() { ["workstations"] = 2 })).EnsureSuccessStatusCode();
        var over = await Levels(lead, desk, "Desk", new() { ["workstations"] = 3 });
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("only up to your own roles' level there (View and run)", await Error(over));
        Assert.Equal(HttpStatusCode.BadRequest, (await Levels(lead, desk, "Desk", new() { ["workstations"] = 2, ["servers"] = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Levels(lead, desk, "Desk", new() { ["workstations"] = 2 }, newGroups: 1)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Levels(lead, desk, "Desk", new() { ["workstations"] = 2, ["nowhere"] = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Levels(lead, desk, "Desk", new() { ["workstations"] = 5 })).StatusCode);

        // A group inside another follows it until the role has a level of its own there.
        static (int Level, bool Own) Of(JsonElement group, string role) =>
            group.GetProperty("roles").EnumerateArray().Where(r => r.GetProperty("id").GetString() == role).Select(r => (r.GetProperty("level").GetInt32(), r.GetProperty("own").GetBoolean())).Single();
        Assert.Equal((2, false), Of(await Group(admin, "laptops"), desk));
        (await Levels(admin, desk, "Desk", new() { ["workstations"] = 2, ["laptops"] = 0 })).EnsureSuccessStatusCode();
        Assert.Equal((0, true), Of(await Group(admin, "laptops"), desk));
        Assert.Equal((4, true), Of(await Group(admin, "laptops"), "admin"));

        // More in a group is a grant: it takes Confirm it's you. Less does not.
        var cold = await app.SignedIn(confirmed: false);
        var raise = await Levels(cold, desk, "Desk", new() { ["workstations"] = 4 });
        Assert.Equal(HttpStatusCode.Forbidden, raise.StatusCode);
        Assert.True((await Json(raise)).TryGetProperty("confirm", out _));
        (await Levels(cold, desk, "Desk", new() { ["workstations"] = 1, ["laptops"] = 0 })).EnsureSuccessStatusCode();
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "role.change" && e.Detail?.Contains("Device access: Workstations from View and run to View") == true);
    }

    [Fact]
    public async Task Groups_are_made_inside_one_another_renamed_and_deleted_only_when_they_hold_nothing()
    {
        var admin = await Admin();
        var pc = await Computer("KIOSK-1", "Windows 11 Pro");
        var role = await Role(admin, "Desk", 2, new() { ["workstations"] = 2 }, "seats.view", "seats.actions");
        var desk = await SignedIn(admin, "desk", role);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/devices/groups", new { name = "Mine" })).StatusCode); // it takes Change client settings

        var kiosks = (await Json(await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Kiosks", parent = "workstations" }))).GetProperty("id").GetString()!;
        Assert.Contains("already exists", await Error(await admin.PostAsJsonAsync("/api/devices/groups", new { name = "kiosks" })));
        Assert.Contains("inside another group", await Error(await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Lobby", parent = kiosks })));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/devices/groups", new { name = "" })).StatusCode);

        // Inside Workstations it has Workstations' level in every role, so the help desk works on what goes in it.
        (await Move(admin, kiosks, null, pc)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await Restart(desk, pc)).StatusCode);
        (await admin.PostAsJsonAsync("/api/devices/groups", new { id = kiosks, name = "Lobby kiosks" })).EnsureSuccessStatusCode();
        Assert.Equal(("Lobby kiosks", 1), ((await Group(admin, kiosks)).GetProperty("name").GetString(), (await Group(admin, kiosks)).GetProperty("computers").GetInt32()));

        Assert.Contains("cannot be deleted", await Error(await admin.PostAsync("/api/devices/groups/workstations/delete", null)));
        Assert.Contains("holds 1 computer", await Error(await admin.PostAsync($"/api/devices/groups/{kiosks}/delete", null)));
        (await Levels(admin, role, "Desk", new() { ["workstations"] = 2, [kiosks] = 1 })).EnsureSuccessStatusCode();
        (await Move(admin, null, null, pc)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/devices/groups/{kiosks}/delete", null)).EnsureSuccessStatusCode();
        Assert.DoesNotContain(kiosks, await admin.GetStringAsync("/api/devices/groups"));
        Assert.False((await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("id").GetString() == role).GetProperty("levels").TryGetProperty(kiosks, out _));
    }

    [Fact]
    public async Task A_workflow_runs_only_on_computers_where_its_maker_may_do_its_steps()
    {
        var admin = await Admin();
        var fs = await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var desk = await With(admin, "desk", new() { ["servers"] = 1, ["workstations"] = 2 }, "seats.view", "seats.actions", "seats.workflows");

        var (restart, patch) = (await TestApp.Job(admin, "Restart it", new { kind = "restart" }), await TestApp.Job(admin, "Install updates", new { kind = "updates" }));
        Task<HttpResponseMessage> Saves(object on) => desk.PostAsJsonAsync("/api/devices/workflows", on);
        Assert.Equal(HttpStatusCode.Forbidden, (await Saves(new { name = "Restarts", on = true, when = "restart", all = true, jobs = new[] { restart } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Saves(new { name = "Restarts", on = true, when = "restart", clients = new[] { fs, pc }, jobs = new[] { restart } })).StatusCode);
        var mine = (await Json(await Saves(new { name = "Restarts", on = true, when = "restart", groups = new[] { "workstations", "laptops" }, jobs = new[] { restart } }))).GetProperty("id").GetString();
        var ran = await Json(await desk.PostAsync($"/api/devices/workflows/{mine}/run", null));
        Assert.Equal(1, ran.GetProperty("computers").GetInt32());
        Assert.Equal([pc], app.Services.GetRequiredService<JobHistory>().Find(ran.GetProperty("id").GetString()!)!.Everyone());

        // A group made inside one it runs on is part of it. A group of its own is not.
        var kiosks = (await Json(await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Kiosks", parent = "workstations" }))).GetProperty("id").GetString()!;
        var ceo = (await Json(await admin.PostAsJsonAsync("/api/devices/groups", new { name = "CEO computers" }))).GetProperty("id").GetString()!;
        var workflow = app.Services.GetRequiredService<Workflows>().Find(mine)!;
        Assert.Equal(["laptops", "workstations", kiosks], app.Services.GetRequiredService<Jobs>().Reaches(workflow).Order(StringComparer.Ordinal).OrderBy(g => g == kiosks));
        Assert.DoesNotContain(ceo, app.Services.GetRequiredService<Jobs>().Reaches(workflow));

        // An administrator's workflow runs in every group, and someone whose roles don't can't change it or turn it on. Turning it off is never held up.
        var theirs = (await Json(await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Patch", on = false, when = "updates", all = true, jobs = new[] { patch } }))).GetProperty("id").GetString();
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync($"/api/devices/workflows/{theirs}/on", new { on = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync("/api/devices/workflows", new { id = theirs, name = "Patch", on = true, when = "updates", groups = new[] { "workstations" }, jobs = new[] { patch } })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await desk.PostAsJsonAsync($"/api/devices/workflows/{theirs}/on", new { on = false })).StatusCode);
        Assert.Equal(2, (await Json(await admin.PostAsync($"/api/devices/workflows/{theirs}/run", null))).GetProperty("computers").GetInt32());
        Assert.NotEqual(fs, pc);
    }

    [Fact]
    public async Task Tiers_become_groups_and_every_role_keeps_what_it_did()
    {
        var admin = await Admin();
        var fs = await Computer("FS01", "Windows Server 2022 Standard");
        var old = await Computer("OLD-SRV", "Windows Server 2012 R2 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var till = await Computer("TILL-PC", "Windows 11 Pro");
        var lathe = await Computer("LATHE-PC", "Windows 7 Professional");
        var leads = await Role(admin, "Leads", 1, [], "seats.view", "seats.actions", "seats.groups");
        var desks = await Role(admin, "Desks", 2, [], "seats.view", "seats.actions");
        app.Services.GetRequiredService<Accounts>().Add("lead", "lead password", Roles.User);
        app.Services.GetRequiredService<Accounts>().Add("desk", "desk password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{leads}/members", new { kind = "local", name = "lead" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/roles/{desks}/members", new { kind = "local", name = "desk" })).EnsureSuccessStatusCode();
        var flow = await TestApp.Flow(admin, "Restarts", "restart", on: true, new { kind = "restart" });
        (await admin.PostAsJsonAsync("/api/devices/watch", new { name = "AnyDesk", matches = new[] { new { by = "publisher", value = "AnyDesk Software GmbH" } } })).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Clients>().Flush();
        app.Dispose();

        // The files as 1.1.538 wrote them: roles at version 8 with Change computer tiers, computers someone had put in a tier, and a workflow and a watched program for one tier.
        static void Rewrite(string path, Action<JsonNode> change)
        {
            var node = JsonNode.Parse(File.ReadAllText(path))!;
            change(node);
            File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Delete(path + ".bak");
        }
        File.Delete(Path.Combine(data, "groups.json"));
        Rewrite(Path.Combine(data, "roles.json"), f =>
        {
            f["version"] = 8;
            foreach (var r in f["roles"]!.AsArray())
            {
                r!.AsObject().Remove("levels");
                r.AsObject().Remove("newGroups");
                var permissions = r["permissions"]!.AsArray();
                if (permissions.FirstOrDefault(p => p!.GetValue<string>() == "seats.groups") is { } renamed)
                {
                    permissions[permissions.IndexOf(renamed)] = "seats.tiers";
                }
            }
        });
        Rewrite(Path.Combine(data, "clients.json"), f =>
        {
            void Tier(string id, int tier, string? why)
            {
                var c = f["clients"]!.AsArray().Single(x => x!["id"]!.GetValue<string>() == id)!;
                (c["tier"], c["tierBy"], c["tierAt"], c["tierWhy"]) = (tier, "admin", "2026-12-01T10:00:00Z", why);
            }
            Tier(old, 2, null); // a server someone lowered
            Tier(till, 1, "The shop's till.");
            Tier(lathe, 0, "Runs the lathe. Do not touch.");
        });
        Rewrite(Path.Combine(data, "workflows.json"), f => f["workflows"]!.AsArray().Single()!["tier"] = 2);
        Rewrite(Path.Combine(data, "watch.json"), f => f["programs"]!.AsArray().Single(p => p!["name"]!.GetValue<string>() == "AnyDesk")!["tier"] = 0);

        app = new TestApp(data);
        admin = await app.SignedIn();
        async Task<HttpClient> As(string name)
        {
            var page = app.Page();
            (await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" })).EnsureSuccessStatusCode();
            await TestApp.Confirm(page, $"{name} password");
            return page;
        }
        var (lead, desk) = (await As("lead"), await As("desk"));

        // Tier 0 is Servers, tier 2 is Workstations, and what was put in tier 1 has a group of its own. Whoever put a computer somewhere, and why, comes along.
        string GroupOf(JsonElement c) => c.GetProperty("group").GetString()!;
        Assert.Equal(("servers", "workstations", "workstations", "tier1", "servers"),
            (GroupOf(await Listed(admin, fs)), GroupOf(await Listed(admin, old)), GroupOf(await Listed(admin, pc)), GroupOf(await Listed(admin, till)), GroupOf(await Listed(admin, lathe))));
        Assert.Equal(("admin", "The shop's till."), ((await Listed(admin, till)).GetProperty("groupBy").GetString(), (await Listed(admin, till)).GetProperty("groupWhy").GetString()));
        Assert.Equal(JsonValueKind.Null, (await Listed(admin, pc)).GetProperty("groupBy").ValueKind);
        Assert.Equal("Tier 1", (await Group(admin, "tier1")).GetProperty("name").GetString());

        // Every role still sees every computer, and works where its tier did: tier 1 on tiers 1 and 2, tier 2 on tier 2 alone, nobody but Administrator on tier 0.
        Assert.Equal(5, (await List(lead)).Length);
        Assert.Equal(5, (await List(desk)).Length);
        async Task<HttpStatusCode[]> Reach(HttpClient page) => [(await Restart(page, pc)).StatusCode, (await Restart(page, old)).StatusCode, (await Restart(page, till)).StatusCode, (await Restart(page, fs)).StatusCode, (await Restart(page, lathe)).StatusCode];
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden], await Reach(lead));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden], await Reach(desk));
        Assert.All(await Reach(admin), status => Assert.Equal(HttpStatusCode.OK, status));

        // Change computer tiers is Change computer groups, and moves a computer between the groups the role works in.
        (await Move(lead, "workstations", null, till)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await Move(lead, "servers", null, till)).StatusCode);

        // The workflow that ran on tier 2 runs on Workstations and Laptops, and the program watched on tier 0 is watched on Servers.
        var saved = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/workflows")).EnumerateArray().Single(w => w.GetProperty("id").GetString() == flow);
        Assert.Equal(["workstations", "laptops"], saved.GetProperty("groups").EnumerateArray().Select(g => g.GetString()));
        var watched = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch")).GetProperty("programs").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "AnyDesk");
        Assert.Equal("servers", watched.GetProperty("group").GetString());
    }
}
