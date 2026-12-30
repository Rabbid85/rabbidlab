using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>which permission opens what in Roles and people, and how far a role's levels go</summary>
public sealed class RolePermissionsTests : IDisposable
{
    private const string Lab = "OU=Lab,DC=amw,DC=com";
    private static readonly string[] CanManageRoles = [Permissions.AccessRoles];
    private static readonly string[] CanManageMembers = [Permissions.AccessMembers];
    private static readonly string[] CanManageAccounts = [Permissions.AccessLocal];
    private static readonly string[] CanChangeGroups = [Permissions.SeatsSettings];

    // everything in Roles and people and the groups, and the permissions that open it
    private static readonly Dictionary<string, string[]> Opens = new()
    {
        ["GET /api/roles"] = [Permissions.AccessView],
        ["GET /api/me/roles"] = [.. Permissions.All],
        ["GET /api/roles/search"] = CanManageMembers,
        ["POST /api/roles"] = CanManageRoles,
        ["POST /api/roles/none"] = CanManageRoles,
        ["POST /api/roles/none/mfa"] = CanManageRoles,
        ["POST /api/roles/none/delete"] = CanManageRoles,
        ["POST /api/roles/none/members"] = CanManageMembers,
        ["POST /api/roles/none/members/edit"] = CanManageMembers,
        ["POST /api/roles/none/members/remove"] = CanManageMembers,
        ["POST /api/accounts"] = CanManageAccounts,
        ["POST /api/accounts/none/password"] = CanManageAccounts,
        ["POST /api/accounts/none/remove"] = CanManageAccounts,
        ["GET /api/devices/groups"] = [Permissions.SeatsView, Permissions.AccessView, Permissions.SeatsSettings],
        ["POST /api/devices/groups"] = CanChangeGroups,
        ["POST /api/devices/groups/none/delete"] = CanChangeGroups,
        ["POST /api/clients/group"] = [Permissions.SeatsGroups],
        ["GET /api/preview"] = [],
    };

    private readonly string data = Directory.CreateTempSubdirectory("rabbidlab-").FullName;
    private readonly TestApp app;

    public RolePermissionsTests() => app = new TestApp(data);

    public void Dispose()
    {
        app.Dispose();
        Directory.Delete(data, true);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage answer) => await answer.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<string> Error(HttpResponseMessage answer) => (await Json(answer)).GetProperty("error").GetString()!;

    private static Task<HttpResponseMessage> Ask(HttpClient page, string request)
    {
        var (method, path) = (request.Split(' ')[0], request.Split(' ')[1]);
        return method == "GET" ? page.GetAsync(path) : page.PostAsJsonAsync(path, new { });
    }

    private static async Task<string> Make(HttpClient admin, object form) =>
        (await Json((await admin.PostAsJsonAsync("/api/roles", form)).EnsureSuccessStatusCode())).GetProperty("id").GetString()!;

