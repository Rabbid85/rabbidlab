using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Script categories: a role's level for every category and for each one set apart, a script in several categories, and a script with levels of its own.</summary>
public sealed class ScriptCategoriesTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-scripts-" + Guid.NewGuid().ToString("N"));
    private TestApp app;

    public ScriptCategoriesTests()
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

    private async Task<string> Computer(string computer)
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version = "1.1.551" }));
        return j.GetProperty("id").GetString()!;
    }

    /// <summary>A role that sees and works on the workstations, with these script levels. Its id.</summary>
    private static async Task<string> Role(HttpClient admin, string name, int tier, int scriptDefault, Dictionary<string, int> scriptCategories, params string[] permissions)
    {
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name, color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name, color = "#5FD4A0", tier, permissions = permissions.Append("seats.view"),
            levels = new Dictionary<string, int> { ["workstations"] = DeviceGroups.Remove }, scriptDefault, scriptCategories })).EnsureSuccessStatusCode();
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

    private static async Task<Dictionary<string, JsonElement>> Scripts(HttpClient page) =>
        (await page.GetFromJsonAsync<JsonElement>("/api/devices/scripts")).EnumerateArray().ToDictionary(s => s.GetProperty("id").GetString()!);

    private static Task<HttpResponseMessage> Run(HttpClient page, string script, params string[] clients) => page.PostAsJsonAsync("/api/devices/run", new { kind = "script", script, clients });

    private static async Task<JsonElement> RoleOf(HttpClient admin, string id) =>
        (await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);

    [Fact]
    public async Task A_role_runs_and_reads_scripts_by_category_and_a_script_in_two_categories_needs_both()
    {
        var admin = await Admin();
        var pc = await Computer("SHOP-PC");
        var desk = await Role(admin, "Help desk", 2, ScriptAccess.None, new() { ["Checks"] = ScriptAccess.View, ["Fixes"] = ScriptAccess.Run });
        var page = await SignedIn(admin, "desk", desk);

        var listed = await Scripts(page);
        var ranFix = await Run(page, "builtin-flush-dns", pc);
        var ranDomain = await Run(page, "builtin-dc-list", pc);
        var moved = await admin.PostAsJsonAsync("/api/devices/scripts/builtin-restart-service/categories", new { categories = new[] { "Fixes", "Software and settings" } });
        var afterMove = await Scripts(page);
        var ranBoth = await Run(page, "builtin-restart-service", pc);
        var deskMoves = await page.PostAsJsonAsync("/api/devices/scripts/builtin-uptime/categories", new { categories = new[] { "Fixes" } });

        Assert.NotNull(listed["builtin-uptime"].GetProperty("text").GetString()); // Checks: View and run
        Assert.Equal(JsonValueKind.Null, listed["builtin-flush-dns"].GetProperty("text").ValueKind); // Fixes: Run, unseen
        Assert.False(listed.ContainsKey("builtin-dc-list")); // Domain: No access
        Assert.Equal(HttpStatusCode.OK, ranFix.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, ranDomain.StatusCode);
        moved.EnsureSuccessStatusCode();
        Assert.False(afterMove.ContainsKey("builtin-restart-service")); // Software and settings is No access
        Assert.Equal(HttpStatusCode.Forbidden, ranBoth.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deskMoves.StatusCode); // View and run does not move a script
    }

    [Fact]
    public async Task A_category_set_apart_keeps_its_level_when_the_default_changes_and_a_new_category_follows_the_default()
    {
        var admin = await Admin();
        var desk = await Role(admin, "Help desk", 2, ScriptAccess.Run, new() { ["Domain"] = ScriptAccess.None });
        var page = await SignedIn(admin, "desk", desk);

        var before = await Scripts(page);
        (await admin.PostAsJsonAsync("/api/devices/scripts/categories", new { name = "Printers" })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/devices/scripts/builtin-clear-print-queue/categories", new { categories = new[] { "Printers" } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Help desk", color = "#5FD4A0", scriptDefault = ScriptAccess.View })).EnsureSuccessStatusCode();
        var after = await Scripts(page);

        Assert.False(before.ContainsKey("builtin-dc-list"));
        Assert.Equal(ScriptAccess.Run, before["builtin-uptime"].GetProperty("level").GetInt32());
        Assert.False(after.ContainsKey("builtin-dc-list")); // set apart: still No access
        Assert.Equal(ScriptAccess.View, after["builtin-uptime"].GetProperty("level").GetInt32());
        Assert.Equal(ScriptAccess.View, after["builtin-clear-print-queue"].GetProperty("level").GetInt32()); // Printers follows the default
    }

    [Fact]
    public async Task A_script_of_its_own_starts_where_its_categories_put_each_role_and_has_a_level_for_each()
    {
        var admin = await Admin();
        var pc = await Computer("SHOP-PC");
        var desk = await Role(admin, "Help desk", 2, ScriptAccess.None, new() { ["Checks"] = ScriptAccess.View });
        var server = await Role(admin, "Server team", 2, ScriptAccess.Delete, []);
        var page = await SignedIn(admin, "desk", desk);

        (await admin.PostAsJsonAsync("/api/devices/scripts/builtin-domain-report/own", new { own = true })).EnsureSuccessStatusCode();
        var started = ((await RoleOf(admin, desk)).GetProperty("scriptOwn").GetProperty("builtin-domain-report").GetInt32(),
            (await RoleOf(admin, server)).GetProperty("scriptOwn").GetProperty("builtin-domain-report").GetInt32());
        var deskSets = await page.PostAsJsonAsync("/api/devices/scripts/builtin-domain-report/level", new { role = desk, level = ScriptAccess.Run });
        (await admin.PostAsJsonAsync("/api/devices/scripts/builtin-domain-report/level", new { role = desk, level = ScriptAccess.Run })).EnsureSuccessStatusCode();
        var ran = await Run(page, "builtin-domain-report", pc);
        var ranOtherDomain = await Run(page, "builtin-dc-list", pc);
        (await admin.PostAsJsonAsync("/api/devices/scripts/builtin-domain-report/own", new { own = false })).EnsureSuccessStatusCode();
        var back = await Scripts(page);

        Assert.Equal((ScriptAccess.None, ScriptAccess.Delete), started); // what Domain gave each
        Assert.Equal(HttpStatusCode.Forbidden, deskSets.StatusCode); // Help desk does not change roles
        Assert.Equal(HttpStatusCode.OK, ran.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, ranOtherDomain.StatusCode); // the rest of Domain is still No access
        Assert.False(back.ContainsKey("builtin-domain-report")); // back to Domain: No access
        Assert.False((await RoleOf(admin, desk)).GetProperty("scriptOwn").TryGetProperty("builtin-domain-report", out _));
    }

    [Fact]
    public async Task Someone_gives_a_role_script_levels_only_up_to_their_own()
    {
        var admin = await Admin();
        var lead = await Role(admin, "Leads", 1, ScriptAccess.None, new() { ["Checks"] = ScriptAccess.View }, "access.view", "access.roles");
        var desk = await Role(admin, "Help desk", 2, ScriptAccess.None, []);
        var page = await SignedIn(admin, "lead", lead);

        var tooHigh = await page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Help desk", color = "#5FD4A0", scriptCategories = new Dictionary<string, int> { ["Domain"] = ScriptAccess.Run } });
        var everything = await page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Help desk", color = "#5FD4A0", scriptDefault = ScriptAccess.Run });
        var within = await page.PostAsJsonAsync($"/api/roles/{desk}", new { name = "Help desk", color = "#5FD4A0", scriptCategories = new Dictionary<string, int> { ["Checks"] = ScriptAccess.Run } });

        Assert.Contains("only up to your own roles' level for it", await Error(tooHigh));
        Assert.Contains("every category", await Error(everything));
        within.EnsureSuccessStatusCode();
        Assert.Equal(ScriptAccess.Run, (await RoleOf(admin, desk)).GetProperty("scriptCategories").GetProperty("Checks").GetInt32());
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(20), e => e.Action == "role.change" && e.Detail?.Contains("Scripts: Checks from No access to Run.") == true);
    }

    [Fact]
    public async Task Roles_that_ran_or_managed_scripts_before_categories_run_or_manage_every_one()
    {
        var admin = await app.SignedIn();
        var runner = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Runners", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        var writer = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Writers", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{writer}", new { name = "Writers", color = "#5FD4A0", permissions = new[] { "seats.scripts.edit" } })).EnsureSuccessStatusCode();
        app.Dispose();
        // As 1.1.551 wrote it: version 13, and Run scripts given by hand.
        var path = Path.Combine(data, "roles.json");
        var file = JsonNode.Parse(File.ReadAllText(path))!;
        file["version"] = 13;
        file["roles"]!.AsArray().First(r => r!["id"]!.GetValue<string>() == runner)!["permissions"]!.AsArray().Add("seats.scripts.run");
        File.WriteAllText(path, file.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Delete(path + ".bak");

        app = new TestApp(data);
        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" })).EnsureSuccessStatusCode();
        var (run, write) = (await RoleOf(page, runner), await RoleOf(page, writer));

        Assert.Equal(ScriptAccess.Run, run.GetProperty("scriptDefault").GetInt32());
        Assert.DoesNotContain("seats.scripts.run", run.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(ScriptAccess.Delete, write.GetProperty("scriptDefault").GetInt32());
        Assert.Contains("seats.scripts.edit", write.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
    }
}
