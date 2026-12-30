using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class RolesTests : AppTests
{
    private static IEnumerable<string?> Ids(JsonElement me) => me.GetProperty("user").Items("roles").Select(r => r.Text("id"));

    private static async Task<string> Make(HttpClient page, string name, params string[] permissions)
    {
        var made = await page.PostAsJsonAsync("/api/roles", new { name, color = "#5FD4A0" });
        made.EnsureSuccessStatusCode();
        var id = await made.Id();
        await page.PostAsJsonAsync($"/api/roles/{id}", new { name, color = "#5FD4A0", permissions }).Ok();
        return id;
    }

    private async Task<HttpClient> SignIn(string username, string password)
    {
        var page = App.Page();
        await page.PostAsJsonAsync("/api/signin", new { username, password }).Ok();
        await page.Confirm(password);
        return page;
    }

    [Fact]
    public async Task The_groups_from_before_roles_become_Administrator_and_User()
    {
        File.WriteAllText(
            Path.Combine(Data, "accounts.json"),
            """
                { "local": [], "directory": { "domain": "contoso.com", "group": "Domain Users", "adminGroup": "Domain Admins",
                "stamp": "S1" } }
                """);

        var acole = await SignIn("acole", "domain pass");
        var jreyes = await SignIn("jreyes", "user pass");

        Assert.Equal(["admin", "user"], Ids(await acole.GetJson("/api/signin")));
        Assert.Equal(["user"], Ids(await jreyes.GetJson("/api/signin")));
        Assert.True(File.Exists(Path.Combine(Data, "roles.json")));
    }

    [Fact]
    public async Task A_role_made_with_permissions_needs_Confirm_its_you_and_keeps_them()
    {
        var unconfirmed = await App.SignedIn(confirmed: false);
        var refused = await unconfirmed.PostAsJsonAsync("/api/roles", new
        {
            name = "Service desk",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "ad.password" },
        });
        var blank = await unconfirmed.PostAsJsonAsync("/api/roles", new { name = "Blank one", color = "#5FD4A0" });
        var admin = await App.SignedIn();
        var made = await admin.PostAsJsonAsync("/api/roles", new
        {
            name = "Service desk",
            about = "First-line support",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "ad.password" },
        });
        var unknown = await admin.PostAsJsonAsync("/api/roles", new
        {
            name = "Odd one",
            color = "#5FD4A0",
            permissions = new[] { "no.such.thing" },
        });
        var roles = (await admin.GetJson("/api/roles")).Items("roles");
        var desk = roles.Single(r => r.Text("name") == "Service desk");

        Assert.False(refused.IsSuccessStatusCode);
        Assert.True(blank.IsSuccessStatusCode); // a role with nothing in it grants nothing

        made.EnsureSuccessStatusCode();
        Assert.Equal(["ad.password", "seats.view"], desk.Items("permissions").Select(p => p.GetString()).Order());
        Assert.Equal("First-line support", desk.Text("about"));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.DoesNotContain(roles, r => r.Text("name") == "Odd one"); // refused permissions leave no half-made role
    }

    [Fact]
    public async Task A_role_allows_what_it_says_and_nothing_else()
    {
        var admin = await App.SignedIn();
        var help = await Make(admin, "Help desk", "seats.view", "activity.view");
        await admin.PostAsJsonAsync("/api/accounts", new { username = "mlopez", password = "user password", roles = new[] { help } }).Ok();
        var mlopez = await SignIn("mlopez", "user password");

        Assert.Equal([help, "user"], Ids(await mlopez.GetJson("/api/signin")));
        Assert.Equal(HttpStatusCode.OK, await mlopez.GetAsync("/api/activity").Status());
        Assert.Equal(HttpStatusCode.OK, await mlopez.GetAsync("/api/clients").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await mlopez.PostAsJsonAsync("/api/update/settings", new { automatic = false }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await mlopez.GetAsync("/api/roles").Status());

        // Taking a permission away counts straight away, without signing in again.
        await admin.PostAsJsonAsync($"/api/roles/{help}", new
        {
            name = "Help desk",
            color = "#5FD4A0",
            permissions = new[] { "seats.view" },
        }).Ok();
        Assert.Equal(HttpStatusCode.Forbidden, await mlopez.GetAsync("/api/activity").Status());
    }

    [Fact]
    public async Task Nobody_changes_or_gives_a_role_in_their_own_tier_or_above_or_gives_what_they_cannot_do()
    {
        var admin = await App.SignedIn();
        var help = await Make(admin, "Help desk", "access.view", "access.roles", "access.members", "seats.view");
        var peer = await Make(admin, "Desk two", "seats.view");
        await admin.PostAsJsonAsync("/api/accounts", new { username = "mlopez", password = "user password", roles = new[] { help } }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "intern", password = "intern password" }).Ok();
        var mlopez = await SignIn("mlopez", "user password");

        var ownRole = await mlopez.PostAsJsonAsync($"/api/roles/{help}", new
        {
            name = "Help desk",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "updates.install" },
        });
        var intoAdmin = await mlopez.PostAsJsonAsync("/api/roles/admin/members", new { kind = "local", name = "mlopez" });
        var samePeer = await mlopez.PostAsJsonAsync($"/api/roles/{peer}/members", new { kind = "local", name = "intern" });
        var lower = await Make(mlopez, "Interns", "seats.view");
        var beyond = await mlopez.PostAsJsonAsync($"/api/roles/{lower}", new
        {
            name = "Interns",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "updates.install" },
        });
        var up = await mlopez.PostAsJsonAsync($"/api/roles/{lower}", new { name = "Interns", color = "#5FD4A0", tier = 1 });
        var gives = await mlopez.PostAsJsonAsync($"/api/roles/{lower}/members", new { kind = "local", name = "intern" });
        var tiers = (await admin.GetJson("/api/roles")).Items("roles").ToDictionary(r => r.Text("id"), r => r.Number("tier"));

        Assert.Equal(HttpStatusCode.BadRequest, ownRole.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, intoAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, samePeer.StatusCode); // a tier 1 role, beside theirs
        Assert.Equal(HttpStatusCode.BadRequest, beyond.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, up.StatusCode);
        Assert.Equal(HttpStatusCode.OK, gives.StatusCode);
        Assert.Equal((0, 1, 1, 2, 2), (tiers["admin"], tiers[help], tiers[peer], tiers[lower], tiers["user"]));
        Assert.Equal(
            HttpStatusCode.OK,
            await admin.PostAsJsonAsync($"/api/roles/{lower}", new { name = "Interns", color = "#5FD4A0", tier = 1 }).Status());
    }

    [Fact]
    public async Task An_assignment_works_only_in_its_OUs_and_stops_on_its_end_date()
    {
        const string lab = "OU=Lab,DC=contoso,DC=com";
        var admin = await App.SignedIn();
        var desk = await Make(admin, "Desk", "ad.view", "ad.password");
        await admin.PostAsJsonAsync("/api/accounts", new { username = "temp", password = "temp password" }).Ok();
        var roles = App.Services.GetRequiredService<Roles>();
        var who = new Who(RabbidLab.Server.SignIn.Local, "temp", null, []);
        var ends = App.Clock.GetUtcNow().UtcDateTime.AddDays(3);

        var past = await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new
        {
            kind = "local",
            name = "temp",
            ends = App.Clock.GetUtcNow().UtcDateTime.AddDays(-1),
        });
        await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new
        {
            kind = "local",
            name = "temp",
            scope = new[] { lab },
            ends,
            reason = "Covering for Sam",
        }).Ok();
        var reach = roles.Reach(who, "ad.password");
        var member = (await admin.GetJson("/api/roles")).Items("roles").First(r => r.Text("id") == desk).GetProperty("members")[0];
        await admin.PostAsJsonAsync($"/api/roles/{desk}/members/edit", new { kind = "local", name = "temp", ends }).Ok(); // everywhere now
        var wider = roles.Reach(who, "ad.password");
        var during = roles.Allowed(who).Contains("ad.password");
        App.Clock.Advance(TimeSpan.FromDays(4));

        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        Assert.Equal([lab], reach);
        Assert.Equal("Covering for Sam", member.Text("reason"));
        Assert.Equal("Lab", member.GetProperty("scope")[0].Text("path"));
        Assert.Null(wider);
        Assert.True(during);
        Assert.DoesNotContain("ad.password", roles.Allowed(who)); // its end came
    }

    [Fact]
    public async Task A_roles_file_from_1_1_541_keeps_each_end_and_the_log_says_it_to_the_minute()
    {
        var admin = await App.SignedIn();
        var desk = await Make(admin, "Desk", "ad.view");
        await admin.PostAsJsonAsync("/api/accounts", new { username = "temp", password = "temp password" }).Ok();
        var ends = App.Clock.GetUtcNow().UtcDateTime.AddHours(1);
        await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new { kind = "local", name = "temp", ends }).Ok();
        var logged = await admin.GetStringAsync("/api/activity");
        App.Dispose();

        // As 1.1.541 wrote an assignment given for an hour.
        var path = Path.Combine(Data, "roles.json");
        File.WriteAllText(
            path,
            File.ReadAllText(path).Replace("\"ends\":", "\"minutes\": 60,\n          \"closed\": null,\n          \"ends\":"));
        File.Delete(path + ".bak");

        using var again = new TestApp(Data);
        var roles = again.Services.GetRequiredService<Roles>();
        var who = new Who(RabbidLab.Server.SignIn.Local, "temp", null, []);
        var during = roles.Allowed(who).Contains("ad.view");
        var page = await again.SignedIn();
        await page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", permissions = new[] { "ad.view" } }).Ok();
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
        const string lab = "OU=Lab,DC=contoso,DC=com";
        var admin = await App.SignedIn();
        var desk = await Make(admin, "Desk", "ad.view", "ad.password");
        await Make(admin, "Other", "seats.view");
        await admin.PostAsJsonAsync("/api/accounts", new { username = "temp", password = "temp password" }).Ok();
        var ends = App.Clock.GetUtcNow().UtcDateTime.AddDays(3);
        await admin.PostAsJsonAsync($"/api/roles/{desk}/members", new
        {
            kind = "local",
            name = "temp",
            scope = new[] { lab },
            ends,
            reason = "Covering for Sam",
        }).Ok();
        var temp = await SignIn("temp", "temp password");

        var mine = (await temp.GetJson("/api/me/roles")).Items("roles");
        var held = mine[0];
        var through = held.GetProperty("through")[0];

        Assert.Equal([desk, "user"], mine.Select(r => r.Text("id"))); // not Other: they do not have it
        Assert.Equal(["ad.password", "ad.view"], held.Items("permissions").Select(p => p.GetString()).Order());
        Assert.Equal(("local", "temp", "Lab"), (through.Text("kind"), through.Text("name"), through.GetProperty("scope")[0].Text("path")));
        Assert.Equal(ends, through.GetProperty("ends").GetDateTime().ToUniversalTime());
        Assert.False(through.TryGetProperty("reason", out _)); // why it was given stays in Roles and people
        Assert.Empty(mine[1].Items("through")); // everyone has User
        Assert.False((await App.Page().GetAsync("/api/me/roles")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Active_Directory_accounts_need_a_role_to_sign_in()
    {
        var setup = App.Page();
        await setup.PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        }).Ok();
        await setup.Confirm("domain pass");
        App.Directory.ListsAnonymously = true;
        await setup.PostAsJsonAsync("/api/roles/user/members/remove", new { kind = "everyone", name = "ad" }).Ok();

        var refused = await App.Page().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" });
        var missing = await setup.PostAsJsonAsync("/api/roles/user/members", new { kind = "group", name = "Nobody Here" });
        await setup.PostAsJsonAsync("/api/roles/user/members", new { kind = "group", name = "Domain Users" }).Ok();
        var jreyes = await SignIn("jreyes", "user pass");
        await setup.PostAsJsonAsync("/api/roles/user/members/remove", new { kind = "group", name = "Domain Users" }).Ok();

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await jreyes.GetAsync("/api/status").Status()); // in no role now: signed out
        Assert.Equal(HttpStatusCode.OK, await setup.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Administrator_always_keeps_someone_and_nobody_removes_their_own_account()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "spare", password = "spare password" }).Ok();

        var emptyAdmins = await admin.PostAsJsonAsync("/api/roles/admin/members/remove", new { kind = "local", name = "admin" });
        var removeSelf = await admin.PostAsync("/api/accounts/admin/remove", null);
        var removeOther = await admin.PostAsync("/api/accounts/spare/remove", null);
        var deleteBuiltIn = await admin.PostAsync("/api/roles/user/delete", null);

        Assert.Equal(HttpStatusCode.BadRequest, emptyAdmins.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, removeSelf.StatusCode);
        Assert.Equal(HttpStatusCode.OK, removeOther.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, deleteBuiltIn.StatusCode);
        Assert.Equal(["admin", "user"], Ids(await admin.GetJson("/api/signin")));
    }

    [Fact]
    public async Task Nobody_resets_or_removes_a_local_account_in_a_role_they_do_not_manage()
    {
        var admin = await App.SignedIn();
        var help = await Make(admin, "Help desk", "access.view", "access.local");
        await admin.PostAsJsonAsync("/api/accounts", new { username = "mlopez", password = "user password", roles = new[] { help } }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "peer", password = "peer password", roles = new[] { help } }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new
        {
            username = "spare",
            password = "spare password",
            roles = new[] { "admin" },
        }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "kiosk", password = "kiosk password" }).Ok();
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
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "kiosk", password = "kiosk password" }).Ok();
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
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await App.Page().PostAsJsonAsync("/api/signin", new { username = "kiosk", password = "kiosk password" }).Status());
    }

    [Fact]
    public async Task A_lost_roles_file_makes_nobody_an_administrator_who_was_not_one()
    {
        var setup = App.Page();
        await setup.PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        }).Ok();
        await setup.Confirm("domain pass");
        App.Services.GetRequiredService<Accounts>().AddAdmin("rescue", "rescue pass");
        await setup.PostAsJsonAsync("/api/accounts", new { username = "kiosk", password = "kiosk password" }).Ok();
        App.Dispose();
        File.Delete(Path.Combine(Data, "roles.json"));
        File.Delete(Path.Combine(Data, "roles.json.bak"));

        using var again = new TestApp(Data);
        async Task<IEnumerable<string?>> RolesOf(string username, string password)
        {
            var page = again.Page();
            await page.PostAsJsonAsync("/api/signin", new { username, password }).Ok();
            return Ids(await page.GetJson("/api/signin"));
        }

        // Everyone in the domain is a user again, and nobody an administrator because of it.
        Assert.Equal(["user"], await RolesOf("acole", "domain pass"));
        Assert.Equal(["user"], await RolesOf("jreyes", "user pass"));
        Assert.Equal(["user"], await RolesOf(@".\kiosk", "kiosk password"));
        Assert.Equal(["admin", "user"], await RolesOf(@".\rescue", "rescue pass")); // made as an administrator, with --add-admin
    }

    [Fact]
    public async Task A_broken_roles_file_is_read_from_its_backup_copy_and_without_one_nobody_becomes_an_administrator()
    {
        var setup = App.Page();
        await setup.PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        }).Ok();
        App.Dispose();
        Assert.True(File.Exists(Path.Combine(Data, "roles.json.bak")));

        File.WriteAllText(Path.Combine(Data, "roles.json"), "{ \"roles\": [ {");

        // The copy from before the last change: acole is still the administrator.
        using (var again = new TestApp(Data))
        {
            var page = again.Page();
            await page.PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" }).Ok();
            Assert.Equal(["admin", "user"], Ids(await page.GetJson("/api/signin")));
        }

        File.WriteAllText(Path.Combine(Data, "roles.json"), "null");
        File.WriteAllText(Path.Combine(Data, "roles.json.bak"), "");
        using (var again = new TestApp(Data))
        {
            var page = again.Page();
            await page.PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" }).Ok();
            Assert.Equal(["user"], Ids(await page.GetJson("/api/signin")));
        }
    }

    [Fact]
    public async Task Roles_from_before_the_split_keep_everything_Change_used_to_allow()
    {
        var admin = await App.SignedIn();
        var old = await Make(admin, "Old desk", "ad.view", "ad.change");
        var viewer = await Make(admin, "Viewer", "ad.view");
        var setup = await Make(admin, "AD setup", "ad.view", "ad.connect");
        var scripts = await Make(admin, "Scripts", "seats.view");
        var remover = await Make(admin, "Remover", "seats.remove");
        App.Dispose();

        // As a version before the split wrote it: no version, and Change alone.
        var path = Path.Combine(Data, "roles.json");

        // Run scripts was a permission then, given by hand.
        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        file["roles"]!.AsArray().First(r => r!["id"]!.GetValue<string>() == scripts)!["permissions"]!.AsArray().Add("seats.scripts.run");
        File.WriteAllText(
            path,
            file.ToJsonString(new JsonSerializerOptions { WriteIndented = true })
                .Replace("\"version\": 14,", "")
                .Replace(",\n      \"seats.installs\"", "")
                .Replace(",\r\n      \"seats.installs\"", ""));
        File.Delete(path + ".bak");

        using var again = new TestApp(Data);
        var page = again.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" }).Ok();
        var all = (await page.GetJson("/api/roles")).Items("roles");
        var roles = all.ToDictionary(r => r.Text("id"), r => r.Items("permissions").Select(p => p.GetString()).ToList());

        // v3 upgrade: Group Policy view for roles that see all of AD, full access for roles that set up the AD account.
        Assert.Equal(["ad.change", "ad.enable", "ad.groups", "ad.password", "ad.view", "gpo.view"], roles[old]);
        Assert.Equal(["ad.view", "gpo.view"], roles[viewer]);
        Assert.Equal(["ad.connect", "ad.view", "gpo.change", "gpo.delete", "gpo.link", "gpo.view"], roles[setup]);

        // v4 upgrade: Install apps for roles that run scripts. v5: Network view for roles that see computers. v7: they saw the computers that wait too, and still do.
        // v14: Run scripts is no longer a permission: the role runs every category instead.
        Assert.Equal(["network.view", "seats.installs", "seats.new", "seats.view"], roles[scripts]);
        Assert.Equal(ScriptAccess.Run, all.Single(r => r.Text("id") == scripts).Number("scriptDefault"));

        // v7: a role that removed computers can reject and decommission them, which each do less.
        Assert.Equal(["seats.decommission", "seats.new", "seats.reject", "seats.remove"], roles[remover]);
        Assert.DoesNotContain("seats.installs", roles[viewer]);
        Assert.DoesNotContain("network.view", roles[viewer]);

        // Once upgraded it stays as it's set: taking one away isn't undone at the next start.
        await page.PostAsJsonAsync($"/api/roles/{old}", new
        {
            name = "Old desk",
            color = "#5FD4A0",
            permissions = new[] { "ad.view", "ad.change" },
        }).Ok();
        Assert.Contains("\"version\": 14", File.ReadAllText(path));

    }

    [Fact]
    public async Task A_role_with_the_panic_mode_permission_loses_it_and_can_still_be_saved()
    {
        var admin = await App.SignedIn();
        var desk = await Make(admin, "Desk", "ad.view");
        App.Dispose();

        // As 1.1.546 wrote it: version 12, and Turn on panic mode, which is gone.
        var path = Path.Combine(Data, "roles.json");
        File.WriteAllText(
            path,
            File.ReadAllText(path).Replace("\"version\": 14,", "\"version\": 12,").Replace("\"ad.view\"", "\"access.panic\", \"ad.view\""));
        File.Delete(path + ".bak");

        using var again = new TestApp(Data);
        var page = again.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" }).Ok();
        var role = (await page.GetJson("/api/roles")).Items("roles").Single(r => r.Text("id") == desk);

        Assert.Equal(["ad.view"], role.Items("permissions").Select(p => p.GetString()));

        await page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", permissions = new[] { "ad.view" } }).Ok();
    }

    [Fact]
    public async Task A_role_s_scope_is_OUs_and_nobody_sets_one_wider_than_their_own()
    {
        const string lab = "OU=Lab,DC=contoso,DC=com";
        var admin = await App.SignedIn();
        var lead = await Make(admin, "Lead", "access.view", "access.roles", "ad.view", "ad.password");
        var desk = await Make(admin, "Desk", "ad.view", "ad.password");

        // below Lead, so Lead can change it
        await admin.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Desk", color = "#5FD4A0", tier = 2 }).Ok();
        object Form(string name, string[] permissions, params string[] scope) => new { name, color = "#5FD4A0", permissions, scope };
        string[] leads = ["access.view", "access.roles", "ad.view", "ad.password"];
        string[] desks = ["ad.view", "ad.password"];
        await admin.PostAsJsonAsync($"/api/roles/{lead}", Form("Lead", leads, lab)).Ok();

        // One inside another is the same as the outer one alone.
        await admin.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks, $"OU=People,{lab}", $"OU=Temps,OU=People,{lab}")).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "lead1", password = "user password", roles = new[] { lead } }).Ok();
        var lead1 = await SignIn("lead1", "user password");

        var notAnOu = await admin.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks, "People"));
        var elsewhere = await lead1.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks, "OU=Other,DC=contoso,DC=com"));
        var everywhere = await lead1.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks));
        var beyond = await lead1.PostAsJsonAsync(
            $"/api/roles/{desk}",
            Form("Desk", ["ad.view", "ad.password", "ad.delete"], $"OU=People,{lab}"));
        var inside = await lead1.PostAsJsonAsync($"/api/roles/{desk}", Form("Desk", desks, lab));
        var shown = (await admin.GetJson("/api/roles")).Items("roles").First(r => r.Text("id") == desk).GetProperty("scope");
        var roles = App.Services.GetRequiredService<Roles>();
        var who = new Who(RabbidLab.Server.SignIn.Local, "lead1", null, []);

        Assert.Equal(HttpStatusCode.BadRequest, notAnOu.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, everywhere.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, beyond.StatusCode);
        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
        Assert.Equal("Lab", shown[0].Text("path"));
        Assert.Equal([lab], roles.Reach(who, "ad.password"));
        Assert.Null(roles.Reach(new Who(RabbidLab.Server.SignIn.Local, "admin", null, []), "ad.password"));

        // A second role without a scope that allows the same thing makes it everywhere.
        var wide = await Make(admin, "Wide", "ad.password");
        await admin.PostAsJsonAsync($"/api/roles/{wide}/members", new { kind = "local", name = "lead1" }).Ok();
        Assert.Null(roles.Reach(who, "ad.password"));
        Assert.Equal([lab], roles.Reach(who, "ad.view"));
    }

    [Fact]
    public async Task Search_finds_groups_people_and_local_accounts()
    {
        var setup = App.Page();
        await setup.PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        }).Ok();
        await setup.Confirm("domain pass");
        App.Directory.ListsAnonymously = true;
        await setup.PostAsJsonAsync("/api/accounts", new { username = "jr-kiosk", password = "kiosk password" }).Ok();

        var found = (await setup.GetJson("/api/roles/search?q=jr")).Items("entries").Select(e => $"{e.Text("kind")}:{e.Text("name")}");

        Assert.Equal(["user:jreyes", "local:jr-kiosk"], found);
    }
}
