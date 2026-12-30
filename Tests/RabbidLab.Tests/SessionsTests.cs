using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class SessionsTests : AppTests
{
    [Fact]
    public async Task An_admin_sees_every_session_and_can_sign_one_out()
    {
        var mine = await App.SignedIn();
        var other = App.Page();
        await other.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" }).Ok();

        var list = await mine.GetJson("/api/sessions");
        var theirs = list.EnumerateArray().Single(s => !s.Is("current")).Text("id");
        var ended = await mine.PostAsync($"/api/sessions/{theirs}/signout", null);

        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await other.GetAsync("/api/status").Status());
        Assert.Equal(HttpStatusCode.OK, await mine.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task A_user_sees_only_their_own_sessions_and_cannot_change_Rabbid_Lab()
    {
        var admin = await App.SignedIn();
        App.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Ok();

        var me = await user.GetJson("/api/signin");
        var sessions = await user.GetJson("/api/sessions");
        var adminSession = (await admin.GetJson("/api/sessions")).EnumerateArray().First(s => s.Text("username") == "admin").Text("id");

        Assert.Equal(["user"], me.GetProperty("user").Items("roles").Select(r => r.Text("id")));
        Assert.Equal("mlopez", Assert.Single(sessions.EnumerateArray()).Text("username"));
        Assert.Equal(HttpStatusCode.Forbidden, await user.PostAsync("/api/update/install", null).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.PostAsJsonAsync("/api/update/settings", new { automatic = false }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/activity").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.PostAsync($"/api/sessions/{adminSession}/signout", null).Status());
        Assert.Equal(HttpStatusCode.OK, await user.GetAsync("/api/status").Status());
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/activity").Status());
    }

    [Fact]
    public async Task Whoever_sets_up_Active_Directory_is_the_administrator_and_everyone_else_a_user()
    {
        var setup = App.Page();
        await setup.PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        }).Ok();
        var jreyes = App.Page();
        await jreyes.PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" }).Ok();

        static IEnumerable<string?> Ids(JsonElement me) => me.GetProperty("user").Items("roles").Select(r => r.Text("id"));
        Assert.Equal(["admin", "user"], Ids(await setup.GetJson("/api/signin")));
        Assert.Equal(["user"], Ids(await jreyes.GetJson("/api/signin")));
        Assert.Equal(HttpStatusCode.Forbidden, await jreyes.GetAsync("/api/activity").Status());
    }

    [Fact]
    public async Task Restarting_signs_nobody_out()
    {
        var setup = await App.Page().PostAsJsonAsync("/api/setup/local", new { username = "admin", password = "correct horse" });
        var cookie = setup.Headers.GetValues("Set-Cookie").First().Split(';')[0];
        App.Dispose();

        using var again = new TestApp(Data);
        var page = again.CreateClient();
        page.DefaultRequestHeaders.Add("Cookie", cookie);

        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task People_get_in_and_out_while_the_file_cannot_be_written()
    {
        await App.SignedIn();
        using var held = File.Open(Path.Combine(Data, "sessions.json"), FileMode.Open, FileAccess.Read, FileShare.Read);

        var page = App.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" }).Ok();
        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());

        await page.PostAsync("/api/signout", null).Ok();
        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Nothing_is_kept_of_a_session_that_ran_out()
    {
        var page = await App.SignedIn();
        var sessions = App.Services.GetRequiredService<Sessions>();
        var id = sessions.All().Single().Id;
        await page.PostAsJsonAsync("/api/sessions/tab", new { id = "one", gone = true }).Ok();
        App.Clock.Advance(TimeSpan.FromMinutes(10));

        Assert.Empty(sessions.All());
        Assert.False(sessions.IsClosed(id));
    }

    [Theory]
    [InlineData(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 Safari/537.36 Edg/142.0.0.0",
        "Edge on Windows")]
    [InlineData(
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1",
        "Safari on iOS")]
    [InlineData(
        "Mozilla/5.0 (Linux; Android 15) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 Mobile Safari/537.36",
        "Chrome on Android")]
    [InlineData("", "Unknown")]
    public void Sessions_say_the_browser_in_a_few_words(string agent, string device) => Assert.Equal(device, BrowserName.From(agent));
}
