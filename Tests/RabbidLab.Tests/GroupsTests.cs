using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class GroupsTests : AppTests
{
    private async Task<string> Computer(string computer, string os) => (await App.Join(computer, os)).Id;

    private static async Task<string> Role(
        HttpClient admin,
        string name,
        int tier,
        Dictionary<string, int> levels,
        params string[] permissions)
    {
        var role = await admin.PostAsJsonAsync("/api/roles", new { name, color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new { name, color = "#5FD4A0", tier, permissions, levels }).Ok();
        return role;
    }

    private async Task<HttpClient> With(HttpClient admin, string name, Dictionary<string, int> levels, params string[] permissions) =>
        await admin.AddPerson(name, await Role(admin, $"{name}s", 2, levels, permissions));

    private static async Task<JsonElement[]> List(HttpClient page) => [.. (await page.GetJson("/api/clients")).EnumerateArray()];

    private static async Task<JsonElement> Listed(HttpClient page, string id) => (await List(page)).Single(c => c.Text("id") == id);

    private static async Task<JsonElement> Group(HttpClient page, string id) =>
        (await page.GetJson("/api/devices/groups")).Items("groups").Single(g => g.Text("id") == id);

    private static Task<HttpResponseMessage> Restart(HttpClient page, params string[] clients) =>
        page.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients });

    private static Task<HttpResponseMessage> Move(HttpClient page, string? group, string? reason, params string[] clients) =>
        page.PostAsJsonAsync("/api/clients/group", new { clients, group, reason });

    private static Task<HttpResponseMessage> Levels(
        HttpClient page,
        string role,
        string name,
        Dictionary<string, int> levels,
        int? newGroups = null) => page.PostAsJsonAsync($"/api/roles/{role}", new { name, color = "#5FD4A0", levels, newGroups });

    [Fact]
    public async Task A_computer_goes_in_the_group_that_what_it_is_gives_it()
    {
        var admin = await App.Admin();
        var (dc, dcClient) = await App.Join("DC01", "Windows Server 2016 Standard");
        var (lt, ltClient) = await App.Join("SALES-LT");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");

        // until the client says more, it's a server or it isn't
        Assert.Equal(("servers", "workstations", "workstations"),
            ((await Listed(admin, dc)).Text("group"), (await Listed(admin, lt)).Text("group"), (await Listed(admin, pc)).Text("group")));

        var isController = new { computer = "DC01", os = "Windows Server 2016 Standard", version = "1.1.650", dc = true };
        await dcClient.PostAsJsonAsync("/api/clients/checkin", isController).Ok();
        var isLaptop = new { computer = "SALES-LT", os = "Windows 11 Pro", version = "1.1.650", laptop = true };
        await ltClient.PostAsJsonAsync("/api/clients/checkin", isLaptop).Ok();

        var controller = await Listed(admin, dc);
        var laptop = await Listed(admin, lt);
        Assert.Equal(("dcs", "dcs"), (controller.Text("group"), controller.Text("groupAuto")));
        Assert.Equal("laptops", laptop.Text("group"));
        Assert.Equal(JsonValueKind.Null, laptop.GetProperty("groupBy").ValueKind); // nobody put it there

        // the four that fill themselves are always there
        var groups = (await admin.GetJson("/api/devices/groups")).Items("groups");
        Assert.Equal(["servers", "dcs", "workstations", "laptops"], groups.Select(g => g.Text("id")));
        Assert.Equal(
            ("servers", "It is a domain controller", 1),
            (groups[1].Text("parent"), groups[1].Text("rule"), groups[1].Number("computers")));
        Assert.Equal((0, 1, 1), (groups[0].Number("computers"), groups[2].Number("computers"), groups[3].Number("computers")));
    }

    [Fact]
    public async Task A_level_caps_what_a_role_s_own_permissions_do_in_a_group()
    {
        var admin = await App.Admin();
        var server = await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");

        var desk = await With(
            admin,
            "desk",
            new() { ["servers"] = 1, ["workstations"] = 2 },
            "seats.view",
            "seats.actions",
            "seats.wmi",
            "seats.remove",
            "seats.fields",
            "windows.view",
            "windows.change");

        // which device permissions work in a group, the page draws its buttons from this
        async Task<List<string>> Works(string group) => (await Group(desk, group)).Texts("works");
        Assert.Equal(["seats.view", "windows.view"], await Works("servers"));
        Assert.Equal(await Works("servers"), await Works("dcs"));
        Assert.Contains("seats.actions", await Works("laptops"));
        Assert.DoesNotContain("seats.remove", await Works("workstations"));

        // Run covers restarts, WMI and local accounts
        Assert.Equal(HttpStatusCode.OK, await Restart(desk, pc).Status());

        var refused = await Restart(desk, server);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains("FS01", await refused.Error());
        Assert.Contains("Servers", await Restart(desk, server).Error());
        Assert.Equal(HttpStatusCode.Forbidden, await Restart(desk, pc, server).Status()); // one beyond their level stops the lot
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync("/api/devices/wake", new { clients = new[] { server } }).Status());

        var wmi = (await desk.PostAsJsonAsync("/api/devices/wmi", new
        {
            clients = new[] { server },
            query = "SELECT * FROM Win32_OperatingSystem",
        }).Json()).GetProperty("results")[0];
        Assert.False(wmi.Is("ok"));
        Assert.Contains("Servers", wmi.Text("error"));
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync($"/api/windows/{server}/accounts/guest/enable", new { on = false }).Status());

        // Change and Remove take a higher level than Run, whatever permissions the role has
        var tag = await admin.PostAsJsonAsync("/api/devices/fields", new { name = "Asset tag", kind = "text", on = "all" }).Id();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync($"/api/clients/{pc}/fields", new { field = tag, value = "CONTOSO-1" }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await desk.PostAsync($"/api/clients/{pc}/remove", null).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync("/api/notes", new { on = $"seat:{pc}", text = "Fan is loud" }).Status());
        Assert.Equal(HttpStatusCode.OK, await desk.GetAsync($"/api/notes?on=seat:{pc}").Status());

        Assert.Equal("FS01", (await Listed(desk, server)).Text("computer"));
        Assert.Equal(HttpStatusCode.OK, await desk.GetAsync($"/api/clients/{server}/inventory").Status());
        Assert.Equal(HttpStatusCode.OK, await Restart(admin, pc, server).Status());
    }

    [Fact]
    public async Task A_decommissioned_computer_is_only_removed_by_a_role_that_reaches_its_group()
    {
        var admin = await App.Admin();
        var id = await Computer("PC-01", "Windows 11 Pro");
        await admin.PostAsync($"/api/clients/{id}/decommission", null).Ok();
        var viewer = await With(admin, "viewer", new() { [DeviceGroups.Workstations] = DeviceGroups.View }, "seats.view", "seats.remove");

        var refused = await viewer.PostAsync($"/api/clients/{id}/remove", null);
        var allowed = await admin.PostAsync($"/api/clients/{id}/remove", null);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task No_access_hides_a_computer_everywhere_and_one_role_s_permission_never_joins_another_s_level()
    {
        var admin = await App.Admin();
        var server = await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var runs = await Role(
            admin,
            "Runners",
            2,
            new() { ["workstations"] = 4 },
            "seats.view",
            "seats.actions",
            "seats.wmi",
            "windows.view");
        var desk = await admin.AddPerson("desk", runs);
        var job = await Restart(admin, server).Id();
        await admin.PostAsJsonAsync("/api/notes", new { on = $"seat:{server}", text = "Holds the payroll share" }).Ok();

        // every route answers as if it weren't there
        Assert.Equal(["SHOP-PC"], (await List(desk)).Select(c => c.Text("computer")));
        Assert.DoesNotContain("FS01", await desk.GetStringAsync("/api/windows/computers"));
        Assert.DoesNotContain("FS01", await desk.GetStringAsync("/api/devices/jobs"));
        Assert.Equal(0, (await Group(desk, "servers")).Number("computers"));

        foreach (var hidden in new[]
        {
            await desk.GetAsync($"/api/clients/{server}/inventory"),
            await desk.GetAsync($"/api/clients/{server}/activity"),
            await desk.GetAsync($"/api/clients/{server}/tools/processes"),
            await desk.GetAsync($"/api/windows/{server}/accounts"),
            await desk.GetAsync($"/api/notes?on=seat:{server}"),
            await desk.GetAsync($"/api/devices/jobs/{job}"),
            await Restart(desk, server),
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        var wmi = (await desk.PostAsJsonAsync("/api/devices/wmi", new
        {
            clients = new[] { server },
            query = "SELECT * FROM Win32_OperatingSystem",
        }).Json()).GetProperty("results")[0];
        Assert.Equal("", wmi.Text("computer")); // not even its name

        // cancelling a job on both only cancels it for the one they can see
        var shared = await Restart(admin, pc, server).Id();
        var cancelled = await desk.PostAsync($"/api/devices/jobs/{shared}/cancel", null).Json();
        Assert.Equal(1, cancelled.Number("cancelled"));

        var states = (await admin.GetJson($"/api/devices/jobs/{shared}")).Items("targets");
        Assert.Equal(["cancelled", "waiting"], states.Select(target => target.Text("state")));

        // one role's level never lends itself to another role's permission
        var looks = await Role(admin, "Lookers", 2, new() { ["servers"] = 4 }, "seats.view");
        var both = await admin.AddPerson("both", runs, looks);
        Assert.Equal(["FS01", "SHOP-PC"], (await List(both)).Select(c => c.Text("computer")));
        Assert.Equal(HttpStatusCode.Forbidden, await Restart(both, server).Status());
        Assert.Equal(HttpStatusCode.OK, await Restart(both, pc).Status());
    }

    [Fact]
    public async Task A_new_group_is_closed_to_every_role_until_one_is_given_a_level_there()
    {
        var admin = await App.Admin();
        var pc = await Computer("CEO-PC", "Windows 11 Pro");
        var role = await Role(admin, "Desk", 2, new() { ["workstations"] = 4 }, "seats.view", "seats.actions", "seats.groups");
        var desk = await admin.AddPerson("desk", role);

        // a group decides who runs code there, so moving a computer is confirmed
        var cold = await App.SignedIn(confirmed: false);
        var asked = await Move(cold, "servers", null, pc);
        Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);
        Assert.True((await asked.Refusal()).TryGetProperty("confirm", out _));

        // a new group starts with only Administrator, so the help desk loses the computer
        var ceo = await admin.PostAsJsonAsync("/api/devices/groups", new { name = "CEO computers" }).Id();
        Assert.Equal(HttpStatusCode.OK, await Restart(desk, pc).Status());

        await Move(admin, ceo, "The owner's own PC.", pc).Ok();
        var moved = await Listed(admin, pc);
        Assert.Equal((ceo, "workstations"), (moved.Text("group"), moved.Text("groupAuto")));
        Assert.Equal(("admin", "The owner's own PC."), (moved.Text("groupBy"), moved.Text("groupWhy")));
        Assert.Empty(await List(desk));
        Assert.Equal(HttpStatusCode.NotFound, await Restart(desk, pc).Status());
        Assert.Contains(
            App.Services.GetRequiredService<ActivityLog>().Recent(50),
            e => e.Action == "client.group" && e.Title == "Moved CEO-PC from Workstations to CEO computers");

        // moving takes Run and change on both ends
        await Levels(admin, role, "Desk", new() { ["workstations"] = 4, [ceo] = 2 }).Ok();
        Assert.Equal(HttpStatusCode.OK, await Restart(desk, pc).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await Move(desk, null, null, pc).Status());

        await Levels(admin, role, "Desk", new() { ["workstations"] = 4, [ceo] = 3 }).Ok();
        var into = await Move(desk, "servers", null, pc);
        Assert.Equal(HttpStatusCode.Forbidden, into.StatusCode);
        Assert.Contains("Servers", await into.Error());
        Assert.Equal(HttpStatusCode.BadRequest, await Move(desk, "no-such-group", null, pc).Status());

        // no group puts it back where it belongs
        await Move(desk, null, null, pc).Ok();
        var back = await Listed(admin, pc);
        Assert.Equal("workstations", back.Text("group"));
        Assert.Equal(JsonValueKind.Null, back.GetProperty("groupBy").ValueKind);
    }

    [Fact]
    public async Task A_level_is_set_only_up_to_the_setter_s_own_and_raising_one_takes_confirming()
    {
        var admin = await App.Admin();
        var lead = await admin.AddPerson("lead",
            await Role(
                admin,
                "Leads",
                1,
                new() { ["servers"] = 1, ["workstations"] = 2 },
                "access.view",
                "access.roles",
                "seats.view",
                "seats.actions"));
        var desk = await Role(admin, "Desk", 2, [], "seats.view");

        await Levels(lead, desk, "Desk", new() { ["workstations"] = 2 }).Ok();
        var over = await Levels(lead, desk, "Desk", new() { ["workstations"] = 3 });
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        Assert.Contains("only up to your own roles' level there (View and run)", await over.Error());
        Assert.Equal(HttpStatusCode.BadRequest, await Levels(lead, desk, "Desk", new() { ["workstations"] = 2, ["servers"] = 2 }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await Levels(lead, desk, "Desk", new() { ["workstations"] = 2 }, newGroups: 1).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await Levels(lead, desk, "Desk", new() { ["workstations"] = 2, ["nowhere"] = 1 }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await Levels(lead, desk, "Desk", new() { ["workstations"] = 5 }).Status());

        // a group follows the one it's in until the role has a level of its own there
        static (int Level, bool Own) Of(JsonElement group, string role) =>
            group.Items("roles").Where(r => r.Text("id") == role).Select(r => (r.Number("level"), r.Is("own"))).Single();
        Assert.Equal((2, false), Of(await Group(admin, "laptops"), desk));

        await Levels(admin, desk, "Desk", new() { ["workstations"] = 2, ["laptops"] = 0 }).Ok();
        Assert.Equal((0, true), Of(await Group(admin, "laptops"), desk));
        Assert.Equal((4, true), Of(await Group(admin, "laptops"), "admin"));

        // more is a grant and is confirmed, less isn't
        var cold = await App.SignedIn(confirmed: false);
        var raise = await Levels(cold, desk, "Desk", new() { ["workstations"] = 4 });
        Assert.Equal(HttpStatusCode.Forbidden, raise.StatusCode);
        Assert.True((await raise.Refusal()).TryGetProperty("confirm", out _));

        await Levels(cold, desk, "Desk", new() { ["workstations"] = 1, ["laptops"] = 0 }).Ok();
        Assert.Contains(
            App.Services.GetRequiredService<ActivityLog>().Recent(50),
            e => e.Action == "role.change" && e.Detail?.Contains("Device access: Workstations from View and run to View") == true);
    }

    [Fact]
    public async Task Groups_are_made_inside_one_another_renamed_and_deleted_only_when_they_hold_nothing()
    {
        var admin = await App.Admin();
        var pc = await Computer("KIOSK-1", "Windows 11 Pro");
        var role = await Role(admin, "Desk", 2, new() { ["workstations"] = 2 }, "seats.view", "seats.actions");
        var desk = await admin.AddPerson("desk", role);

        // it takes Change client settings
        Assert.Equal(HttpStatusCode.Forbidden, await desk.PostAsJsonAsync("/api/devices/groups", new { name = "Mine" }).Status());

        var kiosks = await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Kiosks", parent = "workstations" }).Id();
        Assert.Contains("already exists", await admin.PostAsJsonAsync("/api/devices/groups", new { name = "kiosks" }).Error());
        Assert.Contains(
            "inside another group",
            await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Lobby", parent = kiosks }).Error());
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/devices/groups", new { name = "" }).Status());

        // inside Workstations it has Workstations' level in every role
        await Move(admin, kiosks, null, pc).Ok();
        Assert.Equal(HttpStatusCode.OK, await Restart(desk, pc).Status());

        await admin.PostAsJsonAsync("/api/devices/groups", new { id = kiosks, name = "Lobby kiosks" }).Ok();
        Assert.Equal(("Lobby kiosks", 1), ((await Group(admin, kiosks)).Text("name"), (await Group(admin, kiosks)).Number("computers")));

        Assert.Contains("cannot be deleted", await admin.PostAsync("/api/devices/groups/workstations/delete", null).Error());
        Assert.Contains("holds 1 computer", await admin.PostAsync($"/api/devices/groups/{kiosks}/delete", null).Error());

        await Levels(admin, role, "Desk", new() { ["workstations"] = 2, [kiosks] = 1 }).Ok();
        await Move(admin, null, null, pc).Ok();
        await admin.PostAsync($"/api/devices/groups/{kiosks}/delete", null).Ok();
        Assert.DoesNotContain(kiosks, await admin.GetStringAsync("/api/devices/groups"));
        Assert.False(
            (await admin.GetJson("/api/roles"))
                .Items("roles")
                .Single(r => r.Text("id") == role)
                .GetProperty("levels")
                .TryGetProperty(kiosks, out _));
    }

    [Fact]
    public async Task A_workflow_runs_only_on_computers_where_its_maker_may_do_its_steps()
    {
        var admin = await App.Admin();
        var server = await Computer("FS01", "Windows Server 2022 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var desk = await With(
            admin,
            "desk",
            new() { ["servers"] = 1, ["workstations"] = 2 },
            "seats.view",
            "seats.actions",
            "seats.workflows");

        var restart = await admin.AddJob("Restart it", new { kind = "restart" });
        var patch = await admin.AddJob("Install updates", new { kind = "updates" });
        Task<HttpResponseMessage> Saves(object on) => desk.PostAsJsonAsync("/api/devices/workflows", on);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await Saves(new { name = "Restarts", on = true, when = "restart", all = true, jobs = new[] { restart } }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await Saves(new
            {
                name = "Restarts",
                on = true,
                when = "restart",
                clients = new[] { server, pc },
                jobs = new[] { restart },
            }).Status());

        var mine = await Saves(new
        {
            name = "Restarts",
            on = true,
            when = "restart",
            groups = new[] { "workstations", "laptops" },
            jobs = new[] { restart },
        }).Id();
        var ran = await desk.PostAsync($"/api/devices/workflows/{mine}/run", null).Json();
        Assert.Equal(1, ran.Number("computers"));
        Assert.Equal([pc], App.Services.GetRequiredService<JobHistory>().Find(ran.Text("id"))!.Everyone());

        // a group inside one it runs on is part of it, a group of its own isn't
        var kiosks = await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Kiosks", parent = "workstations" }).Id();
        var ceo = await admin.PostAsJsonAsync("/api/devices/groups", new { name = "CEO computers" }).Id();
        var workflow = App.Services.GetRequiredService<Workflows>().Find(mine)!;
        Assert.Equal(
            ["laptops", "workstations", kiosks],
            App.Services.GetRequiredService<Jobs>().Reaches(workflow).Order(StringComparer.Ordinal).OrderBy(g => g == kiosks));
        Assert.DoesNotContain(ceo, App.Services.GetRequiredService<Jobs>().Reaches(workflow));

        // it runs where their roles don't reach, so they may only turn it off
        var theirs = await admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "Patch",
            on = false,
            when = "updates",
            all = true,
            jobs = new[] { patch },
        }).Id();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync($"/api/devices/workflows/{theirs}/on", new { on = true }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync("/api/devices/workflows", new
            {
                id = theirs,
                name = "Patch",
                on = true,
                when = "updates",
                groups = new[] { "workstations" },
                jobs = new[] { patch },
            }).Status());
        Assert.Equal(HttpStatusCode.OK, await desk.PostAsJsonAsync($"/api/devices/workflows/{theirs}/on", new { on = false }).Status());
        Assert.Equal(2, (await admin.PostAsync($"/api/devices/workflows/{theirs}/run", null).Json()).Number("computers"));
        Assert.NotEqual(server, pc);
    }

    // the files the way 1.1.538 wrote them, with tiers instead of groups
    private void WriteTiers(string old, string till, string lathe)
    {
        File.Delete(Path.Combine(Data, "groups.json"));
        Rewrite("roles.json", file =>
        {
            file["version"] = 8;
            foreach (var role in file["roles"]!.AsArray())
            {
                role!.AsObject().Remove("levels");
                role.AsObject().Remove("newGroups");
                var permissions = role["permissions"]!.AsArray();
                if (permissions.FirstOrDefault(p => p!.GetValue<string>() == "seats.groups") is { } renamed)
                {
                    permissions[permissions.IndexOf(renamed)] = "seats.tiers";
                }
            }
        });
        Rewrite("clients.json", file =>
        {
            void Tier(string id, int tier, string? why)
            {
                var client = file["clients"]!.AsArray().Single(x => x!["id"]!.GetValue<string>() == id)!;
                client["tier"] = tier;
                client["tierBy"] = "admin";
                client["tierAt"] = "2026-12-01T10:00:00Z";
                client["tierWhy"] = why;
            }

            Tier(old, 2, null); // a server someone lowered
            Tier(till, 1, "The shop's till.");
            Tier(lathe, 0, "Runs the lathe. Do not touch.");
        });
        Rewrite("workflows.json", file => file["workflows"]!.AsArray().Single()!["tier"] = 2);
        Rewrite("watch.json", file => file["programs"]!.AsArray().Single(p => p!["name"]!.GetValue<string>() == "AnyDesk")!["tier"] = 0);
    }

    [Fact]
    public async Task Tiers_become_groups_and_every_role_keeps_what_it_did()
    {
        var admin = await App.Admin();
        var server = await Computer("FS01", "Windows Server 2022 Standard");
        var old = await Computer("OLD-SRV", "Windows Server 2012 R2 Standard");
        var pc = await Computer("SHOP-PC", "Windows 11 Pro");
        var till = await Computer("TILL-PC", "Windows 11 Pro");
        var lathe = await Computer("LATHE-PC", "Windows 7 Professional");
        var leads = await Role(admin, "Leads", 1, [], "seats.view", "seats.actions", "seats.groups");
        var desks = await Role(admin, "Desks", 2, [], "seats.view", "seats.actions");
        App.Services.GetRequiredService<Accounts>().Add("lead", "lead password", Roles.User);
        App.Services.GetRequiredService<Accounts>().Add("desk", "desk password", Roles.User);
        await admin.PostAsJsonAsync($"/api/roles/{leads}/members", new { kind = "local", name = "lead" }).Ok();
        await admin.PostAsJsonAsync($"/api/roles/{desks}/members", new { kind = "local", name = "desk" }).Ok();
        var flow = await admin.AddWorkflow("Restarts", "restart", on: true, new { kind = "restart" });
        await admin.PostAsJsonAsync("/api/devices/watch", new
        {
            name = "AnyDesk",
            matches = new[] { new { by = "publisher", value = "AnyDesk Software GmbH" } },
        }).Ok();
        App.Services.GetRequiredService<Clients>().Flush();
        App.Dispose();
        WriteTiers(old, till, lathe);
        Restart();
        admin = await App.SignedIn();
        var lead = await App.SignedIn("lead", "lead password");
        var desk = await App.SignedIn("desk", "desk password");

        // tier 0 became Servers, 2 became Workstations, and tier 1 got a group of its own
        async Task<string> GroupOf(string computer) => (await Listed(admin, computer)).Text("group");
        Assert.Equal("servers", await GroupOf(server));
        Assert.Equal("workstations", await GroupOf(old));
        Assert.Equal("workstations", await GroupOf(pc));
        Assert.Equal("tier1", await GroupOf(till));
        Assert.Equal("servers", await GroupOf(lathe));
        Assert.Equal(
            ("admin", "The shop's till."),
            ((await Listed(admin, till)).Text("groupBy"), (await Listed(admin, till)).Text("groupWhy")));
        Assert.Equal(JsonValueKind.Null, (await Listed(admin, pc)).GetProperty("groupBy").ValueKind);
        Assert.Equal("Tier 1", (await Group(admin, "tier1")).Text("name"));

        // each role works where its tier did, tier 0 is Administrator's alone
        Assert.Equal(5, (await List(lead)).Length);
        Assert.Equal(5, (await List(desk)).Length);

        async Task<HttpStatusCode[]> Reach(HttpClient page) =>
        [
            (await Restart(page, pc)).StatusCode,
            (await Restart(page, old)).StatusCode,
            (await Restart(page, till)).StatusCode,
            (await Restart(page, server)).StatusCode,
            (await Restart(page, lathe)).StatusCode,
        ];
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden],
            await Reach(lead));
        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden],
            await Reach(desk));
        Assert.All(await Reach(admin), status => Assert.Equal(HttpStatusCode.OK, status));

        // Change computer tiers became Change computer groups
        await Move(lead, "workstations", null, till).Ok();
        Assert.Equal(HttpStatusCode.Forbidden, await Move(lead, "servers", null, till).Status());

        // tier 2 is Workstations and Laptops now, tier 0 is Servers
        var saved = (await admin.GetJson("/api/devices/workflows")).EnumerateArray().Single(w => w.Text("id") == flow);
        Assert.Equal(["workstations", "laptops"], saved.Texts("groups"));

        var watched = (await admin.GetJson("/api/devices/watch")).Items("programs").Single(p => p.Text("name") == "AnyDesk");
        Assert.Equal("servers", watched.Text("group"));
    }
}
