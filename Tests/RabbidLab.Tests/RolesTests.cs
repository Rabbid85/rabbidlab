using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Roles and people: what each role allows, who's in them, the order they're in, and who can sign in.</summary>
public sealed class RolesTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-roles-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public RolesTests()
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

    private static async Task<JsonElement> Json(HttpClient page, string path) => await (await page.GetAsync(path)).Content.ReadFromJsonAsync<JsonElement>();

    private static IEnumerable<string?> Ids(JsonElement me) => me.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("id").GetString());

    /// <summary>Makes a role and returns its id.</summary>
    private static async Task<string> Make(HttpClient page, string name, params string[] permissions)
    {
        var made = await page.PostAsJsonAsync("/api/roles", new { name, color = "#5FD4A0" });
        made.EnsureSuccessStatusCode();
        var id = (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
        (await page.PostAsJsonAsync($"/api/roles/{id}", new { name, color = "#5FD4A0", permissions })).EnsureSuccessStatusCode();
        return id;
    }

    private async Task<HttpClient> SignIn(string username, string password)
    {
        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username, password })).EnsureSuccessStatusCode();
        await TestApp.Confirm(page, password);
        return page;
    }

    [Fact]
    public async Task The_groups_from_before_roles_become_Administrator_and_User()
    {
        File.WriteAllText(Path.Combine(data, "accounts.json"),
            """{ "local": [], "directory": { "domain": "amw.com", "group": "Domain Users", "adminGroup": "Domain Admins", "stamp": "S1" } }""");

        var awiles = await SignIn("awiles", "domain pass");
        var jreyes = await SignIn("jreyes", "user pass");

        Assert.Equal(["admin", "user"], Ids(await Json(awiles, "/api/signin")));
        Assert.Equal(["user"], Ids(await Json(jreyes, "/api/signin")));
        Assert.True(File.Exists(Path.Combine(data, "roles.json")));
    }

    [Fact]
    public async Task A_role_made_with_permissions_needs_Confirm_its_you_and_keeps_them()
    {
        var unconfirmed = await app.SignedIn(confirmed: false);
        var refused = await unconfirmed.PostAsJsonAsync("/api/roles", new { name = "Service desk", color = "#5FD4A0", permissions = new[] { "seats.view", "ad.password" } });
        var blank = await unconfirmed.PostAsJsonAsync("/api/roles", new { name = "Blank one", color = "#5FD4A0" });
        var admin = await app.SignedIn();
        var made = await admin.PostAsJsonAsync("/api/roles", new { name = "Service desk", about = "First-line support", color = "#5FD4A0", permissions = new[] { "seats.view", "ad.password" } });
        var unknown = await admin.PostAsJsonAsync("/api/roles", new { name = "Odd one", color = "#5FD4A0", permissions = new[] { "no.such.thing" } });
        var roles = (await Json(admin, "/api/roles")).GetProperty("roles").EnumerateArray().ToList();
        var desk = roles.Single(r => r.GetProperty("name").GetString() == "Service desk");

        Assert.False(refused.IsSuccessStatusCode);
        Assert.True(blank.IsSuccessStatusCode); // a role with nothing in it grants nothing
        made.EnsureSuccessStatusCode();
        Assert.Equal(["ad.password", "seats.view"], desk.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Order());
        Assert.Equal("First-line support", desk.GetProperty("about").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.DoesNotContain(roles, r => r.GetProperty("name").GetString() == "Odd one"); // refused permissions leave no half-made role
    }

    [Fact]
    public async Task A_role_allows_what_it_says_and_nothing_else()
    {
        var admin = await app.SignedIn();
        var help = await Make(admin, "Help desk", "seats.view", "activity.view");
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "mlopez", password = "user password", roles = new[] { help } })).EnsureSuccessStatusCode();
        var mlopez = await SignIn("mlopez", "user password");

        Assert.Equal([help, "user"], Ids(await Json(mlopez, "/api/signin")));
        Assert.Equal(HttpStatusCode.OK, (await mlopez.GetAsync("/api/activity")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await mlopez.GetAsync("/api/clients")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mlopez.PostAsJsonAsync("/api/update/settings", new { automatic = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mlopez.GetAsync("/api/roles")).StatusCode);

        // Taking a permission away counts straight away, without signing in again.
        (await admin.PostAsJsonAsync($"/api/roles/{help}", new { name = "Help desk", color = "#5FD4A0", permissions = new[] { "seats.view" } })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await mlopez.GetAsync("/api/activity")).StatusCode);
    }

    [Fact]
    public async Task Nobody_changes_or_gives_a_role_in_their_own_tier_or_above_or_gives_what_they_cannot_do()
    {
        var admin = await app.SignedIn();
        var help = await Make(admin, "Help desk", "access.view", "access.roles", "access.members", "seats.view");
        var peer = await Make(admin, "Desk two", "seats.view");
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "mlopez", password = "user password", roles = new[] { help } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "intern", password = "intern password" })).EnsureSuccessStatusCode();
        var mlopez = await SignIn("mlopez", "user password");

        var ownRole = await mlopez.PostAsJsonAsync($"/api/roles/{help}", new { name = "Help desk", color = "#5FD4A0", permissions = new[] { "seats.view", "updates.install" } });
        var intoAdmin = await mlopez.PostAsJsonAsync("/api/roles/admin/members", new { kind = "local", name = "mlopez" });
        var samePeer = await mlopez.PostAsJsonAsync($"/api/roles/{peer}/members", new { kind = "local", name = "intern" });
        var lower = await Make(mlopez, "Interns", "seats.view");
        var beyond = await mlopez.PostAsJsonAsync($"/api/roles/{lower}", new { name = "Interns", color = "#5FD4A0", permissions = new[] { "seats.view", "updates.install" } });
        var up = await mlopez.PostAsJsonAsync($"/api/roles/{lower}", new { name = "Interns", color = "#5FD4A0", tier = 1 });
        var gives = await mlopez.PostAsJsonAsync($"/api/roles/{lower}/members", new { kind = "local", name = "intern" });
        var tiers = (await Json(admin, "/api/roles")).GetProperty("roles").EnumerateArray().ToDictionary(r => r.GetProperty("id").GetString()!, r => r.GetProperty("tier").GetInt32());

        Assert.Equal(HttpStatusCode.BadRequest, ownRole.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, intoAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, samePeer.StatusCode); // a tier 1 role, beside theirs
        Assert.Equal(HttpStatusCode.BadRequest, beyond.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, up.StatusCode);
        Assert.Equal(HttpStatusCode.OK, gives.StatusCode);
        Assert.Equal((0, 1, 1, 2, 2), (tiers["admin"], tiers[help], tiers[peer], tiers[lower], tiers["user"]));
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/roles/{lower}", new { name = "Interns", color = "#5FD4A0", tier = 1 })).StatusCode);
    }

    [Fact]
    public async Task An_assignment_works_only_in_its_OUs_and_stops_on_its_end_date()
    {
        const string lab = "OU=Lab,DC=amw,DC=com";
        var admin = await app.SignedIn();
        var desk = await Make(admin, "Desk", "ad.view", "ad.password");
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "temp", password = "temp password" })).EnsureSuccessStatusCode();
        var roles = app.Services.GetRequiredService<Roles>();
        var who = new Who(RabbidLab.Server.SignIn.Local, "temp", null, []);
        var ends = app.Clock.GetUtcNow().UtcDateTime.AddDays(3);

        var past = await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new { kind = "local", name = "temp", ends = app.Clock.GetUtcNow().UtcDateTime.AddDays(-1) });
        (await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new { kind = "local", name = "temp", scope = new[] { lab }, ends, reason = "Covering for Sam" })).EnsureSuccessStatusCode();
        var reach = roles.Reach(who, "ad.password");
        var member = (await Json(admin, "/api/roles")).GetProperty("roles").EnumerateArray().First(r => r.GetProperty("id").GetString() == desk).GetProperty("members")[0];
        (await admin.PostAsJsonAsync($"/api/roles/{desk}/members/edit", new { kind = "local", name = "temp", ends })).EnsureSuccessStatusCode(); // everywhere now
        var wider = roles.Reach(who, "ad.password");
        var during = roles.Allowed(who).Contains("ad.password");
        app.Clock.Advance(TimeSpan.FromDays(4));

        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        Assert.Equal([lab], reach);
        Assert.Equal("Covering for Sam", member.GetProperty("reason").GetString());
        Assert.Equal("Lab", member.GetProperty("scope")[0].GetProperty("path").GetString());
        Assert.Null(wider);
        Assert.True(during);
        Assert.DoesNotContain("ad.password", roles.Allowed(who)); // its end came
    }

    [Fact]
    public async Task A_roles_file_from_1_1_541_keeps_each_end_and_the_log_says_it_to_the_minute()
    {
        var admin = await app.SignedIn();
        var desk = await Make(admin, "Desk", "ad.view");
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "temp", password = "temp password" })).EnsureSuccessStatusCode();
        var ends = app.Clock.GetUtcNow().UtcDateTime.AddHours(1);
        (await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new { kind = "local", name = "temp", ends })).EnsureSuccessStatusCode();
        var logged = await admin.GetStringAsync("/api/activity");
        app.Dispose();
        // As 1.1.541 wrote an assignment given for an hour.
        var path = Path.Combine(data, "roles.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"ends\":", "\"minutes\": 60,\n          \"closed\": null,\n          \"ends\":"));
        File.Delete(path + ".bak");

        using var again = new TestApp(data);
        var roles = again.Services.GetRequiredService<Roles>();
        var who = new Who(RabbidLab.Server.SignIn.Local, "temp", null, []);
        var during = roles.Allowed(who).Contains("ad.view");
        var page = await again.SignedIn();
        (await page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", permissions = new[] { "ad.view" } })).EnsureSuccessStatusCode();
        var saved = File.ReadAllText(path);
        again.Clock.Advance(TimeSpan.FromHours(2));

        Assert.Contains($"Ends: {ends:yyyy-MM-dd HH:mm} UTC.", logged);
        Assert.True(during);
        Assert.DoesNotContain("\"minutes\"", saved);
        Assert.DoesNotContain("\"closed\"", saved);
        Assert.Contains("\"version\": 14", saved);
        Assert.DoesNotContain("ad.view", roles.Allowed(who)); // its end came, as it was given
    }

    [Fact]
    public async Task A_person_reads_their_own_roles_and_how_each_reached_them()
    {
        const string lab = "OU=Lab,DC=amw,DC=com";
        var admin = await app.SignedIn();
        var desk = await Make(admin, "Desk", "ad.view", "ad.password");
        await Make(admin, "Other", "seats.view");
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "temp", password = "temp password" })).EnsureSuccessStatusCode();
        var ends = app.Clock.GetUtcNow().UtcDateTime.AddDays(3);
        (await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new { kind = "local", name = "temp", scope = new[] { lab }, ends, reason = "Covering for Sam" })).EnsureSuccessStatusCode();
        var temp = await SignIn("temp", "temp password");

        var mine = (await Json(temp, "/api/me/roles")).GetProperty("roles").EnumerateArray().ToList();
        var held = mine[0];
        var through = held.GetProperty("through")[0];

        Assert.Equal([desk, "user"], mine.Select(r => r.GetProperty("id").GetString())); // not Other: they do not have it
        Assert.Equal(["ad.password", "ad.view"], held.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Order());
        Assert.Equal(("local", "temp", "Lab"), (through.GetProperty("kind").GetString(), through.GetProperty("name").GetString(), through.GetProperty("scope")[0].GetProperty("path").GetString()));
        Assert.Equal(ends, through.GetProperty("ends").GetDateTime().ToUniversalTime());
        Assert.False(through.TryGetProperty("reason", out _)); // why it was given stays in Roles and people
        Assert.Equal(0, mine[1].GetProperty("through").GetArrayLength()); // everyone has User
        Assert.False((await app.Page().GetAsync("/api/me/roles")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Active_Directory_accounts_need_a_role_to_sign_in()
    {
        var setup = app.Page();
        (await setup.PostAsJsonAsync("/api/setup/directory", new { domain = "amw.com", username = "awiles", password = "domain pass" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(setup, "domain pass");
        app.Directory.ListsAnonymously = true;
        (await setup.PostAsJsonAsync("/api/roles/user/members/remove", new { kind = "everyone", name = "ad" })).EnsureSuccessStatusCode();

        var refused = await app.Page().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" });
        var missing = await setup.PostAsJsonAsync("/api/roles/user/members", new { kind = "group", name = "Nobody Here" });
        (await setup.PostAsJsonAsync("/api/roles/user/members", new { kind = "group", name = "Domain Users" })).EnsureSuccessStatusCode();
        var jreyes = await SignIn("jreyes", "user pass");
        (await setup.PostAsJsonAsync("/api/roles/user/members/remove", new { kind = "group", name = "Domain Users" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await jreyes.GetAsync("/api/status")).StatusCode); // in no role now: signed out
        Assert.Equal(HttpStatusCode.OK, (await setup.GetAsync("/api/status")).StatusCode);
    }

    [Fact]
    public async Task Administrator_always_keeps_someone_and_nobody_removes_their_own_account()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "spare", password = "spare password" })).EnsureSuccessStatusCode();

        var emptyAdmins = await admin.PostAsJsonAsync("/api/roles/admin/members/remove", new { kind = "local", name = "admin" });
        var removeSelf = await admin.PostAsync("/api/accounts/admin/remove", null);
        var removeOther = await admin.PostAsync("/api/accounts/spare/remove", null);
        var deleteBuiltIn = await admin.PostAsync("/api/roles/user/delete", null);

        Assert.Equal(HttpStatusCode.BadRequest, emptyAdmins.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, removeSelf.StatusCode);
        Assert.Equal(HttpStatusCode.OK, removeOther.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, deleteBuiltIn.StatusCode);
        Assert.Equal(["admin", "user"], Ids(await Json(admin, "/api/signin")));
    }

    [Fact]
    public async Task Nobody_resets_or_removes_a_local_account_in_a_role_they_do_not_manage()
    {
        var admin = await app.SignedIn();
        var help = await Make(admin, "Help desk", "access.view", "access.local");
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "mlopez", password = "user password", roles = new[] { help } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "peer", password = "peer password", roles = new[] { help } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "spare", password = "spare password", roles = new[] { "admin" } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "kiosk", password = "kiosk password" })).EnsureSuccessStatusCode();
        var mlopez = await SignIn("mlopez", "user password");

        // Above them, or beside them: refused.
        var takeOver = await mlopez.PostAsJsonAsync("/api/accounts/admin/password", new { password = "taken over!" });
        var removeAdmin = await mlopez.PostAsync("/api/accounts/spare/remove", null);
        var besideThem = await mlopez.PostAsJsonAsync("/api/accounts/peer/password", new { password = "taken over!" });
        // In no role but User, and their own password: allowed.
        var below = await mlopez.PostAsJsonAsync("/api/accounts/kiosk/password", new { password = "new kiosk pass" });
        var removeBelow = await mlopez.PostAsync("/api/accounts/kiosk/remove", null);
        var own = await mlopez.PostAsJsonAsync("/api/accounts/mlopez/password", new { password = "my new password" });
        // An administrator manages every role.
        var byAdmin = await admin.PostAsJsonAsync("/api/accounts/peer/password", new { password = "set by admin" });
        var removeByAdmin = await admin.PostAsync("/api/accounts/spare/remove", null);

        Assert.Equal(HttpStatusCode.BadRequest, takeOver.StatusCode);
        Assert.Contains("Administrator", await takeOver.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, removeAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, besideThem.StatusCode);
        Assert.Equal(HttpStatusCode.OK, below.StatusCode);
        Assert.Equal(HttpStatusCode.OK, removeBelow.StatusCode);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal(HttpStatusCode.OK, byAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, removeByAdmin.StatusCode);
        await SignIn("admin", "correct horse"); // still the administrator's own password
        await SignIn("peer", "set by admin");
    }

    [Fact]
    public async Task People_change_their_own_password_with_the_current_one_and_every_session_of_theirs_ends()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "kiosk", password = "kiosk password" })).EnsureSuccessStatusCode();
        var kiosk = await SignIn("kiosk", "kiosk password");
        var elsewhere = await SignIn("kiosk", "kiosk password");
        var windows = await SignIn(@".\localadmin", "windows pass");

        var wrong = await kiosk.PostAsJsonAsync("/api/me/password", new { current = "not it", password = "a new password" });
        var tooShort = await kiosk.PostAsJsonAsync("/api/me/password", new { current = "kiosk password", password = "short" });
        var notOurs = await windows.PostAsJsonAsync("/api/me/password", new { current = "windows pass", password = "a new password" });
        var right = await kiosk.PostAsJsonAsync("/api/me/password", new { current = "kiosk password", password = "a new password" });
        var here = await kiosk.GetAsync("/api/sessions");
        var there = await elsewhere.GetAsync("/api/sessions");
        var adminStill = await admin.GetAsync("/api/sessions");

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("current password is incorrect", await wrong.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notOurs.StatusCode);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, here.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, there.StatusCode);
        Assert.Equal(HttpStatusCode.OK, adminStill.StatusCode);
        await SignIn("kiosk", "a new password");
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Page().PostAsJsonAsync("/api/signin", new { username = "kiosk", password = "kiosk password" })).StatusCode);
    }

    [Fact]
    public async Task A_lost_roles_file_makes_nobody_an_administrator_who_was_not_one()
    {
        var setup = app.Page();
        (await setup.PostAsJsonAsync("/api/setup/directory", new { domain = "amw.com", username = "awiles", password = "domain pass" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(setup, "domain pass");
        app.Services.GetRequiredService<Accounts>().AddAdmin("rescue", "rescue pass");
        (await setup.PostAsJsonAsync("/api/accounts", new { username = "kiosk", password = "kiosk password" })).EnsureSuccessStatusCode();
        app.Dispose();
        File.Delete(Path.Combine(data, "roles.json"));
        File.Delete(Path.Combine(data, "roles.json.bak"));

        using var again = new TestApp(data);
        async Task<IEnumerable<string?>> RolesOf(string username, string password)
        {
            var page = again.Page();
            (await page.PostAsJsonAsync("/api/signin", new { username, password })).EnsureSuccessStatusCode();
            return Ids(await Json(page, "/api/signin"));
        }

        // Everyone in the domain is a user again, and nobody an administrator because of it.
        Assert.Equal(["user"], await RolesOf("awiles", "domain pass"));
        Assert.Equal(["user"], await RolesOf("jreyes", "user pass"));
        Assert.Equal(["user"], await RolesOf(@".\kiosk", "kiosk password"));
        Assert.Equal(["admin", "user"], await RolesOf(@".\rescue", "rescue pass")); // made as an administrator, with --add-admin
    }

    [Fact]
    public async Task A_broken_roles_file_is_read_from_its_backup_copy_and_without_one_nobody_becomes_an_administrator()
    {
        var setup = app.Page();
        (await setup.PostAsJsonAsync("/api/setup/directory", new { domain = "amw.com", username = "awiles", password = "domain pass" })).EnsureSuccessStatusCode();
        app.Dispose();
        Assert.True(File.Exists(Path.Combine(data, "roles.json.bak")));
        File.WriteAllText(Path.Combine(data, "roles.json"), "{ \"roles\": [ {");

        // The copy from before the last change: awiles is still the administrator.
        using (var again = new TestApp(data))
        {
            var page = again.Page();
            (await page.PostAsJsonAsync("/api/signin", new { username = "awiles", password = "domain pass" })).EnsureSuccessStatusCode();
            Assert.Equal(["admin", "user"], Ids(await Json(page, "/api/signin")));
        }

        File.WriteAllText(Path.Combine(data, "roles.json"), "null");
        File.WriteAllText(Path.Combine(data, "roles.json.bak"), "");
        using (var again = new TestApp(data))
        {
            var page = again.Page();
            (await page.PostAsJsonAsync("/api/signin", new { username = "awiles", password = "domain pass" })).EnsureSuccessStatusCode();
            Assert.Equal(["user"], Ids(await Json(page, "/api/signin")));
        }
    }

    [Fact]
    public async Task Roles_from_before_the_split_keep_everything_Change_used_to_allow()
    {
        var admin = await app.SignedIn();
        var old = await Make(admin, "Old desk", "ad.view", "ad.change");
        var viewer = await Make(admin, "Viewer", "ad.view");
        var setup = await Make(admin, "AD setup", "ad.view", "ad.connect");
        var scripts = await Make(admin, "Scripts", "seats.view");
        var remover = await Make(admin, "Remover", "seats.remove");
        app.Dispose();
        // As a version before the split wrote it: no version, and Change alone.
        var path = Path.Combine(data, "roles.json");
        // Run scripts was a permission then, given by hand.
        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        file["roles"]!.AsArray().First(r => r!["id"]!.GetValue<string>() == scripts)!["permissions"]!.AsArray().Add("seats.scripts.run");
        File.WriteAllText(path, file.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).Replace("\"version\": 14,", "").Replace(",\n      \"seats.installs\"", "").Replace(",\r\n      \"seats.installs\"", ""));
        File.Delete(path + ".bak");

        using var again = new TestApp(data);
        var page = again.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" })).EnsureSuccessStatusCode();
        var all = (await Json(page, "/api/roles")).GetProperty("roles").EnumerateArray().ToList();
        var roles = all.ToDictionary(r => r.GetProperty("id").GetString()!, r => r.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList());

        // v3 upgrade: Group Policy view for roles that see all of AD, full access for roles that set up the AD account.
        Assert.Equal(["ad.change", "ad.enable", "ad.groups", "ad.password", "ad.view", "gpo.view"], roles[old]);
        Assert.Equal(["ad.view", "gpo.view"], roles[viewer]);
        Assert.Equal(["ad.connect", "ad.view", "gpo.change", "gpo.delete", "gpo.link", "gpo.view"], roles[setup]);
        // v4 upgrade: Install apps for roles that run scripts. v5: Network view for roles that see computers. v7: they saw the computers that wait too, and still do.
        // v14: Run scripts is no longer a permission: the role runs every category instead.
        Assert.Equal(["network.view", "seats.installs", "seats.new", "seats.view"], roles[scripts]);
        Assert.Equal(ScriptAccess.Run, all.Single(r => r.GetProperty("id").GetString() == scripts).GetProperty("scriptDefault").GetInt32());
        // v7: a role that removed computers can reject and decommission them, which each do less.
        Assert.Equal(["seats.decommission", "seats.new", "seats.reject", "seats.remove"], roles[remover]);
        Assert.DoesNotContain("seats.installs", roles[viewer]);
        Assert.DoesNotContain("network.view", roles[viewer]);
        // Once upgraded it stays as it's set: taking one away isn't undone at the next start.
        (await page.PostAsJsonAsync($"/api/roles/{old}", new { name = "Old desk", color = "#5FD4A0", permissions = new[] { "ad.view", "ad.change" } })).EnsureSuccessStatusCode();
        Assert.Contains("\"version\": 14", File.ReadAllText(path));

    }

    [Fact]
    public async Task A_role_with_the_panic_mode_permission_loses_it_and_can_still_be_saved()
    {
        var admin = await app.SignedIn();
        var desk = await Make(admin, "Desk", "ad.view");
        app.Dispose();
        // As 1.1.546 wrote it: version 12, and Turn on panic mode, which is gone.
        var path = Path.Combine(data, "roles.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"version\": 14,", "\"version\": 12,").Replace("\"ad.view\"", "\"access.panic\", \"ad.view\""));
        File.Delete(path + ".bak");

        using var again = new TestApp(data);
        var page = again.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" })).EnsureSuccessStatusCode();
        var role = (await Json(page, "/api/roles")).GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("id").GetString() == desk);

        Assert.Equal(["ad.view"], role.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        (await page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", permissions = new[] { "ad.view" } })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_role_s_scope_is_OUs_and_nobody_sets_one_wider_than_their_own()
    {
        const string lab = "OU=Lab,DC=amw,DC=com";
        var admin = await app.SignedIn();
        var lead = await Make(admin, "Lead", "access.view", "access.roles", "ad.view", "ad.password");
        var desk = await Make(admin, "Desk", "ad.view", "ad.password");
        (await admin.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", tier = 2 })).EnsureSuccessStatusCode(); // below Lead, so Lead can change it
        object Form(string name, string[] permissions, params string[] scope) => new { name, color = "#5FD4A0", permissions, scope };
        string[] leads = ["access.view", "access.roles", "ad.view", "ad.password"];
        string[] desks = ["ad.view", "ad.password"];
        (await admin.PostAsJsonAsync($"/api/roles/{lead}", Form("Lead", leads, lab))).EnsureSuccessStatusCode();
        // One inside another is the same as the outer one alone.
        (await admin.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks, $"OU=People,{lab}", $"OU=Temps,OU=People,{lab}"))).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "lead1", password = "user password", roles = new[] { lead } })).EnsureSuccessStatusCode();
        var lead1 = await SignIn("lead1", "user password");

        var notAnOu = await admin.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks, "People"));
        var elsewhere = await lead1.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks, "OU=Other,DC=amw,DC=com"));
        var everywhere = await lead1.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks));
        var beyond = await lead1.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", ["ad.view", "ad.password", "ad.delete"], $"OU=People,{lab}"));
        var inside = await lead1.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks, lab));
        var shown = (await Json(admin, "/api/roles")).GetProperty("roles").EnumerateArray().First(r => r.GetProperty("id").GetString() == desk).GetProperty("scope");
        var roles = app.Services.GetRequiredService<Roles>();
        var who = new Who(RabbidLab.Server.SignIn.Local, "lead1", null, []);

        Assert.Equal(HttpStatusCode.BadRequest, notAnOu.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, everywhere.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, beyond.StatusCode);
        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
        Assert.Equal("Lab", shown[0].GetProperty("path").GetString());
        Assert.Equal([lab], roles.Reach(who, "ad.password"));
        Assert.Null(roles.Reach(new Who(RabbidLab.Server.SignIn.Local, "admin", null, []), "ad.password"));
        // A second role without a scope that allows the same thing makes it everywhere.
        var wide = await Make(admin, "Wide", "ad.password");
        (await admin.PostAsJsonAsync($"/api/roles/{wide}/members", new { kind = "local", name = "lead1" })).EnsureSuccessStatusCode();
        Assert.Null(roles.Reach(who, "ad.password"));
        Assert.Equal([lab], roles.Reach(who, "ad.view"));
    }

    [Fact]
    public async Task Search_finds_groups_people_and_local_accounts()
    {
        var setup = app.Page();
        (await setup.PostAsJsonAsync("/api/setup/directory", new { domain = "amw.com", username = "awiles", password = "domain pass" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(setup, "domain pass");
        app.Directory.ListsAnonymously = true;
        (await setup.PostAsJsonAsync("/api/accounts", new { username = "jr-kiosk", password = "kiosk password" })).EnsureSuccessStatusCode();

        var found = (await Json(setup, "/api/roles/search?q=jr")).GetProperty("entries").EnumerateArray().Select(e => $"{e.GetProperty("kind").GetString()}:{e.GetProperty("name").GetString()}");

        Assert.Equal(["user:jreyes", "local:jr-kiosk"], found);
    }
}
