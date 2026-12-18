using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Device policies: the policy a computer gets from its group, what each part of it does at check-in and on the server, a role's level for each policy, and the lab-wide settings turned into the two starting policies.</summary>
public sealed class PoliciesTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-policies-" + Guid.NewGuid().ToString("N"));
    private TestApp app;

    public PoliciesTests()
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
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.540" }));
        return (j.GetProperty("id").GetString()!, j.GetProperty("secret").GetString()!);
    }

    private HttpClient As((string Id, string Secret) computer)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{computer.Id}:{computer.Secret}");
        return client;
    }

    /// <summary>What a computer is told at its check-in.</summary>
    private async Task<JsonElement> CheckIn((string Id, string Secret) computer, string name, string os) =>
        await Json(await As(computer).PostAsJsonAsync("/api/clients/checkin", new { computer = name, os, version = "1.1.540" }));

    /// <summary>A role in tier 2 with these levels for the policies (by policy id), this level for new ones, these levels in the groups and these permissions. Its id.</summary>
    private static async Task<string> Role(HttpClient admin, string name, Dictionary<string, int> policies, int newPolicies, Dictionary<string, int> levels, params string[] permissions)
    {
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name, color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name, color = "#5FD4A0", tier = 2, permissions, levels, policies, newPolicies })).EnsureSuccessStatusCode();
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

    private static async Task<JsonElement> Read(HttpClient page) => await page.GetFromJsonAsync<JsonElement>("/api/devices/policies");

    private static async Task<JsonElement> Policy(HttpClient page, string id) => (await Read(page)).GetProperty("policies").EnumerateArray().Single(p => p.GetProperty("id").GetString() == id);

    private static async Task<JsonElement> Group(HttpClient page, string id) => (await Read(page)).GetProperty("groups").EnumerateArray().Single(g => g.GetProperty("id").GetString() == id);

    private static Task<HttpResponseMessage> Change(HttpClient page, string id, object what) => page.PostAsJsonAsync($"/api/devices/policies/{id}", what);

    private static Task<HttpResponseMessage> Use(HttpClient page, string group, string? policy) => page.PostAsJsonAsync("/api/devices/policies/use", new { group, policy });

    private static async Task<string> Copy(HttpClient page, string name, string from) =>
        (await Json(await page.PostAsJsonAsync("/api/devices/policies", new { name, from }))).GetProperty("id").GetString()!;

    private static string[] Ids(JsonElement list) => [.. list.EnumerateArray().Select(x => x.GetString()!)];

    [Fact]
    public async Task There_are_two_policies_to_start_with_and_a_computer_gets_the_one_of_its_group()
    {
        var admin = await Admin();
        var fs = await Joined("FS01", "Windows Server 2022 Standard");
        var pc = await Joined("SHOP-PC", "Windows 11 Pro");

        // One for Servers and one for Workstations, both set as a new install is, and the groups inside those two use the same.
        var got = await Read(admin);
        Assert.Equal(["Servers", "Workstations"], got.GetProperty("policies").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        var servers = await Policy(admin, "servers");
        Assert.Equal(("end", 15, true, "all", 30), (servers.GetProperty("watch").GetString(), servers.GetProperty("offline").GetInt32(), servers.GetProperty("help").GetBoolean(),
            servers.GetProperty("pictures").GetString(), servers.GetProperty("unlock").GetInt32()));
        Assert.Equal(["servers"], Ids(servers.GetProperty("groups")));
        Assert.Equal(["servers", "dcs"], Ids(servers.GetProperty("reach")));
        Assert.Equal(1, servers.GetProperty("computers").GetInt32());
        Assert.Equal(("workstations", "workstations"), ((await Group(admin, "laptops")).GetProperty("gets").GetString(), (await Group(admin, "workstations")).GetProperty("policy").GetString()));
        Assert.Equal(JsonValueKind.Null, (await Group(admin, "laptops")).GetProperty("policy").ValueKind);
        var listed = (await admin.GetFromJsonAsync<JsonElement>("/api/clients")).EnumerateArray().ToDictionary(c => c.GetProperty("computer").GetString()!, c => c.GetProperty("policy").GetString());
        Assert.Equal(("servers", "workstations"), (listed["FS01"], listed["SHOP-PC"]));

        // What the Servers policy sets reaches the server at its check-in, and nothing else.
        (await Change(admin, "servers", new { help = false, pictures = "never", unlock = 0, watch = "off" })).EnsureSuccessStatusCode();
        var (server, shop) = (await CheckIn(fs, "FS01", "Windows Server 2022 Standard"), await CheckIn(pc, "SHOP-PC", "Windows 11 Pro"));
        Assert.Equal((0, false, "never", 0), (server.GetProperty("unlockAfterDays").GetInt32(), server.GetProperty("help").GetProperty("on").GetBoolean(),
            server.GetProperty("help").GetProperty("pictures").GetString(), server.GetProperty("watch").GetProperty("programs").GetArrayLength()));
        Assert.Equal((30, true, "all"), (shop.GetProperty("unlockAfterDays").GetInt32(), shop.GetProperty("help").GetProperty("on").GetBoolean(), shop.GetProperty("help").GetProperty("pictures").GetString()));
        Assert.Contains(shop.GetProperty("watch").GetProperty("programs").EnumerateArray(), p => p.GetProperty("end").GetBoolean());
        Assert.Contains("turned off", await Error(await As(fs).PostAsJsonAsync("/api/clients/help", new { title = "The share is gone" })));
        Assert.DoesNotContain("turned off", await Error(await As(pc).PostAsJsonAsync("/api/clients/help", new { title = "The printer is stuck" })));

        // Only report: the client still looks, and neither ends a program nor blocks the network over one.
        (await Change(admin, "workstations", new { watch = "report" })).EnsureSuccessStatusCode();
        var reported = (await CheckIn(pc, "SHOP-PC", "Windows 11 Pro")).GetProperty("watch");
        Assert.NotEqual(shop.GetProperty("watch").GetProperty("stamp").GetString(), reported.GetProperty("stamp").GetString());
        Assert.NotEmpty(reported.GetProperty("programs").EnumerateArray());
        Assert.All(reported.GetProperty("programs").EnumerateArray(), p => Assert.False(p.GetProperty("end").GetBoolean() || p.GetProperty("block").GetBoolean()));

        // The installer says what removing this server means for the clients left behind from the longest lock in use: one policy never releases it.
        Assert.Equal(0, app.Services.GetRequiredService<Clients>().UnlockAfterDays);
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "policy.change" && e.Title == "Changed the device policy Servers" && e.Detail?.Contains("Uninstall lock: Never released.") == true);
        Assert.Equal(HttpStatusCode.BadRequest, (await Change(admin, "servers", new { offline = 7 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Change(admin, "servers", new { pictures = "some" })).StatusCode);
    }

    [Fact]
    public async Task A_group_inside_another_uses_its_policy_until_it_has_its_own_and_a_group_of_its_own_leaves_each_computer_what_it_is()
    {
        var admin = await Admin();
        var pc = await Joined("CEO-PC", "Windows 11 Pro");
        var fs = await Joined("CEO-SRV", "Windows Server 2022 Standard");
        (await Change(admin, "servers", new { unlock = 0 })).EnsureSuccessStatusCode();

        // A group of its own was given no policy: the workstation in it keeps Workstations' policy and the server Servers'.
        var ceo = (await Json(await admin.PostAsJsonAsync("/api/devices/groups", new { name = "CEO computers" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync("/api/clients/group", new { clients = new[] { pc.Id, fs.Id }, group = ceo })).EnsureSuccessStatusCode();
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), ((await Group(admin, ceo)).GetProperty("policy").ValueKind, (await Group(admin, ceo)).GetProperty("gets").ValueKind));
        Assert.Equal((30, 0), ((await CheckIn(pc, "CEO-PC", "Windows 11 Pro")).GetProperty("unlockAfterDays").GetInt32(), (await CheckIn(fs, "CEO-SRV", "Windows Server 2022 Standard")).GetProperty("unlockAfterDays").GetInt32()));

        // A copy starts with what it was copied from and no group. Given to the group, both computers get it.
        var hands = await Copy(admin, "Hands off", "workstations");
        Assert.Contains("already exists", await Error(await admin.PostAsJsonAsync("/api/devices/policies", new { name = "hands OFF", from = "servers" })));
        Assert.Empty(Ids((await Policy(admin, hands)).GetProperty("reach")));
        (await Change(admin, hands, new { unlock = 60, help = false })).EnsureSuccessStatusCode();
        (await Use(admin, ceo, hands)).EnsureSuccessStatusCode();
        Assert.Equal((60, 60), ((await CheckIn(pc, "CEO-PC", "Windows 11 Pro")).GetProperty("unlockAfterDays").GetInt32(), (await CheckIn(fs, "CEO-SRV", "Windows Server 2022 Standard")).GetProperty("unlockAfterDays").GetInt32()));
        Assert.Equal(2, (await Policy(admin, hands)).GetProperty("computers").GetInt32());

        // Laptops follows Workstations until it is given its own, and goes back when that is taken away.
        (await Use(admin, "laptops", hands)).EnsureSuccessStatusCode();
        Assert.Equal((hands, hands), ((await Group(admin, "laptops")).GetProperty("policy").GetString(), (await Group(admin, "laptops")).GetProperty("gets").GetString()));
        (await Use(admin, "laptops", null)).EnsureSuccessStatusCode();
        Assert.Equal("workstations", (await Group(admin, "laptops")).GetProperty("gets").GetString());

        // Servers and Workstations always have one, a policy in use is not deleted, and a deleted group leaves it.
        Assert.Contains("always has a policy", await Error(await Use(admin, "servers", null)));
        Assert.Contains("is used by CEO computers", await Error(await admin.PostAsync($"/api/devices/policies/{hands}/delete", null)));
        (await admin.PostAsJsonAsync("/api/clients/group", new { clients = new[] { pc.Id, fs.Id }, group = (string?) null })).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/devices/groups/{ceo}/delete", null)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/devices/policies/{hands}/delete", null)).EnsureSuccessStatusCode();
        Assert.DoesNotContain(hands, await admin.GetStringAsync("/api/devices/policies"));
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "policy.use" && e.Title == "Gave CEO computers the device policy Hands off");

        // Giving a group another policy changes everything its computers get at once, so it takes confirming who's asking.
        var cold = await app.SignedIn(confirmed: false);
        var asked = await Use(cold, "laptops", "servers");
        Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);
        Assert.True((await Json(asked)).TryGetProperty("confirm", out _));
    }

    [Fact]
    public async Task A_workflow_runs_only_where_the_policy_has_it_ticked()
    {
        var admin = await Admin();
        await Joined("FS01", "Windows Server 2022 Standard");
        var pc = await Joined("SHOP-PC", "Windows 11 Pro");
        var flow = (await Json(await admin.PostAsJsonAsync("/api/devices/workflows", new { name = "Restarts", on = true, when = "restart", steps = new object[] { new { kind = "restart" } } }))).GetProperty("id").GetString()!;
        async Task<JsonElement> Run() => await Json(await admin.PostAsync($"/api/devices/workflows/{flow}/run", null));

        // A workflow made later is ticked in every policy, and named there with its steps in words.
        Assert.Equal(2, (await Run()).GetProperty("computers").GetInt32());
        var named = (await Read(admin)).GetProperty("workflows").EnumerateArray().Single();
        Assert.Equal(("Restarts", "Restart"), (named.GetProperty("name").GetString(), named.GetProperty("steps")[0].GetString()));

        // Unticked in Servers, it leaves the server alone, run by hand too.
        (await Change(admin, "servers", new { workflow = flow, runs = false })).EnsureSuccessStatusCode();
        Assert.Equal([flow], Ids((await Policy(admin, "servers")).GetProperty("off")));
        var ran = await Run();
        Assert.Equal(1, ran.GetProperty("computers").GetInt32());
        Assert.Equal(pc.Id, (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{ran.GetProperty("id").GetString()}")).GetProperty("targets")[0].GetProperty("client").GetString());

        // Ticking it makes it run on those computers: that takes Manage workflows, being able to do its steps there by hand, and confirming. Unticking takes none of the last two.
        var desk = await SignedIn(admin, "desk", await Role(admin, "Desk", new() { ["servers"] = 2, ["workstations"] = 2 }, 0, new() { ["servers"] = 1, ["workstations"] = 2 }, "seats.view", "seats.actions", "seats.workflows"));
        var looks = await SignedIn(admin, "looks", await Role(admin, "Lookers", new() { ["servers"] = 2 }, 0, new() { ["servers"] = 4 }, "seats.view", "seats.actions"));
        Assert.Contains("Manage workflows", await Error(await Change(looks, "servers", new { workflow = flow, runs = true })));
        var beyond = await Change(desk, "servers", new { workflow = flow, runs = true });
        Assert.Equal(HttpStatusCode.Forbidden, beyond.StatusCode);
        Assert.Contains("where your roles cannot run its steps", await Error(beyond));
        (await Change(desk, "workstations", new { workflow = flow, runs = false })).EnsureSuccessStatusCode();
        (await Change(desk, "workstations", new { workflow = flow, runs = true })).EnsureSuccessStatusCode();
        var cold = await app.SignedIn(confirmed: false);
        Assert.True((await Json(await Change(cold, "servers", new { workflow = flow, runs = true }))).TryGetProperty("confirm", out _));

        // A group gets a policy that would start a workflow there only from someone who could run it there.
        var copy = await Copy(admin, "Everything runs", "workstations");
        (await admin.PostAsJsonAsync($"/api/roles/{(await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "Desk").GetProperty("id").GetString()}",
            new { name = "Desk", color = "#5FD4A0", policies = new Dictionary<string, int> { ["servers"] = 2, ["workstations"] = 2, [copy] = 2 } })).EnsureSuccessStatusCode();
        Assert.Contains("would start running on computers in Servers", await Error(await Use(desk, "servers", copy)));
        (await Use(desk, "laptops", copy)).EnsureSuccessStatusCode();

        // A deleted workflow leaves every policy.
        (await admin.PostAsync($"/api/devices/workflows/{flow}/delete", null)).EnsureSuccessStatusCode();
        Assert.Empty(Ids((await Policy(admin, "servers")).GetProperty("off")));
    }

    [Fact]
    public async Task A_role_s_level_for_a_policy_decides_whether_it_is_seen_changed_and_deleted()
    {
        var admin = await Admin();
        var spare = await Copy(admin, "Spare", "workstations");
        var none = await SignedIn(admin, "none", await Role(admin, "Nones", [], 0, TestApp.Everywhere, "seats.view", "seats.settings"));
        var views = await SignedIn(admin, "views", await Role(admin, "Viewers", new() { ["servers"] = 1 }, 0, TestApp.Everywhere, "seats.view"));
        var edits = await SignedIn(admin, "edits", await Role(admin, "Editors", new() { ["servers"] = 2, [spare] = 2, ["workstations"] = 0 }, 2, TestApp.Everywhere, "seats.view"));
        var all = await SignedIn(admin, "all", await Role(admin, "Owners", new() { [spare] = 3 }, 0, TestApp.Everywhere, "seats.view", "seats.watch"));

        // No access: not listed, and answered as if it weren't there. View: seen, not changed.
        Assert.Empty((await Read(none)).GetProperty("policies").EnumerateArray());
        Assert.False((await Read(none)).GetProperty("canMake").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await Change(none, "servers", new { help = false })).StatusCode);
        Assert.Equal(["Servers"], (await Read(views)).GetProperty("policies").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(1, (await Policy(views, "servers")).GetProperty("mine").GetInt32());
        var refused = await Change(views, "servers", new { help = false });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("can view Servers and cannot change it", await Error(refused));

        // View and edit: its parts and its name, but watched programs only with Change watched programs, and no deleting.
        (await Change(edits, "servers", new { help = false, name = "Server room" })).EnsureSuccessStatusCode();
        Assert.Equal(("Server room", false), ((await Policy(admin, "servers")).GetProperty("name").GetString(), (await Policy(admin, "servers")).GetProperty("help").GetBoolean()));
        Assert.Contains("Change watched programs", await Error(await Change(edits, "servers", new { watch = "off" })));
        Assert.Contains("already exists", await Error(await Change(edits, spare, new { name = "server ROOM" })));
        Assert.Equal(HttpStatusCode.Forbidden, (await edits.PostAsync($"/api/devices/policies/{spare}/delete", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await edits.PostAsync("/api/devices/policies/workstations/delete", null)).StatusCode);

        // Whoever may edit policies made later makes them, from one they can see.
        Assert.True((await Read(edits)).GetProperty("canMake").GetBoolean());
        var made = await Copy(edits, "Night shift", "servers");
        Assert.Equal(2, (await Policy(edits, made)).GetProperty("mine").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await edits.PostAsJsonAsync("/api/devices/policies", new { name = "From one I cannot see", from = "workstations" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await all.PostAsJsonAsync("/api/devices/policies", new { name = "Mine", from = spare })).StatusCode);

        // View, edit and delete: watched programs with the permission for it, and the policy itself. A deleted policy leaves every role.
        (await Change(all, spare, new { watch = "report" })).EnsureSuccessStatusCode();
        var cold = await app.SignedIn(confirmed: false);
        Assert.True((await Json(await Change(cold, spare, new { watch = "off" }))).TryGetProperty("confirm", out _));
        (await Change(cold, spare, new { help = false })).EnsureSuccessStatusCode(); // the rest of a policy is changed without confirming
        (await all.PostAsync($"/api/devices/policies/{spare}/delete", null)).EnsureSuccessStatusCode();
        Assert.All((await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("roles").EnumerateArray(), r => Assert.False(r.GetProperty("policies").TryGetProperty(spare, out _)));

        // People who see roles get every policy's name, to set a level for it, and nothing of what one they cannot see sets.
        var roles = await SignedIn(admin, "roles", await Role(admin, "Role keepers", [], 0, [], "access.view"));
        var bare = (await Read(roles)).GetProperty("policies").EnumerateArray().First();
        Assert.Equal(0, bare.GetProperty("mine").GetInt32());
        Assert.False(bare.TryGetProperty("watch", out _));
    }

    [Fact]
    public async Task A_level_for_a_policy_is_set_only_up_to_the_setter_s_own_and_raising_one_takes_confirming()
    {
        var admin = await Admin();
        var lead = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Leads", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{lead}", new { name = "Leads", color = "#5FD4A0", tier = 1, permissions = new[] { "access.view", "access.roles", "seats.view" },
            policies = new Dictionary<string, int> { ["servers"] = 1, ["workstations"] = 2 }, newPolicies = 1 })).EnsureSuccessStatusCode();
        var leader = await SignedIn(admin, "lead", lead);
        var desk = await Role(admin, "Desk", [], 0, [], "seats.view");
        Task<HttpResponseMessage> Levels(HttpClient page, Dictionary<string, int> policies, int? newPolicies = null) => page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", policies, newPolicies });

        (await Levels(leader, new() { ["workstations"] = 2, ["servers"] = 1 }, 1)).EnsureSuccessStatusCode();
        var over = await Levels(leader, new() { ["workstations"] = 3 });
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("only up to your own roles' level for it (View and edit)", await Error(over));
        Assert.Equal(HttpStatusCode.BadRequest, (await Levels(leader, new() { ["workstations"] = 2, ["servers"] = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Levels(leader, new() { ["workstations"] = 2 }, 2)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Levels(leader, new() { ["nothing"] = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Levels(leader, new() { ["workstations"] = 4 })).StatusCode);

        // The roles list carries each role's levels, and the page is told the highest it may give for new policies.
        var listed = await leader.GetFromJsonAsync<JsonElement>("/api/roles");
        var role = listed.GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("id").GetString() == desk);
        Assert.Equal((2, 1, 1), (role.GetProperty("policies").GetProperty("workstations").GetInt32(), role.GetProperty("newPolicies").GetInt32(), listed.GetProperty("me").GetProperty("newPolicies").GetInt32()));

        // More for a policy is a grant: it takes Confirm it's you. Less does not.
        var cold = await app.SignedIn(confirmed: false);
        var raise = await Levels(cold, new() { ["workstations"] = 3, ["servers"] = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, raise.StatusCode);
        Assert.True((await Json(raise)).TryGetProperty("confirm", out _));
        (await Levels(cold, new() { ["workstations"] = 1 }, 0)).EnsureSuccessStatusCode();
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "role.change" && e.Detail?.StartsWith("Device policies: ") == true && e.Detail.Contains("Workstations from View and edit to View"));

        // Your roles says which policies a role reaches.
        (await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new { kind = "local", name = "lead" })).EnsureSuccessStatusCode();
        var mine = (await leader.GetFromJsonAsync<JsonElement>("/api/me/roles")).GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("id").GetString() == desk).GetProperty("policies");
        Assert.Equal(("Workstations", 1), (mine[0].GetProperty("name").GetString(), mine[0].GetProperty("level").GetInt32()));
    }

    [Fact]
    public async Task Giving_a_group_a_policy_takes_edit_on_the_one_it_gets_and_the_one_it_has()
    {
        var admin = await Admin();
        var quiet = await Copy(admin, "Quiet", "workstations");
        (await Change(admin, quiet, new { watch = "report" })).EnsureSuccessStatusCode();
        var same = await Copy(admin, "Same again", "workstations");
        var one = await SignedIn(admin, "one", await Role(admin, "Ones", new() { [same] = 2 }, 0, TestApp.Everywhere, "seats.view"));
        var both = await SignedIn(admin, "both", await Role(admin, "Boths", new() { [same] = 2, [quiet] = 2, ["workstations"] = 2 }, 0, TestApp.Everywhere, "seats.view"));

        // Edit on the policy it would get is not enough: the group would leave a policy that is not theirs to change, one they cannot even see.
        var away = await Use(one, "laptops", same);
        Assert.Equal(HttpStatusCode.Forbidden, away.StatusCode);
        Assert.Contains("a policy your roles cannot see", await Error(away));
        Assert.Equal(HttpStatusCode.NotFound, (await Use(one, "laptops", quiet)).StatusCode);

        // With both, a policy that sets the same is given freely. One that changes what the clients do about watched programs takes Change watched programs.
        (await Use(both, "laptops", same)).EnsureSuccessStatusCode();
        Assert.Contains("Change watched programs", await Error(await Use(both, "laptops", quiet)));
        Assert.Equal(same, (await Group(admin, "laptops")).GetProperty("policy").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Use(both, "nowhere", same)).StatusCode);
    }

    [Fact]
    public async Task A_quiet_computer_is_alerted_on_after_the_time_its_policy_sets()
    {
        var admin = await Admin();
        var me = await TestApp.Notification(admin);
        (await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true, back = true, to = new[] { me } })).EnsureSuccessStatusCode();
        await Joined("FS01", "Windows Server 2022 Standard");
        await Joined("SHOP-PC", "Windows 11 Pro");
        await Joined("TILL-PC", "Windows 11 Pro");
        var laptop = await Joined("SALES-LT", "Windows 11 Pro");
        (await As(laptop).PostAsJsonAsync("/api/clients/checkin", new { computer = "SALES-LT", os = "Windows 11 Pro", version = "1.1.540", laptop = true })).EnsureSuccessStatusCode();
        // Servers after 5 minutes, workstations after an hour, and laptops never: they are closed and carried about.
        (await Change(admin, "servers", new { offline = 5 })).EnsureSuccessStatusCode();
        (await Change(admin, "workstations", new { offline = 60 })).EnsureSuccessStatusCode();
        (await Use(admin, "laptops", await Copy(admin, "Laptops", "workstations"))).EnsureSuccessStatusCode();
        (await Change(admin, (await Group(admin, "laptops")).GetProperty("policy").GetString()!, new { offline = 0 })).EnsureSuccessStatusCode();
        // The alert itself is still turned on and sent from Alerts; the page says whether it is, beside each policy's time.
        var alert = (await Read(admin)).GetProperty("alert");
        Assert.Equal((true, "Me"), (alert.GetProperty("on").GetBoolean(), alert.GetProperty("to")[0].GetString()));
        var watch = app.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<AlertWatch>().Single();
        List<string> Told() => [.. app.Mail.Sent.Select(m => m.Subject).Where(s => s.EndsWith("stopped checking in", StringComparison.Ordinal)).Order()];

        app.Clock.Advance(TimeSpan.FromMinutes(6));
        await watch.Round(CancellationToken.None);
        Assert.Equal(["FS01 stopped checking in"], Told());
        app.Clock.Advance(TimeSpan.FromMinutes(60));
        await watch.Round(CancellationToken.None);
        Assert.Equal(["FS01 stopped checking in", "SHOP-PC stopped checking in", "TILL-PC stopped checking in"], Told());
    }

    [Fact]
    public async Task The_lab_wide_settings_from_before_become_the_two_policies_and_roles_that_changed_them_edit_policies()
    {
        var admin = await Admin();
        var keeper = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Keepers", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{keeper}", new { name = "Keepers", color = "#5FD4A0", permissions = new[] { "seats.view", "seats.settings" } })).EnsureSuccessStatusCode();
        var desk = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Desk", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", permissions = new[] { "seats.view" } })).EnsureSuccessStatusCode();
        var me = await TestApp.Notification(admin);
        (await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true, to = new[] { me } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/help-requests", new { text = "Call 555-0100" })).EnsureSuccessStatusCode();
        var pc = await Joined("SHOP-PC", "Windows 11 Pro");
        app.Services.GetRequiredService<Clients>().Flush();
        app.Dispose();

        // The files as 1.1.539 wrote them: no policies, roles at version 9, the lock never released, Ask IT for help off with pictures only when ticked, and a quiet computer alerted on after 30 minutes.
        static void Rewrite(string path, Action<JsonNode> change)
        {
            var node = JsonNode.Parse(File.ReadAllText(path))!;
            change(node);
            File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Delete(path + ".bak");
        }
        File.Delete(Path.Combine(data, "policies.json"));
        File.Delete(Path.Combine(data, "policies.json.bak"));
        Rewrite(Path.Combine(data, "roles.json"), f =>
        {
            f["version"] = 9;
            foreach (var r in f["roles"]!.AsArray())
            {
                r!.AsObject().Remove("policies");
                r.AsObject().Remove("newPolicies");
            }
        });
        Rewrite(Path.Combine(data, "clients.json"), f => f["unlockAfterDays"] = 0);
        Rewrite(Path.Combine(data, "help-requests.json"), f => { f["on"] = false; f["pictures"] = "ask"; });
        Rewrite(Path.Combine(data, "alerts.json"), f => f["rules"]!["seat.offline"]!["limit"] = 30);
        app = new TestApp(data);
        admin = await app.SignedIn();

        foreach (var id in new[] { "servers", "workstations" })
        {
            var p = await Policy(admin, id);
            Assert.Equal((0, false, "ask", 30, "end"), (p.GetProperty("unlock").GetInt32(), p.GetProperty("help").GetBoolean(), p.GetProperty("pictures").GetString(), p.GetProperty("offline").GetInt32(), p.GetProperty("watch").GetString()));
        }
        var told = await CheckIn(pc, "SHOP-PC", "Windows 11 Pro");
        Assert.Equal((0, false, "ask", "Call 555-0100"), (told.GetProperty("unlockAfterDays").GetInt32(), told.GetProperty("help").GetProperty("on").GetBoolean(), told.GetProperty("help").GetProperty("pictures").GetString(),
            told.GetProperty("help").GetProperty("text").GetString()));

        // Whoever changed the Devices settings views and edits every policy, the ones made later too. Nobody else got a level.
        var roles = (await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("roles").EnumerateArray().ToDictionary(r => r.GetProperty("id").GetString()!, r => r.GetProperty("newPolicies").GetInt32());
        Assert.Equal((2, 0, 3), (roles[keeper], roles[desk], roles["admin"]));
        Assert.Contains("\"version\": 13", File.ReadAllText(Path.Combine(data, "roles.json")));
    }
}
