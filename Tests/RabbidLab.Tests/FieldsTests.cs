using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FieldsTests : AppTests
{
    private async Task<string> Computer(HttpClient admin, string name = "PC-FRONTDESK", string os = "Windows 11 Pro")
    {
        var (id, _) = await App.Join(name, os);
        await admin.Approve(id);
        return id;
    }

    private static async Task<string> Field(
        HttpClient admin,
        string name,
        string kind = "text",
        string on = "all",
        params string[] options) =>
        await admin.PostAsJsonAsync("/api/devices/fields", new { name, kind, on, options }).Id();

    private static Task<HttpResponseMessage> Set(HttpClient page, string computer, string field, string value) =>
        page.PostAsJsonAsync($"/api/clients/{computer}/fields", new { field, value });

    private async Task<HttpClient> With(HttpClient admin, string name, params string[] permissions)
    {
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = $"{name}s",
            color = "#5FD4A0",
            tier = 1,
            permissions,
            levels = TestPeople.WorkstationsOnly,
        }).Ok();
        App.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name }).Ok();
        var page = App.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" }).Ok();
        return page;
    }

    [Fact]
    public async Task A_list_without_choices_is_turned_down_and_leaves_nothing_behind()
    {
        var admin = await App.SignedIn();
        var answer = await admin.PostAsJsonAsync("/api/devices/fields", new
        {
            name = "Location",
            kind = "list",
            on = "all",
            options = new[] { " " },
        });
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);

        var got = await admin.GetJson("/api/devices/fields");
        Assert.Empty(got.Items("fields"));
    }

    [Fact]
    public async Task A_field_is_made_filled_in_on_a_computer_changed_and_cleared()
    {
        var admin = await App.SignedIn();
        var pc = await Computer(admin);
        var tag = await Field(admin, "Asset tag");
        var place = await Field(admin, "Location", "list", "all", "Front office", "Accounting");

        await Set(admin, pc, tag, "  CONTOSO-0142 ").Ok();
        await Set(admin, pc, place, "accounting").Ok();
        var got = await admin.GetJson("/api/devices/fields");
        Assert.Equal(new[] { "Asset tag", "Location" }, got.Items("fields").Select(f => f.Text("name")));
        Assert.Equal("CONTOSO-0142", got.GetProperty("values").GetProperty(pc).Text(tag));

        // kept the way the choice is written
        Assert.Equal("Accounting", got.GetProperty("values").GetProperty(pc).Text(place));

        await Set(admin, pc, tag, "").Ok();
        Assert.False((await admin.GetJson("/api/devices/fields")).GetProperty("values").GetProperty(pc).TryGetProperty(tag, out _));

        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();
        Assert.Contains("Changed Asset tag on PC-FRONTDESK", log);
        Assert.Contains("Empty to CONTOSO-0142", log);

        // the kind can't change, and a name is used once
        await admin.PostAsJsonAsync("/api/devices/fields", new
        {
            id = place,
            name = "Where it stands",
            kind = "text",
            on = "all",
            options = new[] { "Shop floor" },
        }).Ok();
        var changed = (await admin.GetJson("/api/devices/fields")).Items("fields").First(f => f.Text("id") == place);
        Assert.Equal("list", changed.Text("kind"));
        Assert.Equal(new[] { "Shop floor" }, changed.Texts("options"));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/devices/fields", new { name = "asset TAG", kind = "text", on = "all" }).Status());

        await admin.PostAsync($"/api/devices/fields/{place}/delete", null).Ok();
        Assert.DoesNotContain("Accounting", (await admin.GetJson("/api/devices/fields")).GetRawText());
    }

    [Theory]
    [InlineData("number", "87.5", "87.5")]
    [InlineData("number", "about 80", null)]
    [InlineData("date", "2027-03-14", "2027-03-14")]
    [InlineData("date", "3/14/2027", null)]
    [InlineData("yesno", "Yes", "yes")]
    [InlineData("yesno", "maybe", null)]
    [InlineData("link", "https://support.example/warranty", "https://support.example/warranty")]
    [InlineData("link", "file:///c:/windows", null)]
    [InlineData("list", "Loft", null)]
    [InlineData("text", "two\nlines", null)]
    [InlineData("text", "", "")]
    public void A_value_is_kept_as_its_kind_takes_it(string kind, string typed, string? kept) =>
        Assert.Equal(kept, Fields.Read(new Field { Name = "It", Kind = kind, Options = ["Front office"] }, typed).Value);

    [Fact]
    public async Task A_secret_field_is_never_listed_and_is_shown_only_to_roles_that_may_each_time_logged()
    {
        var admin = await App.SignedIn();
        var pc = await Computer(admin);
        var bios = await Field(admin, "BIOS password", "secret");
        await Set(admin, pc, bios, "Harbor-Slate-88").Ok();

        // the list, the log and the file never have the value
        var listed = await admin.GetJson("/api/devices/fields");
        Assert.Equal(JsonValueKind.True, listed.GetProperty("values").GetProperty(pc).GetProperty(bios).ValueKind);
        Assert.DoesNotContain("Harbor-Slate-88", listed.GetRawText());
        Assert.DoesNotContain("Harbor-Slate-88", await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync());
        Assert.DoesNotContain("Harbor-Slate-88", File.ReadAllText(Path.Combine(Data, "fields.json")));

        // filling in a secret isn't seeing it
        var desk = await With(admin, "desk", "seats.view", "seats.fields");
        Assert.Equal(HttpStatusCode.Forbidden, await desk.PostAsync($"/api/clients/{pc}/fields/{bios}/show", null).Status());

        await Set(desk, pc, bios, "Maple-Drift-31").Ok();

        var keeper = await With(admin, "keeper", "seats.view", "seats.fields.secret");
        var shown = await keeper.PostAsync($"/api/clients/{pc}/fields/{bios}/show", null);
        Assert.Equal("Maple-Drift-31", (await shown.Json()).Text("value"));

        // seeing isn't changing
        Assert.Equal(HttpStatusCode.Forbidden, await Set(keeper, pc, bios, "x").Status());

        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();
        Assert.Contains("Viewed BIOS password on PC-FRONTDESK", log);
        Assert.DoesNotContain("Maple-Drift-31", log);

        var tag = await Field(admin, "Asset tag");
        await Set(admin, pc, tag, "CONTOSO-0142").Ok();
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync($"/api/clients/{pc}/fields/{tag}/show", null).Status());
    }

    [Fact]
    public async Task Fields_follow_what_a_computer_is_and_who_may_change_them()
    {
        var admin = await App.SignedIn();
        var pc = await Computer(admin);
        var server = await Computer(admin, "FS01", "Windows Server 2022 Standard");
        var rack = await Field(admin, "Rack position", "text", "servers");
        var tag = await Field(admin, "Asset tag");

        await Set(admin, server, rack, "Rack 1, U14").Ok();
        Assert.Equal(HttpStatusCode.BadRequest, await Set(admin, pc, rack, "Rack 1, U15").Status());

        var (waiting, _) = await App.Join("LT-NEW07");
        Assert.Equal(HttpStatusCode.NotFound, await Set(admin, waiting, tag, "x").Status());

        var viewer = await With(admin, "viewer", "seats.view");
        Assert.Equal("Rack 1, U14", (await viewer.GetJson("/api/devices/fields")).GetProperty("values").GetProperty(server).Text(rack));
        Assert.Equal(HttpStatusCode.Forbidden, await Set(viewer, pc, tag, "CONTOSO-1").Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await viewer.PostAsJsonAsync("/api/devices/fields", new { name = "Owner", kind = "text", on = "all" }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsync($"/api/devices/fields/{tag}/delete", null).Status());

        var desk = await With(admin, "desk", "seats.view", "seats.fields");
        await Set(desk, pc, tag, "CONTOSO-0142").Ok();
        Assert.Equal(HttpStatusCode.Forbidden, await Set(desk, server, tag, "CONTOSO-0077").Status());

        await admin.PostAsync($"/api/clients/{pc}/remove", null).Ok();
        Assert.False((await admin.GetJson("/api/devices/fields")).GetProperty("values").TryGetProperty(pc, out _));
    }
}
