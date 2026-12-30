using System.Net;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class NotesTests : AppTests
{
    private static async Task<List<JsonElement>> Read(HttpClient page, string on) =>
        [.. (await page.GetJson($"/api/notes?on={Uri.EscapeDataString(on)}")).EnumerateArray()];

    [Fact]
    public void Only_the_editors_own_formatting_is_kept()
    {
        Assert.Null(Notes.BadText("<b>Swapped</b> the <i>drive</i><br><ul><li>one</li></ul>"));
        Assert.Null(Notes.BadText("""See <a href="https://example.com/a?b=1&amp;c=2">the ticket</a> &lt;now&gt;"""));
        Assert.Null(Notes.BadText("""<a href="mailto:help@example.com">mail</a>"""));
        Assert.NotNull(Notes.BadText("<script>alert(1)</script>"));
        Assert.NotNull(Notes.BadText("""<b onclick="x()">hi</b>"""));
        Assert.NotNull(Notes.BadText("""<a href="javascript:alert(1)">x</a>"""));
        Assert.NotNull(Notes.BadText("""<img src=x onerror=alert(1)>"""));
        Assert.NotNull(Notes.BadText("a < b"));
        Assert.NotNull(Notes.BadText("<br>&nbsp;<div></div>"));
        Assert.NotNull(Notes.BadText(new string('a', Notes.MaxText + 1)));
        Assert.False(Notes.Fits("links:abc"));
        Assert.False(Notes.Fits("seat:../x"));
        Assert.True(Notes.Fits("gpo:{31B2F340-016D-11D2-945F-00C04FB984F9}"));
        Assert.True(Notes.Fits("ad:S-1-5-21-1004336348-1177238915-682003330-1105"));
    }

    [Fact]
    public async Task People_who_see_a_thing_add_notes_and_change_only_their_own()
    {
        var admin = await App.SignedIn();
        var on = "seat:abc123";
        var added = await admin.PostAsJsonAsync("/api/notes", new { on, text = "Replaced the <b>SSD</b>.", name = "FRONT-DESK" });
        Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync());

        var id = await added.Id();

        var viewer = await admin.AddPersonWith("mlopez", "seats.view");

        // The page reads without the X-Rabbid-Lab header (R.get sends it only with changes).
        viewer.DefaultRequestHeaders.Remove(Access.Header);
        var notes = await Read(viewer, on);
        Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsJsonAsync("/api/notes", new { on, text = "No header." }).Status());

        viewer.DefaultRequestHeaders.Add(Access.Header, "1");
        Assert.Single(notes);
        Assert.Equal("Replaced the <b>SSD</b>.", notes[0].Text("text"));
        Assert.False(notes[0].Is("mine"));
        Assert.False(notes[0].Is("canDelete"));

        // They add their own, but can't change or delete the admin's.
        Assert.True((await viewer.PostAsJsonAsync("/api/notes", new { on, text = "Called the user." })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsJsonAsync($"/api/notes/{id}", new { text = "Changed." }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsJsonAsync($"/api/notes/{id}/delete", new { }).Status());

        var theirs = (await Read(viewer, on)).Single(n => n.Is("mine")).Text("id");
        Assert.True(
            (await viewer.PostAsJsonAsync($"/api/notes/{theirs}", new { text = "Called the user <i>twice</i>." })).IsSuccessStatusCode);

        // Bad formatting is refused.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await viewer.PostAsJsonAsync("/api/notes", new { on, text = "<img src=x onerror=alert(1)>" }).Status());

        // Whoever may act on computers deletes anyone's, and it's in the activity log.
        Assert.True((await admin.PostAsJsonAsync($"/api/notes/{theirs}/delete", new { name = "FRONT-DESK" })).IsSuccessStatusCode);
        Assert.Single(await Read(admin, on));

        var log = await admin.GetStringAsync("/api/activity");
        Assert.Contains("Added a note on FRONT-DESK", log);
        Assert.Contains("Deleted mlopez's note on FRONT-DESK", log);
    }

    [Fact]
    public async Task Notes_on_something_need_the_permission_that_shows_it()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/notes", new
        {
            on = "gpo:{31B2F340-016D-11D2-945F-00C04FB984F9}",
            text = "Default Domain Policy: don't touch.",
        }).Ok();
        var devicesOnly = await admin.AddPersonWith("jreyes", "seats.view");
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await devicesOnly.GetAsync("/api/notes?on=gpo:{31B2F340-016D-11D2-945F-00C04FB984F9}").Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await devicesOnly.PostAsJsonAsync("/api/notes", new { on = "ad:S-1-5-21-1-2-3-1105", text = "Hi" }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await devicesOnly.GetAsync("/api/notes?on=links:1").Status());
    }
}
