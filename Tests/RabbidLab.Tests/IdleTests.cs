using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Sign out when idle: a session nobody clicks, types or scrolls in ends, however often its page checks in.</summary>
public sealed class IdleTests : AppTests
{
    /// <summary>The page asking by itself, every minute for this long: what an open tab nobody touches does.</summary>
    private async Task Polling(HttpClient page, int minutes)
    {
        foreach (var _ in Enumerable.Range(0, minutes))
        {
            App.Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());
        }
    }

    private async Task<string> Log()
    {
        var admin = App.Page();
        await admin.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" }).Ok();
        return (await admin.GetJson("/api/activity")).GetRawText();
    }

    [Fact]
    public async Task A_session_nobody_uses_ends_after_30_minutes_even_with_its_page_checking_in()
    {
        var page = await App.SignedIn();
        Assert.Equal(30, (await page.GetJson("/api/signin")).Number("idle"));

        // 30 minutes and the minute's slack for the page's report: still signed in.
        await Polling(page, 31);
        App.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());
        Assert.Contains("Signed out after 30 minutes of inactivity", await Log());
    }

    [Fact]
    public async Task Clicking_typing_or_scrolling_keeps_it_signed_in()
    {
        var page = await App.SignedIn();
        foreach (var _ in Enumerable.Range(0, 4))
        {
            await Polling(page, 25);
            var told = await page.PostAsync("/api/sessions/active", null);
            Assert.Equal(HttpStatusCode.OK, told.StatusCode);
            Assert.Equal(30, (await told.Json()).Number("idle"));
        }

        await Polling(page, 25); // 125 minutes in, 25 since the last click

        // Without the page's header, it isn't the page saying so.
        page.DefaultRequestHeaders.Remove("X-Rabbid-Lab");
        Assert.Equal(HttpStatusCode.Forbidden, await page.PostAsync("/api/sessions/active", null).Status());
    }

    [Fact]
    public async Task It_can_be_set_longer_shorter_or_never()
    {
        var admin = await App.SignedIn();
        Assert.Equal(30, (await admin.GetJson("/api/settings/signin")).Number("idle"));
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/settings/signin", new { idle = 7 }).Status());

        // Never: three hours of nothing.
        await admin.PostAsJsonAsync("/api/settings/signin", new { idle = 0 }).Ok();
        await Polling(admin, 180);

        // 15 minutes, counted from the last click.
        await admin.PostAsync("/api/sessions/active", null).Ok();
        await admin.PostAsJsonAsync("/api/settings/signin", new { idle = 15 }).Ok();
        await Polling(admin, 16);
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.Unauthorized, await admin.GetAsync("/api/status").Status());

        var log = await Log();
        Assert.Contains("Disabled Sign out when idle", log);
        Assert.Contains("Set Sign out when idle to 15 minutes", log);
        Assert.Contains("Signed out after 15 minutes of inactivity", log);

        // Only someone who can change roles changes it.
        App.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Ok();
        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/settings/signin").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.PostAsJsonAsync("/api/settings/signin", new { idle = 0 }).Status());
    }

    [Fact]
    public async Task The_page_signing_itself_out_says_why()
    {
        var page = await App.SignedIn();
        await page.PostAsync("/api/signout?idle=true", null).Ok();

        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());
        Assert.Contains("Signed out after 30 minutes of inactivity", await Log());
    }
}