    private static async Task<JsonElement> RoleOf(HttpClient admin, string id) =>
        (await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("roles").EnumerateArray().Single(role => role.GetProperty("id").GetString() == id);

    private static async Task Set(HttpClient admin, string role, object form) =>
        (await admin.PostAsJsonAsync($"/api/roles/{role}", form)).EnsureSuccessStatusCode();

    private static async Task Give(HttpClient admin, string role, string username) =>
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name = username })).EnsureSuccessStatusCode();

    private async Task<HttpClient> SignIn(string username, bool isConfirmed = true, params string[] roles)
    {
        var password = $"{username} password";
        app.Services.GetRequiredService<Accounts>().Add(username, password, Roles.User);
        var admin = await app.SignedIn();
        foreach (var role in roles)
        {
            await Give(admin, role, username);
        }

        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username, password })).EnsureSuccessStatusCode();
        if (isConfirmed)
        {
            await TestApp.Confirm(page, password);
        }
        return page;
    }

    [Fact]
    public async Task Each_permission_opens_what_it_says_in_Roles_and_people_and_nothing_else()
    {
        var admin = await app.SignedIn();
        var role = await Make(admin, new { name = "Tried", color = "#5FD4A0" });
        var person = await SignIn("tried", true, role);

        foreach (var permission in Permissions.All.Where(key => key != Permissions.ScriptsRun).Order())
        {
            await Set(admin, role, new { permissions = new[] { permission } });

            foreach (var (request, needs) in Opens)
            {
                var answer = await Ask(person, request);
                var isOpen = answer.StatusCode != HttpStatusCode.Forbidden;
                Assert.True(isOpen == needs.Contains(permission), $"{permission} and {request}: {(int) answer.StatusCode}");
            }
        }
    }

    [Fact]
    public async Task Administrator_opens_all_of_it_and_someone_signed_out_none()
    {
        var admin = await app.SignedIn();
        var stranger = app.Page();

        foreach (var request in Opens.Keys)
        {
            Assert.NotEqual(HttpStatusCode.Forbidden, (await Ask(admin, request)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Ask(stranger, request)).StatusCode);
        }
    }

    [Fact]
    public async Task Giving_more_takes_Confirm_its_you_and_giving_less_does_not()
    {
        var admin = await app.SignedIn();
        var role = await Make(admin, new { name = "Desk", color = "#5FD4A0", tier = 2, permissions = new[] { "seats.view", "seats.wmi" }, levels = new { servers = 2 }, newPolicies = 2, scriptDefault = 2 });
        await SignIn("mlopez");
        var cold = await app.SignedIn(confirmed: false);

        async Task<bool> Asks(string path, object form)
        {
            var answer = await cold.PostAsJsonAsync(path, form);
            return answer.StatusCode == HttpStatusCode.Forbidden && (await Json(answer)).TryGetProperty("confirm", out _);
        }

        Assert.True(await Asks($"/api/roles/{role}", new { permissions = new[] { "seats.view", "seats.wmi", "links.edit" } }));
        Assert.True(await Asks($"/api/roles/{role}", new { tier = 1 }));
        Assert.True(await Asks($"/api/roles/{role}", new { levels = new { servers = 3 } }));
        Assert.True(await Asks($"/api/roles/{role}", new { newGroups = 1 }));
        Assert.True(await Asks($"/api/roles/{role}", new { policies = new { servers = 3 } }));
        Assert.True(await Asks($"/api/roles/{role}", new { newPolicies = 3 }));
        Assert.True(await Asks($"/api/roles/{role}", new { scriptDefault = 3 }));
        Assert.True(await Asks("/api/roles", new { name = "New", levels = new { servers = 1 } }));
        Assert.True(await Asks("/api/roles", new { name = "New", newPolicies = 1 }));
        Assert.True(await Asks("/api/roles", new { name = "New", scriptDefault = 1 }));
        Assert.True(await Asks($"/api/roles/{role}/members", new { kind = "local", name = "mlopez" }));
        Assert.True(await Asks($"/api/roles/{role}/members/edit", new { kind = "local", name = "mlopez" }));
        Assert.True(await Asks("/api/accounts", new { username = "kiosk", password = "kiosk password" }));
        Assert.True(await Asks("/api/accounts/mlopez/password", new { password = "a new password" }));

        Assert.False(await Asks($"/api/roles/{role}", new { name = "Front desk", about = "Phones", permissions = new[] { "seats.view" }, levels = new { servers = 1 }, newPolicies = 0, scriptDefault = 1 }));
        Assert.False(await Asks($"/api/roles/{role}/members/remove", new { kind = "local", name = "mlopez" }));
        Assert.False(await Asks("/api/accounts/mlopez/remove", new { }));
        Assert.False(await Asks($"/api/roles/{role}/delete", new { }));
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(0, 1, true)]
    [InlineData(0, 2, true)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(1, 2, true)]
    [InlineData(2, 0, false)]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, false)]
    public async Task Only_a_higher_tier_changes_gives_or_takes_a_role(int own, int other, bool isAllowed)
    {
        string[] all = ["access.view", "access.roles", "access.members"];
        var admin = await app.SignedIn();
        var mine = own == 0 ? Roles.Admin : await Make(admin, new { name = "Mine", tier = own, permissions = all });
        var theirs = other == 0 ? Roles.Admin : await Make(admin, new { name = "Theirs", tier = other, permissions = all });
        var person = await SignIn("lead", true, mine);
        await SignIn("intern");
        if (other > 0)
        {
            await Give(admin, theirs, "intern");
        }

        var member = new { kind = "local", name = "intern" };
        var expected = isAllowed ? HttpStatusCode.OK : HttpStatusCode.BadRequest;

        Assert.Equal(isAllowed, (await RoleOf(person, theirs)).GetProperty("manage").GetBoolean());
        if (other == 0)
        {
            Assert.Equal(expected, (await person.PostAsJsonAsync($"/api/roles/{theirs}/members", member)).StatusCode);
            return;
        }
        Assert.Equal(expected, (await person.PostAsJsonAsync($"/api/roles/{theirs}", new { about = "Changed" })).StatusCode);
        Assert.Equal(expected, (await person.PostAsJsonAsync($"/api/roles/{theirs}/members/edit", member)).StatusCode);
        Assert.Equal(expected, (await person.PostAsJsonAsync($"/api/roles/{theirs}/members/remove", member)).StatusCode);
        Assert.Equal(expected, (await person.PostAsJsonAsync($"/api/roles/{theirs}/delete", new { })).StatusCode);
    }

    [Fact]
    public async Task A_copy_of_a_role_has_no_more_than_whoever_made_it()
    {
        var admin = await app.SignedIn();
        var strong = await Make(admin, new
        {
            name = "Strong", permissions = new[] { "seats.view", "seats.remove", "ad.view" }, levels = new { servers = 4, workstations = 4 }, newGroups = 4,
            policies = new { servers = 3 }, newPolicies = 3, scriptCategories = new Dictionary<string, int> { ["Domain"] = 4 }, scriptDefault = 4,
        });
        var lead = await Make(admin, new
        {
            name = "Lead", permissions = new[] { "access.view", "access.roles", "seats.view", "ad.view" }, levels = new { servers = 1, workstations = 2 }, newGroups = 1,
            newPolicies = 1, scriptDefault = 1,
        });
        await Set(admin, lead, new { scope = new[] { Lab } });
        var person = await SignIn("lead", true, lead);

        var copy = await RoleOf(admin, await Make(person, new { name = "Copy", copy = strong }));
        int Number(string of, string? at = null) => (at is null ? copy.GetProperty(of) : copy.GetProperty(of).GetProperty(at)).GetInt32();

        Assert.Equal(["seats.view"], copy.GetProperty("permissions").EnumerateArray().Select(key => key.GetString())); // ad.view reaches further than Lead does
        Assert.Equal((1, 2, 1), (Number("levels", "servers"), Number("levels", "workstations"), Number("newGroups")));
        Assert.Equal((1, 1), (Number("policies", "servers"), Number("newPolicies")));
        Assert.Equal((1, 1), (Number("scriptCategories", "Domain"), Number("scriptDefault")));
        Assert.Equal(2, Number("tier"));
    }

    [Fact]
    public async Task A_refused_change_leaves_the_role_as_it_was()
    {
        var admin = await app.SignedIn();
        var role = await Make(admin, new { name = "Desk", color = "#5FD4A0", levels = new { servers = 1 }, newPolicies = 1 });
        var before = (await RoleOf(admin, role)).GetRawText();

        var refused = await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Front desk", levels = new { servers = 4 }, newPolicies = 3, scriptCategories = new Dictionary<string, int> { ["Not there"] = 1 },
        });
        await Make(admin, new { name = "Another", color = "#5FD4A0" });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(before, (await RoleOf(admin, role)).GetRawText());
    }

    [Fact]
    public async Task An_account_is_not_made_when_it_cannot_have_its_roles()
    {
        var admin = await app.SignedIn();
        var lead = await Make(admin, new { name = "Lead", permissions = new[] { "access.view", "access.local", "access.members", "ad.view" } });
        await Set(admin, lead, new { scope = new[] { Lab } });
        var desk = await Make(admin, new { name = "Desk", tier = 2 });
        var everywhere = await Make(admin, new { name = "Everywhere", tier = 2, permissions = new[] { "ad.view" } });
        var person = await SignIn("lead", true, lead);

        var refused = await person.PostAsJsonAsync("/api/accounts", new { username = "kiosk", password = "kiosk password", roles = new[] { desk, everywhere } });
        var made = await person.PostAsJsonAsync("/api/accounts", new { username = "kiosk", password = "kiosk password", roles = new[] { desk } });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.StartsWith("This assignment can't reach further", await Error(refused));
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        Assert.Equal(1, (await RoleOf(admin, desk)).GetProperty("members").GetArrayLength());
    }

    [Fact]
    public void Administrator_has_every_level_and_a_group_follows_the_one_it_is_in()
    {
        var admin = new Role { Id = Roles.Admin };
        var desk = new Role { Id = "desk", Levels = new() { ["servers"] = 1, ["laptops"] = 0 }, NewGroups = 2, Policies = new() { ["servers"] = 0 }, NewPolicies = 1 };

        Assert.Equal((DeviceGroups.Remove, DevicePolicies.Delete), (Roles.LevelIn(admin, ["servers"]), Roles.PolicyLevel(admin, "servers")));
        Assert.Equal(1, Roles.LevelIn(desk, ["dcs", "servers"]));
        Assert.Equal(0, Roles.LevelIn(desk, ["laptops", "workstations"]));
        Assert.Equal(2, Roles.LevelIn(desk, ["kiosks"]));
        Assert.Equal((0, 1), (Roles.PolicyLevel(desk, "servers"), Roles.PolicyLevel(desk, "kiosks")));
    }

    [Fact]
    public async Task The_activity_log_says_what_changed_about_a_role()
    {
        var admin = await app.SignedIn();
        var role = await Make(admin, new { name = "Desk", tier = 2, permissions = new[] { "ad.view", "seats.view" }, levels = new { servers = 1 } });

        await Set(admin, role, new
        {
            name = "Front desk", about = "Phones", tier = 1, permissions = new[] { "ad.view", "links.edit" }, scope = new[] { Lab }, levels = new { servers = 2 }, newGroups = 1,
            policies = new { workstations = 2 }, newPolicies = 1, scriptDefault = 1,
        });
        var log = app.Services.GetRequiredService<ActivityLog>().Recent(5).First(entry => entry.Action == "role.change");

        Assert.Equal("Changed the role Front desk", log.Title);
        Assert.StartsWith("Scripts: every category from No access to Run; ", log.Detail);
        Assert.Equal(
            " Device policies: Servers from No access to View; Workstations from No access to View and edit; new policies from No access to View."
            + " Device access: Servers from View to View and run; Domain controllers from View to View and run; Workstations from No access to View; Laptops from No access to View;"
            + " new groups from No access to View. Renamed from Desk. Moved from tier 2 to tier 1. Permissions added: Manage links. Permissions removed: View computers."
            + " Scope: Lab. Colour or description changed.", log.Detail![log.Detail.IndexOf(" Device policies")..]);
    }

    [Fact]
    public async Task The_page_gets_every_field_of_a_role_it_reads()
    {
        var admin = await app.SignedIn();
        await Give(admin, Roles.Admin, await Account(admin, "spare"));

        var answer = await admin.GetFromJsonAsync<JsonElement>("/api/roles");
        static string Names(JsonElement of) => string.Join(' ', of.EnumerateObject().Select(field => field.Name));

        Assert.Equal("catalog scoped roles people company local domain machine windowsAdmins me", Names(answer));
        Assert.Equal(
            "id name about color tier levels newGroups policies newPolicies scriptCategories scriptDefault scriptOwn permissions scope mfa members builtIn manage",
            Names(answer.GetProperty("roles")[0]));
        Assert.Equal("kind name display added addedBy scope ends reason", Names(answer.GetProperty("roles")[0].GetProperty("members")[0]));
        Assert.Equal("source username name domain groups lastSignIn mfa mfaReset signIn companyLast", Names(answer.GetProperty("people")[0]));
        Assert.Equal("username source roles tier can newGroups newPolicies", Names(answer.GetProperty("me")));
        Assert.Equal("key name icon actions", Names(answer.GetProperty("catalog")[0]));
        Assert.Equal("key name about needs", Names(answer.GetProperty("catalog")[0].GetProperty("actions")[0]));
    }

    private static async Task<string> Account(HttpClient admin, string username)
    {
        (await admin.PostAsJsonAsync("/api/accounts", new { username, password = $"{username} password" })).EnsureSuccessStatusCode();
        return username;
    }
}
