using System.Net;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>links and their groups, who sees them and how each person has them</summary>
public sealed class LinksTests : AppTests
{
    [Fact]
    public async Task Links_are_kept_checked_and_only_changed_by_people_allowed_to()
    {
        var admin = await App.SignedIn();
        var made = await admin.PostAsJsonAsync("/api/links", new
        {
            url = "192.0.2.23",
            group = "Storage",
            description = "Pool tank",
        }).Json();
        var bad = await admin.PostAsJsonAsync("/api/links", new { url = "javascript:alert(1)" });
        var badIcon = await admin.PostAsJsonAsync("/api/links", new { url = "https://nas", icon = "https://elsewhere/x.png" });
        await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer", password = "viewer password" }).Ok();
        var viewer = App.Page();
        await viewer.PostAsJsonAsync("/api/signin", new { username = "viewer", password = "viewer password" }).Ok();

        var seen = await viewer.GetJson("/api/links");
        var refused = await viewer.PostAsJsonAsync("/api/links", new { url = "https://router" });
        var id = made.Text("id");
        await admin.PostAsJsonAsync($"/api/links/{id}", new { url = "https://192.0.2.23", name = "TrueNAS" }).Ok();
        var changed = await admin.GetJson("/api/links");
        await admin.PostAsJsonAsync($"/api/links/{id}/delete", new { }).Ok();
        var gone = await admin.GetJson("/api/links");
        var plain = await admin.PostAsJsonAsync("/api/links", new { url = "https://printer", icon = "none" }).Json();

        Assert.Equal("http://192.0.2.23/", made.Text("url"));
        Assert.Equal("192.0.2.23", made.Text("name")); // the host, until it's named
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badIcon.StatusCode);
        Assert.Single(seen.Items("links")); // User can see links to begin with
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("TrueNAS", changed.GetProperty("links")[0].Text("name"));
        Assert.Equal(JsonValueKind.Null, changed.GetProperty("links")[0].GetProperty("group").ValueKind);
        Assert.Empty(gone.Items("links"));
        Assert.Equal("none", plain.Text("icon")); // kept as no icon at all
    }

    [Fact]
    public async Task Groups_are_made_renamed_reordered_and_deleted_and_their_links_follow()
    {
        var admin = await App.SignedIn();
        static string[] Names(JsonElement answer, string list, string? field = null) =>
            [.. answer.Items(list).Select(e => (field is null ? e : e.GetProperty(field)).GetString() ?? "")];
        await admin.PostAsJsonAsync("/api/links", new { url = "https://nas", name = "NAS", group = "Storage" }).Ok();
        await admin.PostAsJsonAsync("/api/links", new { url = "https://router", name = "Router", group = "Network" }).Ok();
        await admin.PostAsJsonAsync("/api/links", new { url = "https://loose", name = "Loose" }).Ok();

        var empty = await admin.PostAsJsonAsync("/api/links/groups", new { name = " Cameras " }).Json();
        var twice = await admin.PostAsJsonAsync("/api/links/groups", new { name = "cameras" });
        var nameless = await admin.PostAsJsonAsync("/api/links/groups", new { name = " " });

        // other capitals, same group
        await admin.PostAsJsonAsync("/api/links", new { url = "https://switch", name = "Switch", group = "network" }).Ok();
        var ordered = await admin.PostAsJsonAsync("/api/links/groups/order", new { names = new[] { "Cameras", "Network" } }).Json();
        var renamed = await admin.PostAsJsonAsync("/api/links/groups/rename", new { name = "network", to = "Core" }).Json();
        var taken = await admin.PostAsJsonAsync("/api/links/groups/rename", new { name = "Core", to = "storage" });
        var deleted = await admin.PostAsJsonAsync("/api/links/groups/delete", new { name = "Storage" }).Json();
        var missing = await admin.PostAsJsonAsync("/api/links/groups/delete", new { name = "Storage" });
        await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer", password = "viewer password" }).Ok();
        var viewer = App.Page();
        await viewer.PostAsJsonAsync("/api/signin", new { username = "viewer", password = "viewer password" }).Ok();
        var refused = await viewer.PostAsJsonAsync("/api/links/groups", new { name = "Mine" });
        var kept = await viewer.GetJson("/api/links");

        Assert.Equal(["Storage", "Network", "Cameras"], Names(empty, "groups")); // made in the order they came
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, nameless.StatusCode);
        Assert.Equal(["Cameras", "Network", "Storage"], Names(ordered, "groups")); // the one left out goes after
        Assert.Equal(["Router", "Switch", "NAS", "Loose"], Names(ordered, "links", "name")); // by group, then name, no group last
        Assert.Equal(["Cameras", "Core", "Storage"], Names(renamed, "groups"));
        Assert.Equal(["Core", "Core", "Storage", ""], Names(renamed, "links", "group"));
        Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
        Assert.Equal(["Cameras", "Core"], Names(deleted, "groups"));
        Assert.Equal(["Router", "Switch", "Loose", "NAS"], Names(deleted, "links", "name")); // the NAS is kept, with no group
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(["Cameras", "Core"], Names(kept, "groups"));
    }

    [Fact]
    public async Task Links_groups_and_check_times_are_exported_and_imported_beside_what_is_here()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/links", new { url = "https://nas", name = "NAS", group = "Storage", icon = "none" }).Ok();
        await admin.PostAsJsonAsync("/api/links/groups", new { name = "Empty" }).Ok();
        await admin.PostAsJsonAsync("/api/links/checks", new { every = 15, downAfter = 0 }).Ok();
        var file = await admin.GetJson("/api/links/export");

        var id = (await admin.GetJson("/api/links")).GetProperty("links")[0].Text("id");
        await admin.PostAsJsonAsync($"/api/links/{id}/delete", new { }).Ok();
        await admin.PostAsJsonAsync("/api/links/groups/delete", new { name = "Storage" }).Ok();
        await admin.PostAsJsonAsync("/api/links/groups/delete", new { name = "Empty" }).Ok();
        await admin.PostAsJsonAsync("/api/links/checks", new { every = 60, downAfter = 30 }).Ok();
        var back = await admin.PostAsJsonAsync("/api/links/import", file).Json();
        var again = await admin.PostAsJsonAsync("/api/links/import", file).Json();
        var other = await admin.PostAsJsonAsync("/api/links/import", new { kind = "something else", links = Array.Empty<object>() });
        var now = again.GetProperty("now");

        Assert.Equal("rabbidlab-links", file.Text("kind"));
        Assert.False(file.GetProperty("links")[0].TryGetProperty("id", out _)); // a link is new wherever it lands
        Assert.Equal(1, back.Number("links"));
        Assert.Equal(2, back.Number("groups"));
        Assert.True(back.Is("checks"));
        Assert.Equal(0, again.Number("links"));
        Assert.Equal(1, again.Number("skipped")); // its address is here already
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
        Assert.Single(now.Items("links"));
        Assert.Equal("NAS", now.GetProperty("links")[0].Text("name"));
        Assert.Equal("Storage", now.GetProperty("links")[0].Text("group"));
        Assert.Equal("none", now.GetProperty("links")[0].Text("icon"));
        Assert.Equal(["Storage", "Empty"], now.Texts("groups"));
        Assert.Equal(15, now.GetProperty("checks").Number("every"));
        Assert.Equal(0, now.GetProperty("checks").Number("downAfter"));
    }

    [Fact]
    public async Task Links_dragged_into_an_order_keep_it_and_the_rest_follow_by_name()
    {
        var admin = await App.SignedIn();
        async Task<string> Add(string name, string? group = null) =>
            await admin.PostAsJsonAsync("/api/links", new { url = $"https://{name.ToLowerInvariant()}", name, group }).Id();
        var alpha = await Add("Alpha", "Lab");
        await Add("Bravo", "Lab");
        var charlie = await Add("Charlie");
        await Add("Delta", "Lab");

        var now = await admin.PostAsJsonAsync("/api/links/arrange", new { group = "Lab", ids = new[] { charlie, alpha } }).Json();
        var links = now.Items("links");

        Assert.Equal(["Charlie", "Alpha", "Bravo", "Delta"], links.Select(l => l.Text("name")));
        Assert.All(links, l => Assert.Equal("Lab", l.Text("group")));
    }

    [Fact]
    public async Task Links_for_a_role_or_for_one_person_are_seen_only_by_them()
    {
        var admin = await App.SignedIn();
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = "Help desk" }).Json();
        var roleId = role.Text("id");
        await admin.PostAsJsonAsync("/api/links", new { url = "https://router", name = "Router" }).Ok();
        var forRole = await admin.PostAsJsonAsync("/api/links", new
        {
            url = "https://tickets",
            name = "Tickets",
            who = "roles",
            roles = new[] { roleId },
        }).Json();
        var mine = await admin.PostAsJsonAsync("/api/links", new { url = "https://home-nas", name = "Home NAS", who = "me" }).Json();
        var noRole = await admin.PostAsJsonAsync("/api/links", new { url = "https://x", who = "roles", roles = Array.Empty<string>() });
        var noSensor = await admin.PostAsJsonAsync("/api/links", new { url = "https://y", who = "me", watch = new { on = true } });
        await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer", password = "viewer password" }).Ok();
        var viewer = App.Page();
        await viewer.PostAsJsonAsync("/api/signin", new { username = "viewer", password = "viewer password" }).Ok();

        var adminSees = await admin.GetJson("/api/links");
        var viewerSees = await viewer.GetJson("/api/links");
        var viewerStates = await viewer.GetJson("/api/links/states");
        var viewerOwn = await viewer.PostAsJsonAsync("/api/links", new { url = "https://mine", who = "me" });
        var viewerDelete = await viewer.PostAsJsonAsync($"/api/links/{mine.Text("id")}/delete", new { });
        var export = await admin.GetJson("/api/links/export");

        string[] Names(JsonElement answer) => [.. answer.Items("links").Select(l => l.Text("name")).Order()];
        Assert.Equal(["Home NAS", "Router", "Tickets"], Names(adminSees)); // an admin manages links, so sees the role's too
        Assert.Equal(["Router"], Names(viewerSees));
        Assert.False(viewerStates.GetProperty("states").TryGetProperty(mine.Text("id"), out _));
        Assert.False(viewerStates.GetProperty("states").TryGetProperty(forRole.Text("id"), out _));
        Assert.Equal(HttpStatusCode.Forbidden, viewerOwn.StatusCode); // User can't add links only they see
        Assert.Equal(HttpStatusCode.NotFound, viewerDelete.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noRole.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noSensor.StatusCode);
        Assert.DoesNotContain(export.Items("links"), l => l.Text("name") == "Home NAS");
        Assert.Contains(export.Items("links"), l => l.Text("name") == "Tickets");
    }

    [Fact]
    public async Task A_hidden_link_is_hidden_for_one_person_and_their_own_is_not_checked_while_hidden()
    {
        var links = App.Services.GetRequiredService<Links>();

        // port 9 refuses at once, so the check is quick and leaves a state behind
        var (own, _) = links.Save(
            null,
            new LinkForm("Home NAS", "http://127.0.0.1:9", null, null, null, null, Who: "me"),
            new LinkSaver("test", Owner: "local:tom"));

        Assert.True(links.Hide("local:tom", own!.Id, true));

        var hiddenForTom = links.HiddenOf("local:tom");
        var hiddenForAnn = links.HiddenOf("local:ann");
        var whileHidden = await links.States(CancellationToken.None);
        links.Hide("local:tom", own.Id, false);
        var shown = await links.States(CancellationToken.None);

        Assert.Equal([own.Id], hiddenForTom);
        Assert.Empty(hiddenForAnn);
        Assert.False(whileHidden.States.ContainsKey(own.Id));
        Assert.True(shown.States.ContainsKey(own.Id));
        Assert.False(links.Hide("local:tom", "gone", true));
    }

    [Fact]
    public async Task Opening_a_link_is_kept_for_that_person_alone_and_forgotten_with_the_link()
    {
        var admin = await App.SignedIn();
        var id = await admin.PostAsJsonAsync("/api/links", new { url = "https://nas", name = "NAS" }).Id();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer", password = "viewer password" }).Ok();
        var viewer = App.Page();
        await viewer.PostAsJsonAsync("/api/signin", new { username = "viewer", password = "viewer password" }).Ok();

        await admin.PostAsJsonAsync($"/api/links/{id}/opened", new { }).Ok();
        var twice = await admin.PostAsJsonAsync($"/api/links/{id}/opened", new { }).Json();
        var adminSees = await admin.GetJson("/api/links");
        var viewerSees = await viewer.GetJson("/api/links");
        var missing = await admin.PostAsJsonAsync("/api/links/nothing/opened", new { });
        await admin.PostAsJsonAsync($"/api/links/{id}/delete", new { }).Ok();
        var afterDelete = await admin.GetJson("/api/links");

        Assert.Equal(2, twice.Number("week"));
        Assert.Equal(2, adminSees.GetProperty("opened").GetProperty(id).Number("week"));
        Assert.False(viewerSees.GetProperty("opened").TryGetProperty(id, out _)); // each person's own
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.False(afterDelete.GetProperty("opened").TryGetProperty(id, out _));
    }

    [Fact]
    public void A_link_is_seen_by_its_owner_by_the_roles_it_is_for_and_by_people_who_manage_links()
    {
        var everyone = new Link { Id = "a" };
        var forHelp = new Link { Id = "b", Roles = ["helpdesk"] };
        var toms = new Link { Id = "c", Owner = "local:tom" };
        var none = new HashSet<string>();
        var help = new HashSet<string> { "helpdesk" };

        Assert.True(Links.Sees(everyone, "local:ann", none, manages: false));
        Assert.False(Links.Sees(forHelp, "local:ann", none, manages: false));
        Assert.True(Links.Sees(forHelp, "local:ann", help, manages: false));
        Assert.True(Links.Sees(forHelp, "local:ann", none, manages: true));
        Assert.True(Links.Sees(toms, "local:tom", none, manages: false));
        Assert.False(Links.Sees(toms, "local:ann", help, manages: true)); // nobody else, not even someone who manages links
    }

    [Fact]
    public async Task Each_person_keeps_their_own_view_and_board_sizes_and_a_deleted_link_leaves_them()
    {
        var admin = await App.SignedIn();
        var nas = await admin.PostAsJsonAsync("/api/links", new { url = "https://nas" }).Id();
        var router = await admin.PostAsJsonAsync("/api/links", new { url = "https://router" }).Id();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer", password = "viewer password" }).Ok();
        var viewer = App.Page();
        await viewer.PostAsJsonAsync("/api/signin", new { username = "viewer", password = "viewer password" }).Ok();
        var start = (await admin.GetJson("/api/links")).GetProperty("layout");
        var revision = (await admin.GetJson("/api/links")).Number("revision");

        await admin.PostAsJsonAsync("/api/links/layout", new { view = "board" }).Ok();
        await admin.PostAsJsonAsync("/api/links/layout", new { id = nas, size = "b" }).Ok();
        await admin.PostAsJsonAsync("/api/links/layout", new { id = router, size = "w" }).Ok();
        var list = await admin.PostAsJsonAsync("/api/links/layout", new { view = "list" });
        await admin.PostAsJsonAsync("/api/links/layout", new { view = "board" }).Ok();
        var noView = await admin.PostAsJsonAsync("/api/links/layout", new { view = "rows" });
        var noSize = await admin.PostAsJsonAsync("/api/links/layout", new { id = nas, size = "huge" });
        var noLink = await admin.PostAsJsonAsync("/api/links/layout", new { id = "nothing", size = "w" });
        await admin.PostAsJsonAsync("/api/links/layout", new { id = router, size = "s" }).Ok();
        var mine = await admin.GetJson("/api/links");
        var theirs = (await viewer.GetJson("/api/links")).GetProperty("layout");
        await admin.PostAsJsonAsync($"/api/links/{nas}/delete", new { }).Ok();
        var after = (await admin.GetJson("/api/links")).GetProperty("layout");

        Assert.Equal("panels", start.Text("view"));
        Assert.Equal("board", mine.GetProperty("layout").Text("view"));
        Assert.Equal("b", mine.GetProperty("layout").GetProperty("sizes").Text(nas!));
        Assert.False(mine.GetProperty("layout").GetProperty("sizes").TryGetProperty(router!, out _)); // small isn't kept
        Assert.Equal(revision, mine.Number("revision")); // a layout is no change to the links
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noView.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noSize.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noLink.StatusCode);
        Assert.Equal("panels", theirs.Text("view")); // only for the one who changed it
        Assert.Empty(after.GetProperty("sizes").EnumerateObject());
    }

    [Fact]
    public void Every_change_to_the_links_moves_the_revision_on_so_open_pages_read_them_again()
    {
        var links = App.Services.GetRequiredService<Links>();
        var seen = new List<int> { links.Revision };
        var (link, _) = links.Save(null, new LinkForm("NAS", "https://nas", null, null, null, null), new LinkSaver("test"));
        seen.Add(links.Revision);
        links.AddGroup("Storage");
        seen.Add(links.Revision);
        links.Arrange("Storage", [link!.Id]);
        seen.Add(links.Revision);
        links.Delete(link.Id);
        seen.Add(links.Revision);

        Assert.Equal(seen.Order(), seen);
        Assert.Equal(seen.Count, seen.Distinct().Count());
    }

    [Fact]
    public void Addresses_get_a_scheme_and_scripts_are_turned_away()
    {
        Assert.Equal("http://truenas.contoso.com:8080/ui", Links.Clean("truenas.contoso.com:8080/ui"));
        Assert.Equal("ssh://192.0.2.18/", Links.Clean("ssh://192.0.2.18"));
        Assert.Null(Links.Clean("javascript:alert(1)"));
        Assert.Null(Links.Clean("data:text/html,hi"));
        Assert.Null(Links.Clean(""));
    }

    [Fact]
    public async Task An_imported_file_adds_what_is_new_and_counts_the_rest()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/links", new { url = "https://here", name = "Here", group = "Network" }).Ok();

        var done = await admin.PostAsJsonAsync("/api/links/import", new
        {
            kind = "rabbidlab-links",
            groups = new[] { "network", "Empty" },
            links = new object[]
            {
                new { url = "https://here" },
                new { url = "https://new", group = "Fresh" },
                new { url = "https://new" },
                new { url = "javascript:alert(1)" },
            },
        }).Json();

        Assert.Equal(1, done.Number("links"));
        Assert.Equal(2, done.Number("groups"));
        Assert.Equal(2, done.Number("skipped"));
        Assert.Equal(1, done.Number("refused"));
        Assert.False(done.Is("checks"));
    }
}
