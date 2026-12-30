using System.Net;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class PreviewTests : AppTests
{
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        var said = await response.Content.ReadAsStringAsync();
        return said.Length == 0 ? default : JsonSerializer.Deserialize<JsonElement>(said);
    }

    private static Task<JsonElement> Read(HttpClient who, string path) => who.GetJson(path);

    private static void As(HttpClient admin, string? whom)
    {
        admin.DefaultRequestHeaders.Remove(Previews.Header);
        if (whom is not null)
        {
            admin.DefaultRequestHeaders.Add(Previews.Header, Uri.EscapeDataString(whom));
        }
    }

    // Someone with a role of their own: their page, and the role's id.
    private async Task<(HttpClient Page, string Role)> With(HttpClient admin, string name, object role)
    {
        var id = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }))).Text("id");
        await Json(await admin.PostAsJsonAsync($"/api/roles/{id}", role));
        await Json(await admin.PostAsJsonAsync("/api/accounts", new { username = name, password = "user password", roles = new[] { id } }));
        return (await App.SignedIn(name, "user password"), id);
    }

    private static string Can(JsonElement signin) => string.Join(" ", signin.GetProperty("user").Items("can").Select(x => x.GetString()));

    [Fact]
    public async Task A_preview_answers_every_page_as_it_answers_the_person()
    {
        var admin = await App.Admin();
        foreach (var (computer, os) in new[] { ("FS01", "Windows Server 2022 Standard"), ("ACCT-01", "Windows 11 Pro") })
        {
            await Json(await App.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.597" }));
        }

        // Workstations only: a server is not theirs to know of.
        var (desk, role) = await With(admin, "desk", new
        {
            name = "desks",
            color = "#5FD4A0",
            permissions = new[] { "overview.view", "seats.view" },
            levels = new Dictionary<string, int> { ["workstations"] = 1, ["servers"] = 0 },
            newGroups = 0,
        });
        string[] pages =
        [
            "/api/clients",
            "/api/roles",
            "/api/activity/find",
            "/api/links",
            "/api/ad/domain",
            "/api/sessions",
            "/api/dashboard/servers",
            "/api/jobs",
            "/api/settings/signin/locks",
            "/api/groups",
            "/api/me/roles",
        ];
        async Task<List<(string, HttpStatusCode)>> Answers(HttpClient who)
        {
            List<(string, HttpStatusCode)> all = [];
            foreach (var page in pages)
            {
                all.Add((page, await who.GetAsync(page).Status()));
            }

            return all;
        }

        var own = await Answers(desk);
        Assert.Contains(own, a => a.Item2 == HttpStatusCode.Forbidden);

        foreach (var whom in new[] { "person:local:desk", $"role:{role}" })
        {
            As(admin, whom);
            Assert.Equal(own, await Answers(admin));
            Assert.Equal(Can(await Read(desk, "/api/signin")), Can(await Read(admin, "/api/signin")));

            var computers = (await Read(admin, "/api/clients")).EnumerateArray().Select(c => c.Text("computer"));
            Assert.Equal(["ACCT-01"], computers);
            Assert.Equal(HttpStatusCode.Forbidden, await admin.PostAsJsonAsync("/api/clients/settings", new { approve = true }).Status());
        }

        var said = (await Read(admin, "/api/signin")).GetProperty("user");
        Assert.Equal(("admin", "desks", false), (said.Text("username"), said.GetProperty("preview").Text("name"), said.Is("previews")));

        // Without the header it is the administrator again.
        As(admin, null);
        Assert.Equal(2, (await Read(admin, "/api/clients")).GetArrayLength());
        Assert.Equal(JsonValueKind.Null, (await Read(admin, "/api/signin")).GetProperty("user").GetProperty("preview").ValueKind);
    }

    [Fact]
    public async Task Only_an_administrator_previews_and_only_someone_who_is_there()
    {
        var admin = await App.Admin();
        var (desk, role) = await With(admin, "desk", new { name = "desks", color = "#5FD4A0", permissions = new[] { "access.view" } });
        Assert.Equal(HttpStatusCode.Forbidden, await desk.GetAsync("/api/preview").Status());

        As(desk, "role:admin");
        var asked = await desk.GetAsync("/api/signin");
        Assert.Equal((HttpStatusCode.Conflict, "ended"), (asked.StatusCode, asked.Headers.GetValues(Previews.Header).Single()));

        foreach (var nobody in new[] { "role:gone", "person:local:nobody", "person:ad:desk", "desk" })
        {
            As(admin, nobody);
            Assert.Equal(HttpStatusCode.Conflict, await admin.GetAsync("/api/roles").Status());
        }

        As(admin, $"role:{role}");
        var list = await Read(admin, "/api/preview"); // still answered, to go from one to another
        var person = Assert.Single(list.Items("people"));
        Assert.Equal(("desk", "desk"), (person.Text("name"), person.Text("username")));
        Assert.Contains($"role:{role}", person.Items("roles").Select(r => r.GetString()));
        Assert.Contains($"role:{role}", list.GetProperty("roles").ToString());
    }

    [Fact]
    public async Task What_is_personal_is_neither_shown_nor_changed()
    {
        var admin = await App.Admin();
        var (desk, _) = await With(admin, "desk", new
        {
            name = "desks",
            color = "#5FD4A0",
            permissions = new[] { "links.view", "links.own" },
        });
        await Json(await desk.PostAsJsonAsync("/api/me/dashboard/note", new { text = "My own business" }));
        await Json(await desk.PostAsJsonAsync("/api/links", new
        {
            name = "Private place",
            url = "https://private.contoso.com",
            who = "me",
        }));
        Assert.Contains("Private place", (await Read(desk, "/api/links")).ToString());

        As(admin, "person:local:desk");
        Assert.Equal(JsonValueKind.Null, (await Read(admin, "/api/me/dashboard")).GetProperty("note").ValueKind);
        Assert.DoesNotContain("Private place", (await Read(admin, "/api/links")).ToString());

        foreach (var (path, form) in new (string, object)[] { ("/api/me/dashboard/note", new { text = "x" }), ("/api/me/dashboard/shown", new { id = "me" }), ("/api/me/keys", new { keys = new { } }), ("/api/me/password", new { current = "a", password = "b" }),
            ("/api/mfa/off", new { code = "1" }), ("/api/links/layout", new { }), ("/api/links", new { name = "Theirs", url = "https://x.contoso.com", who = "me" }) })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await admin.PostAsJsonAsync(path, form).Status());
        }

        Assert.Equal("My own business", (await Read(desk, "/api/me/dashboard")).Text("note"));
    }

    [Fact]
    public async Task An_administrator_makes_the_dashboard_of_a_role_and_changes_a_persons()
    {
        var admin = await App.Admin();
        var (desk, role) = await With(admin, "desk", new { name = "desks", color = "#5FD4A0", permissions = new[] { "links.view" } });
        As(admin, $"role:{role}");
        await Json(await admin.PostAsJsonAsync("/api/me/dashboard", new { mid = new[] { "links" }, right = new[] { "note" } }));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/me/dashboard", new { id = "new", name = "Second", mid = new[] { "links" } }).Status());

        // Whoever has the role opens on it, and can't change it.
        var theirs = await Read(desk, "/api/me/dashboard");
        var board = theirs.Items("boards").Single(b => b.Text("id") == $"role:{role}");
        Assert.Equal(($"role:{role}", "desks", false), (theirs.Text("shown"), board.Text("name"), board.Is("edit")));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await desk.PostAsJsonAsync("/api/me/dashboard", new { id = $"role:{role}", name = "desks", mid = new[] { "note" } }).Status());

        // A person's own, once an administrator arranged it, is what they open on.
        As(admin, "person:local:desk");
        await Json(await admin.PostAsJsonAsync("/api/me/dashboard", new { mid = new[] { "note" } }));
        theirs = await Read(desk, "/api/me/dashboard");
        Assert.Equal(
            ("me", "[\"note\"]"),
            (theirs.Text("shown"), theirs.GetProperty("boards")[0].GetProperty("layout").GetProperty("mid").ToString()));

        As(admin, null);
        Assert.Equal(JsonValueKind.Null, (await Read(admin, "/api/me/dashboard")).GetProperty("boards")[0].GetProperty("layout").ValueKind);

        var log = (await Read(admin, "/api/activity/find?count=20")).ToString();
        Assert.Contains("Changed the dashboard of the role desks", log);
        Assert.Contains("Changed a dashboard of desk", log);

        // Put back to how it started.
        As(admin, $"role:{role}");
        await Json(await admin.PostAsJsonAsync("/api/me/dashboard", new { }));
        Assert.DoesNotContain($"role:{role}", (await Read(desk, "/api/me/dashboard")).ToString());
    }

    [Fact]
    public async Task Copying_from_a_preview_changes_only_the_administrators_own_and_can_be_put_back()
    {
        var admin = await App.Admin();
        var (desk, role) = await With(admin, "desk", new { name = "desks", color = "#5FD4A0", permissions = new[] { "links.view" } });
        await Json(await admin.PostAsJsonAsync("/api/me/dashboard", new { mid = new[] { "pcs" } }));
        As(admin, "person:local:desk");
        var had = await Json(await admin.PostAsJsonAsync("/api/me/dashboard/copy", new
        {
            left = new[] { "news" },
            mid = new[] { "links" },
            right = Array.Empty<string>(),
        }));
        Assert.Equal(JsonValueKind.Null, (await Read(desk, "/api/me/dashboard")).GetProperty("boards")[0].GetProperty("layout").ValueKind);

        As(admin, null);
        string Mid(JsonElement all) => all.GetProperty("boards")[0].GetProperty("layout").GetProperty("mid").ToString();
        Assert.Equal("[\"links\"]", Mid(await Read(admin, "/api/me/dashboard")));

        await Json(await admin.PostAsJsonAsync("/api/me/dashboard/copy", had));
        Assert.Equal("[\"pcs\"]", Mid(await Read(admin, "/api/me/dashboard")));
    }
}
