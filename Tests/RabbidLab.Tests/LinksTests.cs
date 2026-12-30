using System.Net;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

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

        // A link typed into a group in other capitals joins the group that's there.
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
    public async Task A_link_shows_as_down_only_after_going_unanswered_for_the_time_set()
    {
        using var site = new TinySite(new() { ["/"] = ("text/html", "<html></html>"u8.ToArray()) });
        var admin = await App.SignedIn();
        var up = await admin.PostAsJsonAsync("/api/links", new { url = $"http://127.0.0.1:{site.Port}", name = "Up" }).Id();
        var quiet = await admin.PostAsJsonAsync("/api/links", new { url = "http://127.0.0.1:1", name = "Quiet" }).Id();
        var start = await admin.GetJson("/api/links");

        var first = await admin.GetJson("/api/links/states");
        App.Clock.Advance(TimeSpan.FromSeconds(10));
        var second = await admin.GetJson("/api/links/states");
        App.Clock.Advance(TimeSpan.FromSeconds(20));
        var third = await admin.GetJson("/api/links/states");
        var unknown = await admin.PostAsJsonAsync("/api/links/checks", new { every = 7 });
        var set = await admin.PostAsJsonAsync("/api/links/checks", new { every = 15, downAfter = 0 }).Json();

        static (bool Up, bool Down) State(JsonElement answer, string id) =>
            (answer.GetProperty("states").GetProperty(id).Is("up"), answer.GetProperty("states").GetProperty(id).Is("down"));
        Assert.Equal(60, start.GetProperty("checks").Number("every"));
        Assert.Equal(30, start.GetProperty("checks").Number("downAfter"));
        Assert.Equal((true, false), State(first, up));
        Assert.Equal((false, false), State(first, quiet)); // one check with no answer isn't down yet
        Assert.Equal(10, first.Number("next")); // and it's tried again sooner
        Assert.Equal((false, false), State(second, quiet));
        Assert.Equal((false, true), State(third, quiet)); // 30 seconds with no answer
        Assert.Equal("connection refused", third.GetProperty("states").GetProperty(quiet).Text("why")); // and why
        Assert.Equal((true, false), State(third, up));
        Assert.Equal(60, third.Number("next"));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(15, set.GetProperty("checks").Number("every"));
        Assert.Equal(0, set.GetProperty("checks").Number("downAfter"));
    }

    [Fact]
    public async Task One_missed_check_is_never_down_however_late_the_page_asks_again()
    {
        // A port held from the start, so nothing else takes it. It refuses until a site listens on it.
        using var site = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        site.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint) site.LocalEndPoint!).Port;
        var admin = await App.SignedIn();
        var id = await admin.PostAsJsonAsync("/api/links", new { url = $"http://127.0.0.1:{port}", name = "Slow" }).Id();

        var missed = await admin.GetJson("/api/links/states");
        site.Listen();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await site.AcceptAsync();
                await client.ReceiveAsync(new byte[4096]);
                await client.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                client.Shutdown(SocketShutdown.Send);
            }
        });
        App.Clock.Advance(TimeSpan.FromSeconds(45)); // past the 30 seconds, and before the next check a minute on
        var late = await admin.GetJson("/api/links/states");

        Assert.False(missed.GetProperty("states").GetProperty(id).Is("up"));
        Assert.False(missed.GetProperty("states").GetProperty(id).Is("down"));
        Assert.True(late.GetProperty("states").GetProperty(id).Is("up")); // asked again, not shown red from the clock
        Assert.False(late.GetProperty("states").GetProperty(id).Is("down"));
    }

    [Fact]
    public async Task Links_groups_and_check_times_are_exported_and_imported_beside_what_is_here()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/links", new { url = "https://nas", name = "NAS", group = "Storage", icon = "none" }).Ok();
        await admin.PostAsJsonAsync("/api/links/groups", new { name = "Empty" }).Ok();
        await admin.PostAsJsonAsync("/api/links/checks", new { every = 15, downAfter = 0 }).Ok();
        var file = await admin.GetJson("/api/links/export");

        // Everything is taken away, then the file is brought back in, twice.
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
        Assert.Equal(["Storage", "Empty"], now.Items("groups").Select(g => g.GetString()));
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

        // Charlie is dragged into Lab, ahead of Alpha.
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

        // Port 9 on this computer refuses at once, so a check of it is quick and leaves a state behind.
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
    public async Task The_states_say_when_the_last_check_ran_and_when_the_next_is_due_and_Check_now_waits_5_seconds()
    {
        var links = App.Services.GetRequiredService<Links>();

        // Port 9 on this computer refuses at once, so it is retried sooner than the interval.
        links.Save(null, new LinkForm("Refuses", "http://127.0.0.1:9", null, null, null, null), new LinkSaver("test"));

        var first = await links.States(CancellationToken.None);
        App.Clock.Advance(TimeSpan.FromSeconds(3));
        var tooSoon = await links.CheckNow(CancellationToken.None);
        App.Clock.Advance(TimeSpan.FromSeconds(3));
        var now = await links.CheckNow(CancellationToken.None);

        Assert.NotNull(first.Checked);
        Assert.True(first.Took >= 0);
        Assert.Equal(first.Checked!.Value.AddSeconds(10), first.Due);
        Assert.Equal(first.Checked, tooSoon.Checked);
        Assert.Equal(first.Checked.Value.AddSeconds(6), now.Checked);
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
    public async Task A_test_address_is_read_as_a_test_site_and_its_link_goes_after_30_seconds()
    {
        var links = App.Services.GetRequiredService<Links>();

        var up = await DevTools.Look("https://up-07.rabbidlab.test", CancellationToken.None);
        var down = await DevTools.Look("down-03.rabbidlab.test", CancellationToken.None);
        var (test, _) = links.Save(
            null,
            new LinkForm("Test 07", "https://up-07.rabbidlab.test", null, null, null, null),
            new LinkSaver("test", Testing: true));
        var (gone, _) = links.Save(
            null,
            new LinkForm("Down", "https://down-03.rabbidlab.test", null, null, null, null),
            new LinkSaver("test", Testing: true));
        var (plain, _) = links.Save(
            null,
            new LinkForm("Plain", "https://up-08.rabbidlab.test", null, null, null, null),
            new LinkSaver("test"));
        var states = (await links.States(CancellationToken.None)).States;
        App.Clock.Advance(TimeSpan.FromSeconds(31));
        var left = links.All().Select(l => l.Name).ToList();

        Assert.Equal("Test 07", up.Name);
        Assert.StartsWith("data:image/svg+xml", up.Icon);
        Assert.NotNull(down.Problem);
        Assert.True(states[test!.Id].Up);
        Assert.True(states[gone!.Id].Down);
        Assert.Null(plain!.Expires); // without Developer tools on, it's an ordinary link
        Assert.Equal(["Plain"], left);
    }

    [Fact]
    public async Task Looking_a_site_up_reads_its_name_icon_and_address()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        using var site = new TinySite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8
                        .GetBytes(
                            "<html><head><title>  My   NAS &amp; more </title><meta name=\"description\" content=\"Shares\">"
                                + "<link rel=\"icon\" href=\"/i.png\"></head></html>")),
                ["/i.png"] = ("application/octet-stream", png),
            });

        // The stand-in site is on this computer, which a real lookup doesn't read: unguarded, for the test.
        var look = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var nothing = await SiteReader.Look("http://127.0.0.1:1", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Equal("My NAS & more", look.Name);
        Assert.Equal("Shares", look.Description);
        Assert.Equal("127.0.0.1", look.Address);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), look.Icon);
        Assert.Null(look.Problem);
        Assert.NotNull(nothing.Problem);
        Assert.Equal("127.0.0.1", nothing.Address);
    }

    [Fact]
    public async Task An_icon_the_page_does_not_list_is_found_where_an_iDRAC_keeps_it()
    {
        // Like an iDRAC 8: a front page that sends the browser on by script, an empty icon, and the real one in /images.
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9, 9];
        using var site = new TinySite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8
                        .GetBytes(
                            "<html><head><link rel=\"shortcut icon\" href=\"data:image/x-icon;,\">"
                                + "<script>top.document.location.href = \"/login.html\";</script></head></html>")),
                ["/images/favicon.png"] = ("image/png", png),
            });

        var look = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), look.Icon);
    }

    [Fact]
    public async Task TrueNAS_gets_the_white_tab_icon_its_script_sets_and_the_listed_one_where_that_is_missing()
    {
        // TrueNAS lists only its black phone icon; a script sets the tab icon, black or white.
        byte[] black = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 1, 1, 1];
        byte[] white = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 2, 2, 2, 2];
        var page = Encoding.UTF8
            .GetBytes(
                "<html><head><title id=\"main-page-title\"></title>"
                    + "<link rel=\"apple-touch-icon\" sizes=\"180x180\" href=\"assets/favicons/apple-touch-icon.png\"></head><body>"
                    + "<ix-root></ix-root></body></html>");
        using var site = new TinySite(new()
        {
            ["/"] = ("text/html", page),
            ["/assets/favicons/apple-touch-icon.png"] = ("image/png", black),
            ["/assets/images/truenas_ondark_favicon.png"] = ("image/png", white),
        });
        using var older = new TinySite(new()
        {
            ["/"] = ("text/html", page),
            ["/assets/favicons/apple-touch-icon.png"] = ("image/png", black),
        });

        var look = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var without = await SiteReader.Look($"http://127.0.0.1:{older.Port}", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(white), look.Icon);
        Assert.Equal("/assets/images/truenas_ondark_favicon.png", look.IconFrom);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(black), without.Icon);
    }

    [Fact]
    public async Task A_page_saying_unified_is_not_UniFi_and_a_big_ico_is_cut_down_to_one_picture()
    {
        // A .ico holding a 256 pixel picture too big to keep and a 64 pixel PNG, as Pelican's does: the PNG is kept.
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 7, 7, 7, 7];
        var big = new byte[300 * 1024];
        var ico = new byte[6 + 32 + big.Length + png.Length];
        ico[2] = 1;
        ico[4] = 2;
        void Entry(int at, byte side, int size, int offset)
        {
            ico[at] = side;
            ico[at + 1] = side;
            BitConverter.GetBytes((ushort) 1).CopyTo(ico, at + 4);
            BitConverter.GetBytes((ushort) 32).CopyTo(ico, at + 6);
            BitConverter.GetBytes((uint) size).CopyTo(ico, at + 8);
            BitConverter.GetBytes((uint) offset).CopyTo(ico, at + 12);
        }

        Entry(6, 0, big.Length, 38);
        Entry(22, 64, png.Length, 38 + big.Length);
        png.CopyTo(ico, 38 + big.Length);
        using var site = new TinySite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8
                        .GetBytes(
                            "<html><head><title>Phones</title><meta name=\"description\" content=\"Calls and chat\">"
                                + "<link rel=\"icon\" href=\"/big.ico\"></head><body>Unified communications</body></html>")),
                ["/big.ico"] = ("image/x-icon", ico),
            });

        var look = await SiteReader.Look(
            $"http://127.0.0.1:{site.Port}",
            new LookOptions(Guarded: false, Describe: true),
            CancellationToken.None);

        Assert.Equal("Calls and chat", look.Description);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), look.Icon);
        Assert.Null(KnownSites.Describe("Hulu", "https://www.hulu.com/")); // and an internet site isn't described from its page at all
    }

    [Fact]
    public async Task An_icon_saved_before_origins_were_kept_gives_way_to_the_tab_icon_when_the_site_serves_it()
    {
        // Like Plex: the tab's icon, and a phone icon that's another design, which used to be taken first.
        byte[] tab = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 1, 1, 1];
        byte[] phone = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 2, 2, 2, 2];
        var page = Encoding.UTF8
            .GetBytes(
                "<html><head><title>Plex</title><link rel=\"shortcut icon\" href=\"/tab.png\">"
                    + "<link rel=\"apple-touch-icon-precomposed\" sizes=\"144x144\" href=\"/phone.png\"></head></html>");
        Dictionary<string, (string Type, byte[] Body)> pages = new()
        {
            ["/"] = ("text/html", page),
            ["/b/"] = ("text/html", page),
            ["/tab.png"] = ("image/png", tab),
            ["/phone.png"] = ("image/png", phone),
        };
        using var site = new TinySite(pages);
        static string Png(byte[] bytes) => "data:image/png;base64," + Convert.ToBase64String(bytes);
        var admin = await App.SignedIn();
        async Task<string> Add(object link) => await admin.PostAsJsonAsync("/api/links", link).Id();
        var old = await Add(new { url = $"http://127.0.0.1:{site.Port}/", name = "Plex", description = "Media", icon = Png(phone) });
        var mine = await Add(new
        {
            url = $"http://127.0.0.1:{site.Port}/b/",
            name = "Mine",
            description = "Media",
            icon = Png([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9, 9]),
        });
        var quiet = await Add(new { url = "http://127.0.0.1:1/", name = "Quiet", description = "Media", icon = Png(phone) });

        // As a version that didn't keep where icons came from saved them.
        var links = App.Services.GetRequiredService<Links>();
        foreach (var l in links.All())
        {
            l.IconFrom = null;
        }

        Assert.All(links.All(), l => Assert.Null(l.IconFrom));

        var swapped = await links.Refresh(old, CancellationToken.None, guarded: false);
        var kept = await links.Refresh(mine, CancellationToken.None, guarded: false);
        await links.Refresh(quiet, CancellationToken.None, guarded: false);
        var all = links.All().ToDictionary(l => l.Id);

        Assert.Equal(["icon"], swapped!.Changed);
        Assert.Equal(Png(tab), all[old].Icon);
        Assert.Equal("/tab.png", all[old].IconFrom);
        Assert.Empty(kept!.Changed);
        Assert.Equal("own", all[mine].IconFrom); // someone's own: never swapped, and not checked again
        Assert.Equal("kept", all[quiet].IconFrom); // no answer: left as it is, and not read again for this

        // The site changes its icon: one that came from the site follows it, one of someone's own doesn't.
        byte[] fresh = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 3, 3, 3, 3];
        pages["/tab.png"] = ("image/png", fresh);
        var followed = await links.Refresh(old, CancellationToken.None, guarded: false);
        await links.Refresh(mine, CancellationToken.None, guarded: false);
        all = links.All().ToDictionary(l => l.Id);
        Assert.Equal(["icon"], followed!.Changed);
        Assert.Equal(Png(fresh), all[old].Icon);
        Assert.Equal("own", all[mine].IconFrom);
        Assert.Equal(Png(phone), all[quiet].Icon);
    }

    [Fact]
    public async Task Refresh_fills_in_what_a_link_is_missing_and_keeps_what_was_set_by_hand()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 5, 6, 7, 8];
        var page = Encoding.UTF8
            .GetBytes(
                "<html><head><title>Shelfy</title><meta name=\"description\" content=\"Pantry list\"><link rel=\"icon\" href=\"/i.png\">"
                    + "</head></html>");
        using var site = new TinySite(new()
        {
            ["/"] = ("text/html", page),
            ["/b/"] = ("text/html", page),
            ["/i.png"] = ("application/octet-stream", png),
        });
        var admin = await App.SignedIn();
        async Task<string> Add(object link) => await admin.PostAsJsonAsync("/api/links", link).Id();
        var bare = await Add(new { url = $"http://127.0.0.1:{site.Port}/", name = "Pantry" });
        var mine = await Add(new
        {
            url = $"http://127.0.0.1:{site.Port}/b/",
            name = "My pantry",
            description = "My own words",
            icon = "none",
            address = "pantry.lan",
        });
        var quiet = await Add(new { url = "http://127.0.0.1:1", name = "Quiet" });
        var links = App.Services.GetRequiredService<Links>();

        // The stand-in site is on this computer, which a real lookup doesn't read: unguarded, for the test.
        var filled = await links.Refresh(bare, CancellationToken.None, guarded: false);
        var kept = await links.Refresh(mine, CancellationToken.None, guarded: false);
        var none = await links.Refresh(quiet, CancellationToken.None, guarded: false);
        var again = await links.Refresh(bare, CancellationToken.None, guarded: false);
        var missing = await admin.PostAsync("/api/links/nope/refresh", null);
        var all = links.All().ToDictionary(l => l.Id);

        Assert.Equal(["icon", "description"], filled!.Changed);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), all[bare].Icon);
        Assert.Equal("Pantry list", all[bare].Description);
        Assert.Equal("Pantry", all[bare].Name);
        Assert.Empty(kept!.Changed);
        Assert.Equal("none", all[mine].Icon);
        Assert.Equal("My own words", all[mine].Description);
        Assert.Equal("pantry.lan", all[mine].Address);
        Assert.Empty(none!.Changed);
        Assert.NotNull(none.Problem);
        Assert.Empty(again!.Changed); // nothing left to fill in
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task A_lookup_follows_a_front_page_to_the_real_one_and_leaves_a_broken_icon()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

        // ESXi's front page only sends the browser on to /ui.
        using var sends = new TinySite(new()
        {
            ["/"] = (
                "text/html",
                Encoding.UTF8.GetBytes("<html><head><meta http-equiv=\"refresh\" content=\"0;URL='/ui'\"/></head></html>")),
            ["/ui"] = (
                "text/html",
                Encoding.UTF8.GetBytes("<html><head><title>Host client</title><link rel=\"icon\" href=\"/ui/i.png\"></head></html>")),
            ["/ui/i.png"] = ("image/png", png),
        });

        // vCenter's has a title a script writes and no icon: the page behind its first real link has both.
        using var launcher = new TinySite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8
                        .GetBytes(
                            "<html><head><script>document.write(\"<title>\" + ID_VC_Welcome + \"</title>\");</script></head><body>"
                                + "<a href=\"#top\">Top</a><a href=\"/ui/\">Launch</a></body></html>")),
                ["/ui/"] = (
                    "text/html",
                    Encoding.UTF8.GetBytes("<html><head><title>vSphere Client</title><link rel=\"icon\" href=\"i.png\"></head></html>")),
                ["/ui/i.png"] = ("image/png", png),
            });

        // An icon file that stops after its header can't be drawn.
        using var broken = new TinySite(new()
        {
            ["/"] = (
                "text/html",
                Encoding.UTF8.GetBytes("<html><head><title>iDRAC</title><link rel=\"icon\" href=\"/i.ico\"></head></html>")),
            ["/i.ico"] = ("image/x-icon", [0, 0, 1, 0, 1, 0, 16, 16]),
        });

        var sent = await SiteReader.Look($"http://127.0.0.1:{sends.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var launched = await SiteReader.Look($"http://127.0.0.1:{launcher.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var plain = await SiteReader.Look($"http://127.0.0.1:{broken.Port}", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Equal("Host client", sent.Name);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), sent.Icon);
        Assert.Equal("vSphere Client", launched.Name);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), launched.Icon);
        Assert.Equal("iDRAC", plain.Name);
        Assert.Null(plain.Icon);
    }

    [Fact]
    public async Task A_site_that_sends_readers_to_a_sign_in_page_somewhere_else_keeps_its_own_icon_and_doesn_t_take_that_page_s_name()
    {
        byte[] own = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
        byte[] theirs = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9, 9];

        // The sign-in service, on another address: an error page with its own logo.
        using var signIn = new TinySite(
            new()
            {
                ["/"] = (
                    "text/html",
                    Encoding.UTF8.GetBytes(
                        "<html><head><title>Something went wrong</title><link rel=\"icon\" href=\"/logo.png\"></head></html>")),
                ["/logo.png"] = ("image/png", theirs),
            },
            at: "127.0.0.2");

        // A helpdesk that sends anyone not signed in over there, and still serves its own icon.
        using var helpdesk = new TinySite(new()
        {
            ["/"] = (
                "text/html",
                Encoding.UTF8.GetBytes(
                    $"<html><head><meta http-equiv=\"refresh\" content=\"0;url=http://127.0.0.2:{signIn.Port}/\"></head></html>")),
            ["/favicon.ico"] = ("image/png", own),
        });

        var look = await SiteReader.Look($"http://127.0.0.1:{helpdesk.Port}", new LookOptions(Guarded: false), CancellationToken.None);

        Assert.Null(look.Name);
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(own), look.Icon);
    }

    [Theory]
    [InlineData("helpdesk.contoso.com", "helpdesk.contoso.com", true)]
    [InlineData("helpdesk.contoso.com", "login.microsoftonline.com", false)]
    [InlineData("example.com", "www.example.com", true)]
    [InlineData("nas", "nas.contoso.com", true)]
    [InlineData("nas", "plex.contoso.com", false)]
    [InlineData("shop.example.co.uk", "login.example.co.uk", true)]
    [InlineData("shop.example.co.uk", "login.other.co.uk", false)]
    [InlineData("192.0.2.23", "192.0.2.24", false)]
    [InlineData("192.0.2.23", "truenas.contoso.com", false)]
    public void A_page_that_ends_up_under_another_name_is_the_same_site_only_under_the_same_domain(string from, string to, bool same) =>
        Assert.Equal(same, SiteAddress.IsSameSite(from, to));

    [Fact]
    public void Known_products_are_recognised_by_name_host_name_or_page()
    {
        Assert.Equal("TrueNAS storage", KnownSites.Describe("nas01", "https://truenas.contoso.com"));
        Assert.Equal("Dell iDRAC out-of-band management", KnownSites.Describe("idrac-r730", "https://192.0.2.7"));
        Assert.Equal("UniFi network console", KnownSites.Describe("UniFi OS", "https://192.0.2.1"));

        // Pages whose title a script fills in, as the real ones send them.
        Assert.Equal(
            "VMware ESXi host",
            KnownSites.Describe(
                "r640",
                "https://192.0.2.21/ui/",
                "<html ng-app=\"esxUiApp\"><meta name=\"description\" content=\"ESXi Host Client\">"));
        Assert.Equal(
            "TrueNAS storage",
            KnownSites.Describe(null, "https://192.0.2.23", "<title id=\"main-page-title\"></title><body><ix-root></ix-root></body>"));
        Assert.Equal(
            "VMware vCenter Server",
            KnownSites.Describe(
                null,
                "https://192.0.2.19",
                "<meta name=\"description\" content=\"VMware vSphere is ... VMware ESX Server ...\">"));
        Assert.Null(KnownSites.Describe("Complex", "https://example.lan", "<p>Nothing to see</p>"));
        Assert.True(KnownSites.IsOurs("TrueNAS storage"));
        Assert.False(KnownSites.IsOurs("ZFS storage, SMB shares"));
    }

    [Fact]
    public async Task A_lookup_describes_a_known_product_only_when_asked_to()
    {
        using var site = new TinySite(new()
        {
            ["/"] = (
                "text/html",
                "<html><head><title>Pi-hole - dns01</title><meta name=\"description\" content=\"Network-wide ad blocking\"></head></html>"u8
                    .ToArray()),
        });

        var plain = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(Guarded: false), CancellationToken.None);
        var described = await SiteReader.Look(
            $"http://127.0.0.1:{site.Port}",
            new LookOptions(Guarded: false, Describe: true),
            CancellationToken.None);

        Assert.Equal("Network-wide ad blocking", plain.Description);
        Assert.Equal("Pi-hole DNS filtering", described.Description);
    }

    [Fact]
    public async Task Turning_descriptions_off_removes_the_written_ones_and_on_puts_them_back()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/links", new { url = "https://truenas.lab", name = "truenas" });
        await admin.PostAsJsonAsync("/api/links", new
        {
            url = "https://idrac.lab",
            name = "iDRAC R730",
            description = "Dell iDRAC out-of-band management",
        });
        await admin.PostAsJsonAsync("/api/links", new { url = "http://127.0.0.1:1", name = "Grafana", description = "Mine" });
        static string? About(JsonElement now, string name) =>
            now.Items("links").First(l => l.Text("name") == name).Text("description");

        var off = await admin.PostAsJsonAsync("/api/links/checks", new { describe = false }).Json();
        var on = await admin.PostAsJsonAsync("/api/links/checks", new { describe = true }).Json();

        Assert.False(off.GetProperty("checks").Is("describe"));
        Assert.Null(About(off, "iDRAC R730"));
        Assert.Equal("Mine", About(off, "Grafana"));
        Assert.True(on.GetProperty("checks").Is("describe"));
        Assert.Equal("TrueNAS storage", About(on, "truenas"));
        Assert.Equal("Dell iDRAC out-of-band management", About(on, "iDRAC R730"));
        Assert.Equal("Mine", About(on, "Grafana")); // typed, so it stays although Grafana is a known product
    }

    [Fact]
    public async Task A_lookup_never_reads_a_site_on_this_server_or_a_link_local_address()
    {
        using var site = new TinySite(new()
        {
            ["/"] = ("text/html", "<html><head><title>Something private</title></head></html>"u8.ToArray()),
        });

        var here = await SiteReader.Look($"http://127.0.0.1:{site.Port}", new LookOptions(), CancellationToken.None);
        var byName = await SiteReader.Look($"http://localhost:{site.Port}", new LookOptions(), CancellationToken.None);

        Assert.Contains("on this server", here.Problem);
        Assert.Equal("127.0.0.1", here.Name); // the host as typed, nothing the site says
        Assert.Contains("on this server", byName.Problem);
        Assert.Equal("localhost", byName.Name);

        // Refused: this computer, the link-local ranges (where cloud metadata lives) and "any address".
        Assert.All(
            new[] { "127.0.0.1", "127.8.9.10", "::1", "::ffff:127.0.0.1", "169.254.169.254", "fe80::1", "0.0.0.0", "::" },
            a => Assert.True(SiteAddress.IsRefused(IPAddress.Parse(a)), a));

        // Read: the rest of the LAN, which is what Links is for.
        Assert.All(
            new[] { "192.0.2.10", "198.51.100.7", "fd12:3456::1", "8.8.8.8" },
            a => Assert.False(SiteAddress.IsRefused(IPAddress.Parse(a)), a));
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

    [Fact]
    public async Task A_refresh_says_so_the_first_time_a_site_does_not_answer()
    {
        var links = App.Services.GetRequiredService<Links>();
        var icon = "data:image/png;base64,AAAA";
        var (link, _) = links.Save(null, new LinkForm("Quiet", "http://127.0.0.1:1", null, null, null, icon), new LinkSaver("test"));
        links.All().Single().IconFrom = null; // saved by an old version

        var first = await links.Refresh(link!.Id, CancellationToken.None, guarded: false);

        Assert.Empty(first!.Changed);
        Assert.Contains("did not respond", first.Problem);
        Assert.Equal(icon, first.Link.Icon);
    }

    internal sealed class TinySite : IDisposable
    {
        private readonly TcpListener listener;
        private readonly CancellationTokenSource stop = new();

        public TinySite(Dictionary<string, (string Type, byte[] Body)> pages, string at = "127.0.0.1")
        {
            listener = new TcpListener(IPAddress.Parse(at), 0);
            listener.Start();
            Port = ((IPEndPoint) listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    var stream = client.GetStream();
                    var request = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    var path = (await request.ReadLineAsync())?.Split(' ').ElementAtOrDefault(1) ?? "/";
                    while (!string.IsNullOrEmpty(await request.ReadLineAsync()))
                    {
                        // The headers: not needed.
                    }

                    // A page registered with a query (/webapi/entry.cgi?api=SYNO.DSM.Info) also answers a longer query with the same prefix.
                    var key = pages.ContainsKey(path)
                        ? path
                        : pages.Keys.FirstOrDefault(k => k.Contains('?') && path.StartsWith(k, StringComparison.Ordinal)) ?? path;
                    var (type, body) = pages.TryGetValue(key, out var page) ? page : ("text/plain", "no"u8.ToArray());
                    var head = $"HTTP/1.1 {(pages.ContainsKey(key) ? "200 OK" : "404 Not Found")}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                    await stream.WriteAsync(body);
                }
            });
        }

        public int Port { get; }

        public void Dispose()
        {
            stop.Cancel();
            listener.Stop();
        }
    }
}
