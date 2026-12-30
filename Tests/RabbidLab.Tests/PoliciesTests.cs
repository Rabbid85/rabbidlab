using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class PoliciesTests : AppTests
{
    private HttpClient As((string Id, string Secret) computer) => App.ClientOf(computer.Id, computer.Secret);

    private async Task<JsonElement> CheckIn((string Id, string Secret) computer, string name, string os) =>
        await As(computer).PostAsJsonAsync("/api/clients/checkin", new { computer = name, os, version = "1.1.540" }).Json();

    private static async Task<string> Role(
        HttpClient admin,
        string name,
        Dictionary<string, int> policies,
        int newPolicies,
        Dictionary<string, int> levels,
        params string[] permissions)
    {
        var role = await admin.PostAsJsonAsync("/api/roles", new { name, color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name,
            color = "#5FD4A0",
            tier = 2,
            permissions,
            levels,
            policies,
            newPolicies,
        }).Ok();
        return role;
    }

    private static async Task<JsonElement> Read(HttpClient page) => await page.GetJson("/api/devices/policies");

    private static async Task<JsonElement> Policy(HttpClient page, string id) =>
        (await Read(page)).Items("policies").Single(p => p.Text("id") == id);

    private static async Task<JsonElement> Group(HttpClient page, string id) =>
        (await Read(page)).Items("groups").Single(g => g.Text("id") == id);

    private static Task<HttpResponseMessage> Change(HttpClient page, string id, object what) =>
        page.PostAsJsonAsync($"/api/devices/policies/{id}", what);

    private static Task<HttpResponseMessage> Use(HttpClient page, string group, string? policy) =>
        page.PostAsJsonAsync("/api/devices/policies/use", new { group, policy });

    private static async Task<string> Copy(HttpClient page, string name, string from) =>
        await page.PostAsJsonAsync("/api/devices/policies", new { name, from }).Id();

    [Fact]
    public async Task There_are_two_policies_to_start_with_and_a_computer_gets_the_one_of_its_group()
    {
        var admin = await App.Admin();
        var fs = await App.JoinWithSecret("FS01", "Windows Server 2022 Standard");
        var pc = await App.JoinWithSecret("SHOP-PC");

        // a new install has one for Servers and one for Workstations
        var got = await Read(admin);
        Assert.Equal(["Servers", "Workstations"], got.Items("policies").Select(p => p.Text("name")));

        var servers = await Policy(admin, "servers");
        Assert.Equal(("end", 15, true, "all", 30), (servers.Text("watch"), servers.Number("offline"), servers.Is("help"),
            servers.Text("pictures"), servers.Number("unlock")));
        Assert.Equal(["servers"], servers.Texts("groups"));
        Assert.Equal(["servers", "dcs"], servers.Texts("reach"));
        Assert.Equal(1, servers.Number("computers"));
        Assert.Equal(
            ("workstations", "workstations"),
            ((await Group(admin, "laptops")).Text("gets"), (await Group(admin, "workstations")).Text("policy")));
        Assert.Equal(JsonValueKind.Null, (await Group(admin, "laptops")).GetProperty("policy").ValueKind);

        var listed = (await admin.GetJson("/api/clients")).EnumerateArray().ToDictionary(c => c.Text("computer"), c => c.Text("policy"));
        Assert.Equal(("servers", "workstations"), (listed["FS01"], listed["SHOP-PC"]));

        await Change(admin, "servers", new { help = false, pictures = "never", unlock = 0, watch = "off" }).Ok();
        var server = await CheckIn(fs, "FS01", "Windows Server 2022 Standard");
        var shop = await CheckIn(pc, "SHOP-PC", "Windows 11 Pro");
        Assert.Equal((0, false, "never", 0), (server.Number("unlockAfterDays"), server.GetProperty("help").Is("on"),
            server.GetProperty("help").Text("pictures"), server.GetProperty("watch").Items("programs").Count));
        Assert.Equal(
            (30, true, "all"),
            (shop.Number("unlockAfterDays"), shop.GetProperty("help").Is("on"), shop.GetProperty("help").Text("pictures")));
        Assert.Contains(shop.GetProperty("watch").Items("programs"), p => p.Is("end"));
        Assert.Contains("turned off", await As(fs).PostAsJsonAsync("/api/clients/help", new { title = "The share is gone" }).Error());
        Assert.DoesNotContain(
            "turned off",
            await As(pc).PostAsJsonAsync("/api/clients/help", new { title = "The printer is stuck" }).Error());

        // report still looks for programs, it just doesn't end them
        await Change(admin, "workstations", new { watch = "report" }).Ok();
        var reported = (await CheckIn(pc, "SHOP-PC", "Windows 11 Pro")).GetProperty("watch");
        Assert.NotEqual(shop.GetProperty("watch").Text("stamp"), reported.Text("stamp"));
        Assert.NotEmpty(reported.Items("programs"));
        Assert.All(reported.Items("programs"), p => Assert.False(p.Is("end") || p.Is("block")));

        // the installer goes by the longest lock in use, one policy here never releases it
        Assert.Equal(0, App.Services.GetRequiredService<Clients>().UnlockAfterDays);
        Assert.Contains(
            App.Services.GetRequiredService<ActivityLog>().Recent(50),
            e => e.Action == "policy.change"
                && e.Title == "Changed the device policy Servers"
                && e.Detail?.Contains("Uninstall lock: Never released.") == true);
        Assert.Equal(HttpStatusCode.BadRequest, await Change(admin, "servers", new { offline = 7 }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await Change(admin, "servers", new { pictures = "some" }).Status());
    }

    [Fact]
    public async Task A_group_inside_another_uses_its_policy_until_it_has_its_own_and_a_group_of_its_own_leaves_each_computer_what_it_is()
    {
        var admin = await App.Admin();
        var pc = await App.JoinWithSecret("CEO-PC");
        var server = await App.JoinWithSecret("CEO-SRV", "Windows Server 2022 Standard");
        await Change(admin, "servers", new { unlock = 0 }).Ok();

        // a group without a policy leaves each computer with the one of where it was
        var ceo = await admin.PostAsJsonAsync("/api/devices/groups", new { name = "CEO computers" }).Id();
        await admin.PostAsJsonAsync("/api/clients/group", new { clients = new[] { pc.Id, server.Id }, group = ceo }).Ok();
        Assert.Equal(
            (JsonValueKind.Null, JsonValueKind.Null),
            ((await Group(admin, ceo)).GetProperty("policy").ValueKind, (await Group(admin, ceo)).GetProperty("gets").ValueKind));
        Assert.Equal(
            (30, 0),
            (
                (await CheckIn(pc, "CEO-PC", "Windows 11 Pro")).Number("unlockAfterDays"),
                (await CheckIn(server, "CEO-SRV", "Windows Server 2022 Standard")).Number("unlockAfterDays")));

        var hands = await Copy(admin, "Hands off", "workstations");
        Assert.Contains(
            "already exists",
            await admin.PostAsJsonAsync("/api/devices/policies", new { name = "hands OFF", from = "servers" }).Error());
        Assert.Empty((await Policy(admin, hands)).Texts("reach"));

        await Change(admin, hands, new { unlock = 60, help = false }).Ok();
        await Use(admin, ceo, hands).Ok();
        Assert.Equal(
            (60, 60),
            (
                (await CheckIn(pc, "CEO-PC", "Windows 11 Pro")).Number("unlockAfterDays"),
                (await CheckIn(server, "CEO-SRV", "Windows Server 2022 Standard")).Number("unlockAfterDays")));
        Assert.Equal(2, (await Policy(admin, hands)).Number("computers"));

        // goes back to following Workstations
        await Use(admin, "laptops", hands).Ok();
        Assert.Equal((hands, hands), ((await Group(admin, "laptops")).Text("policy"), (await Group(admin, "laptops")).Text("gets")));

        await Use(admin, "laptops", null).Ok();
        Assert.Equal("workstations", (await Group(admin, "laptops")).Text("gets"));

        Assert.Contains("always has a policy", await Use(admin, "servers", null).Error());
        Assert.Contains("is used by CEO computers", await admin.PostAsync($"/api/devices/policies/{hands}/delete", null).Error());

        await admin.PostAsJsonAsync("/api/clients/group", new { clients = new[] { pc.Id, server.Id }, group = (string?) null }).Ok();
        await admin.PostAsync($"/api/devices/groups/{ceo}/delete", null).Ok();
        await admin.PostAsync($"/api/devices/policies/{hands}/delete", null).Ok();
        Assert.DoesNotContain(hands, await admin.GetStringAsync("/api/devices/policies"));
        Assert.Contains(
            App.Services.GetRequiredService<ActivityLog>().Recent(50),
            e => e.Action == "policy.use" && e.Title == "Gave CEO computers the device policy Hands off");

        // changes a whole group at once, so it's confirmed
        var cold = await App.SignedIn(confirmed: false);
        var asked = await Use(cold, "laptops", "servers");
        Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);
        Assert.True((await asked.Refusal()).TryGetProperty("confirm", out _));
    }

    [Fact]
    public async Task A_workflow_runs_only_where_the_policy_has_it_ticked()
    {
        var admin = await App.Admin();
        await App.JoinWithSecret("FS01", "Windows Server 2022 Standard");
        var pc = await App.JoinWithSecret("SHOP-PC");
        var flow = await admin.AddWorkflow("Restarts", "restart", on: true, new { kind = "restart" });
        async Task<JsonElement> Run() => await admin.PostAsync($"/api/devices/workflows/{flow}/run", null).Json();

        // a new workflow is on in every policy
        Assert.Equal(2, (await Run()).Number("computers"));

        var named = (await Read(admin)).Items("workflows").Single();
        Assert.Equal(("Restarts", "Restarts"), (named.Text("name"), named.GetProperty("jobs")[0].GetString()));

        // off means off, also by hand
        await Change(admin, "servers", new { workflow = flow, runs = false }).Ok();
        Assert.Equal([flow], (await Policy(admin, "servers")).Texts("off"));

        var ran = await Run();
        Assert.Equal(1, ran.Number("computers"));
        Assert.Equal([pc.Id], App.Services.GetRequiredService<JobHistory>().Find(ran.Text("id"))!.Everyone());

        // turning it on is running it there: their own steps, their own right, confirmed. Off takes none of that
        var desk = await admin.AddPerson("desk",
            await Role(
                admin,
                "Desk",
                new() { ["servers"] = 2, ["workstations"] = 2 },
                0,
                new() { ["servers"] = 1, ["workstations"] = 2 },
                "seats.view",
                "seats.actions",
                "seats.workflows"));
        var looks = await admin.AddPerson("looks",
            await Role(admin, "Lookers", new() { ["servers"] = 2 }, 0, new() { ["servers"] = 4 }, "seats.view", "seats.actions"));
        Assert.Contains("Manage workflows", await Change(looks, "servers", new { workflow = flow, runs = true }).Error());

        var beyond = await Change(desk, "servers", new { workflow = flow, runs = true });
        Assert.Equal(HttpStatusCode.Forbidden, beyond.StatusCode);
        Assert.Contains("where your roles cannot run its steps", await beyond.Error());

        await Change(desk, "workstations", new { workflow = flow, runs = false }).Ok();
        await Change(desk, "workstations", new { workflow = flow, runs = true }).Ok();
        var cold = await App.SignedIn(confirmed: false);
        Assert.True((await Change(cold, "servers", new { workflow = flow, runs = true }).Refusal()).TryGetProperty("confirm", out _));

        // the policy would start a workflow there, so only someone who could run it may give it
        var copy = await Copy(admin, "Everything runs", "workstations");
        await admin.PostAsJsonAsync(
            $"/api/roles/{(await admin.GetJson("/api/roles")).Items("roles").Single(r => r.Text("name") == "Desk").Text("id")}",
            new
            {
                name = "Desk",
                color = "#5FD4A0",
                policies = new Dictionary<string, int> { ["servers"] = 2, ["workstations"] = 2, [copy] = 2 },
            }).Ok();
        Assert.Contains("would start running on computers in Servers", await Use(desk, "servers", copy).Error());

        await Use(desk, "laptops", copy).Ok();

        await admin.PostAsync($"/api/devices/workflows/{flow}/delete", null).Ok();
        Assert.Empty((await Policy(admin, "servers")).Texts("off"));
    }

    [Fact]
    public async Task A_role_s_level_for_a_policy_decides_whether_it_is_seen_changed_and_deleted()
    {
        var admin = await App.Admin();
        var spare = await Copy(admin, "Spare", "workstations");
        var none = await admin.AddPerson("none", await Role(admin, "Nones", [], 0, TestPeople.Everywhere, "seats.view", "seats.settings"));
        var views = await admin.AddPerson("views",
            await Role(admin, "Viewers", new() { ["servers"] = 1 }, 0, TestPeople.Everywhere, "seats.view"));
        var editors = new Dictionary<string, int> { ["servers"] = 2, [spare] = 2, ["workstations"] = 0 };
        var edits = await admin.AddPerson("edits", await Role(admin, "Editors", editors, 2, TestPeople.Everywhere, "seats.view"));
        var all = await admin.AddPerson("all",
            await Role(admin, "Owners", new() { [spare] = 3 }, 0, TestPeople.Everywhere, "seats.view", "seats.watch"));

        // no access answers as if it weren't there
        Assert.Empty((await Read(none)).Items("policies"));
        Assert.False((await Read(none)).Is("canMake"));
        Assert.Equal(HttpStatusCode.NotFound, await Change(none, "servers", new { help = false }).Status());
        Assert.Equal(["Servers"], (await Read(views)).Items("policies").Select(p => p.Text("name")));
        Assert.Equal(1, (await Policy(views, "servers")).Number("mine"));

        var refused = await Change(views, "servers", new { help = false });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("can view Servers and cannot change it", await refused.Error());

        await Change(edits, "servers", new { help = false, name = "Server room" }).Ok();
        Assert.Equal(("Server room", false), ((await Policy(admin, "servers")).Text("name"), (await Policy(admin, "servers")).Is("help")));
        Assert.Contains("Change watched programs", await Change(edits, "servers", new { watch = "off" }).Error());
        Assert.Contains("already exists", await Change(edits, spare, new { name = "server ROOM" }).Error());
        Assert.Equal(HttpStatusCode.Forbidden, await edits.PostAsync($"/api/devices/policies/{spare}/delete", null).Status());
        Assert.Equal(HttpStatusCode.NotFound, await edits.PostAsync("/api/devices/policies/workstations/delete", null).Status());

        // they copy one they can see
        Assert.True((await Read(edits)).Is("canMake"));

        var made = await Copy(edits, "Night shift", "servers");
        Assert.Equal(2, (await Policy(edits, made)).Number("mine"));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await edits.PostAsJsonAsync("/api/devices/policies", new { name = "From one I cannot see", from = "workstations" }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await all.PostAsJsonAsync("/api/devices/policies", new { name = "Mine", from = spare }).Status());

        await Change(all, spare, new { watch = "report" }).Ok();
        var cold = await App.SignedIn(confirmed: false);
        Assert.True((await Change(cold, spare, new { watch = "off" }).Refusal()).TryGetProperty("confirm", out _));

        await Change(cold, spare, new { help = false }).Ok(); // the rest of a policy is changed without confirming
        await all.PostAsync($"/api/devices/policies/{spare}/delete", null).Ok();
        Assert.All(
            (await admin.GetJson("/api/roles")).Items("roles"),
            r => Assert.False(r.GetProperty("policies").TryGetProperty(spare, out _)));

        // names only, to set levels with
        var roles = await admin.AddPerson("roles", await Role(admin, "Role keepers", [], 0, [], "access.view"));
        var bare = (await Read(roles)).Items("policies").First();
        Assert.Equal(0, bare.Number("mine"));
        Assert.False(bare.TryGetProperty("watch", out _));
    }

    [Fact]
    public async Task A_level_for_a_policy_is_set_only_up_to_the_setter_s_own_and_raising_one_takes_confirming()
    {
        var admin = await App.Admin();
        var lead = await admin.PostAsJsonAsync("/api/roles", new { name = "Leads", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{lead}", new
        {
            name = "Leads",
            color = "#5FD4A0",
            tier = 1,
            permissions = new[] { "access.view", "access.roles", "seats.view" },
            policies = new Dictionary<string, int> { ["servers"] = 1, ["workstations"] = 2 },
            newPolicies = 1,
        }).Ok();
        var leader = await admin.AddPerson("lead", lead);
        var desk = await Role(admin, "Desk", [], 0, [], "seats.view");
        Task<HttpResponseMessage> Levels(HttpClient page, Dictionary<string, int> policies, int? newPolicies = null) =>
            page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", policies, newPolicies });

        await Levels(leader, new() { ["workstations"] = 2, ["servers"] = 1 }, 1).Ok();
        var over = await Levels(leader, new() { ["workstations"] = 3 });
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("only up to your own roles' level for it (View and edit)", await over.Error());
        Assert.Equal(HttpStatusCode.BadRequest, await Levels(leader, new() { ["workstations"] = 2, ["servers"] = 2 }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await Levels(leader, new() { ["workstations"] = 2 }, 2).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await Levels(leader, new() { ["nothing"] = 1 }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await Levels(leader, new() { ["workstations"] = 4 }).Status());

        // the page is told the highest level it may give
        var listed = await leader.GetJson("/api/roles");
        var role = listed.Items("roles").Single(r => r.Text("id") == desk);
        Assert.Equal(
            (2, 1, 1),
            (
                role.GetProperty("policies").Number("workstations"),
                role.Number("newPolicies"),
                listed.GetProperty("me").Number("newPolicies")));

        // more is a grant and is confirmed, less isn't
        var cold = await App.SignedIn(confirmed: false);
        var raise = await Levels(cold, new() { ["workstations"] = 3, ["servers"] = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, raise.StatusCode);
        Assert.True((await raise.Refusal()).TryGetProperty("confirm", out _));

        await Levels(cold, new() { ["workstations"] = 1 }, 0).Ok();
        Assert.Contains(
            App.Services.GetRequiredService<ActivityLog>().Recent(50),
            e => e.Action == "role.change"
                && e.Detail?.StartsWith("Device policies: ") == true
                && e.Detail.Contains("Workstations from View and edit to View"));

        await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new { kind = "local", name = "lead" }).Ok();
        var mine = (await leader.GetJson("/api/me/roles")).Items("roles").Single(r => r.Text("id") == desk).GetProperty("policies");
        Assert.Equal(("Workstations", 1), (mine[0].Text("name"), mine[0].Number("level")));
    }

    [Fact]
    public async Task Giving_a_group_a_policy_takes_edit_on_the_one_it_gets_and_the_one_it_has()
    {
        var admin = await App.Admin();
        var quiet = await Copy(admin, "Quiet", "workstations");
        await Change(admin, quiet, new { watch = "report" }).Ok();
        var same = await Copy(admin, "Same again", "workstations");
        var one = await admin.AddPerson("one", await Role(admin, "Ones", new() { [same] = 2 }, 0, TestPeople.Everywhere, "seats.view"));
        var both = await admin.AddPerson("both",
            await Role(admin, "Boths", new() { [same] = 2, [quiet] = 2, ["workstations"] = 2 }, 0, TestPeople.Everywhere, "seats.view"));

        // the group would leave a policy they can't even see
        var away = await Use(one, "laptops", same);
        Assert.Equal(HttpStatusCode.Forbidden, away.StatusCode);
        Assert.Contains("a policy your roles cannot see", await away.Error());
        Assert.Equal(HttpStatusCode.NotFound, await Use(one, "laptops", quiet).Status());

        // the same settings are given freely, another answer to watched programs takes its own permission
        await Use(both, "laptops", same).Ok();
        Assert.Contains("Change watched programs", await Use(both, "laptops", quiet).Error());
        Assert.Equal(same, (await Group(admin, "laptops")).Text("policy"));
        Assert.Equal(HttpStatusCode.BadRequest, await Use(both, "nowhere", same).Status());
    }

    [Fact]
    public async Task A_quiet_computer_is_alerted_on_after_the_time_its_policy_sets()
    {
        var admin = await App.Admin();
        var me = await admin.AddMail();
        await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true, back = true, to = new[] { me } }).Ok();
        await App.JoinWithSecret("FS01", "Windows Server 2022 Standard");
        await App.JoinWithSecret("SHOP-PC");
        await App.JoinWithSecret("TILL-PC");
        var laptop = await App.JoinWithSecret("SALES-LT");
        await As(laptop).PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = "SALES-LT",
            os = "Windows 11 Pro",
            version = "1.1.540",
            laptop = true,
        }).Ok();

        // laptops are closed and carried about, so never
        await Change(admin, "servers", new { offline = 5 }).Ok();
        await Change(admin, "workstations", new { offline = 60 }).Ok();
        await Use(admin, "laptops", await Copy(admin, "Laptops", "workstations")).Ok();
        await Change(admin, (await Group(admin, "laptops")).Text("policy"), new { offline = 0 }).Ok();

        // the alert is still turned on in Alerts, the page only says whether it is
        var alert = (await Read(admin)).GetProperty("alert");
        Assert.Equal((true, "Me"), (alert.Is("on"), alert.GetProperty("to")[0].GetString()));

        var watch = App.StartAlertWatch();
        List<string> Told() =>
            [.. App.Mail.Sent.Select(m => m.Subject).Where(s => s.EndsWith("stopped checking in", StringComparison.Ordinal)).Order()];

        App.Clock.Advance(TimeSpan.FromMinutes(6));
        await watch.Round(CancellationToken.None);
        Assert.Equal(["FS01 stopped checking in"], Told());

        App.Clock.Advance(TimeSpan.FromMinutes(60));
        await watch.Round(CancellationToken.None);
        Assert.Equal(["FS01 stopped checking in", "SHOP-PC stopped checking in", "TILL-PC stopped checking in"], Told());
    }

    [Fact]
    public async Task The_lab_wide_settings_from_before_become_the_two_policies_and_roles_that_changed_them_edit_policies()
    {
        var admin = await App.Admin();
        var keeper = await admin.PostAsJsonAsync("/api/roles", new { name = "Keepers", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{keeper}", new
        {
            name = "Keepers",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "seats.settings" },
        }).Ok();
        var desk = await admin.PostAsJsonAsync("/api/roles", new { name = "Desk", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{desk}", new
        {
            name = "Desk",
            color = "#5FD4A0",
            permissions = new[] { "seats.view" },
        }).Ok();
        var me = await admin.AddMail();
        await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true, to = new[] { me } }).Ok();
        await admin.PostAsJsonAsync("/api/help-requests", new { text = "Call 555-0100" }).Ok();
        var pc = await App.JoinWithSecret("SHOP-PC");
        App.Services.GetRequiredService<Clients>().Flush();
        App.Dispose();

        // the files the way 1.1.539 wrote them, before there were policies
        File.Delete(Path.Combine(Data, "policies.json"));
        File.Delete(Path.Combine(Data, "policies.json.bak"));
        Rewrite("roles.json", file =>
        {
            file["version"] = 9;
            foreach (var role in file["roles"]!.AsArray())
            {
                role!.AsObject().Remove("policies");
                role.AsObject().Remove("newPolicies");
            }
        });
        Rewrite("clients.json", file => file["unlockAfterDays"] = 0);
        Rewrite("help-requests.json", file =>
        {
            file["on"] = false;
            file["pictures"] = "ask";
        });
        Rewrite("alerts.json", file => file["rules"]!["seat.offline"]!["limit"] = 30);
        Restart();
        admin = await App.SignedIn();

        foreach (var id in new[] { "servers", "workstations" })
        {
            var policy = await Policy(admin, id);
            Assert.Equal(
                (0, false, "ask", 30, "end"),
                (policy.Number("unlock"), policy.Is("help"), policy.Text("pictures"), policy.Number("offline"), policy.Text("watch")));
        }

        var told = await CheckIn(pc, "SHOP-PC", "Windows 11 Pro");
        Assert.Equal(
            (0, false, "ask", "Call 555-0100"),
            (
                told.Number("unlockAfterDays"),
                told.GetProperty("help").Is("on"),
                told.GetProperty("help").Text("pictures"),
                told.GetProperty("help").Text("text")));

        // whoever changed the Devices settings gets every policy, nobody else gets one
        var roles = (await admin.GetJson("/api/roles")).Items("roles").ToDictionary(r => r.Text("id"), r => r.Number("newPolicies"));
        Assert.Equal((2, 0, 3), (roles[keeper], roles[desk], roles["admin"]));
        Assert.Contains("\"version\": 14", File.ReadAllText(Path.Combine(Data, "roles.json")));
    }
}
