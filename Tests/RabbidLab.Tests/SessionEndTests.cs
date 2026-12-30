using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>when a session is over</summary>
public sealed class SessionEndTests : AppTests
{
    [Fact]
    public async Task Without_keep_me_signed_in_the_session_ends_minutes_after_the_page_stops_checking_in()
    {
        var page = await App.SignedIn();

        // an open console checks in at least once a minute
        foreach (var _ in Enumerable.Range(0, 10))
        {
            App.Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());
        }

        // closed, or the browser only kept the cookie
        App.Clock.Advance(TimeSpan.FromMinutes(6));

        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Asking_to_be_kept_signed_in_is_ignored_and_the_session_ends_with_the_browser()
    {
        await App.SignedIn();
        App.Services.GetRequiredService<SettingsStore>().Change(s => s.IdleMinutes = 0); // Sign out when idle off
        var page = App.Page();
        var signedIn = await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse", remember = true });
        signedIn.EnsureSuccessStatusCode();

        // no expiry date, so the cookie goes with the browser
        Assert.DoesNotContain(signedIn.Headers.GetValues("Set-Cookie"), c => c.Contains("expires=", StringComparison.OrdinalIgnoreCase));

        App.Clock.Advance(TimeSpan.FromMinutes(6)); // no page open
        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Closing_the_last_console_tab_ends_the_session_and_a_reload_or_another_tab_keeps_it()
    {
        var admin = await App.SignedIn();
        App.Services.GetRequiredService<SettingsStore>().Change(s => s.IdleMinutes = 0);
        async Task Tab(string id, bool gone) =>
            (await admin.PostAsJsonAsync("/api/sessions/tab", new { id, gone })).EnsureSuccessStatusCode();
        await Tab("a1", false);

        // a reload, the page goes and says it's open again a moment later
        await Tab("a1", true);
        App.Clock.Advance(TimeSpan.FromSeconds(1));
        await Tab("a2", false);
        App.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/status").Status());

        // one of two tabs closes
        await Tab("b1", false);
        await Tab("a2", true);
        App.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/status").Status());

        // the last one closes
        await Tab("b1", true);
        App.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(HttpStatusCode.Unauthorized, await admin.GetAsync("/api/status").Status());
        Assert.DoesNotContain(
            App.Services.GetRequiredService<Sessions>().All(),
            s => s.Username == "admin" && s.LastSeen > App.Clock.GetUtcNow().AddSeconds(-30));
    }

    [Fact]
    public async Task A_domain_account_that_is_disabled_reset_or_out_of_every_role_is_signed_out_within_minutes()
    {
        App.Services.GetRequiredService<SettingsStore>().Change(s => s.IdleMinutes = 0);
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });
        var admin = App.Page();
        await admin.PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" }).Ok();
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" }).Ok();

        // a page left open asks every minute or so
        async Task Open(int minutes)
        {
            for (var i = 0; i < minutes; i++)
            {
                App.Clock.Advance(TimeSpan.FromMinutes(1));
                await admin.GetAsync("/api/status");
                await user.GetAsync("/api/status");
            }
        }

        // the domain can't be asked, so both go on
        App.Directory.Unreachable = true;
        await Open(6);
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/status").Status());
        Assert.Equal(HttpStatusCode.OK, await user.GetAsync("/api/status").Status());

        App.Directory.Unreachable = false;

        // turned off, and a new password
        App.Directory.Disabled.Add("jreyes");
        App.Directory.PasswordSet["acole"] = 200;
        await Open(6);
        Assert.Equal(HttpStatusCode.Unauthorized, await user.GetAsync("/api/status").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await admin.GetAsync("/api/status").Status());

        var log = File.ReadAllText(Path.Combine(Data, "activity.jsonl"));
        Assert.Contains("The account was disabled.", log);
        Assert.Contains("password was changed or reset", log);

        var again = App.Page();
        await again.PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" }).Ok();
        Assert.Equal(HttpStatusCode.OK, await again.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task A_Windows_administrator_taken_out_of_Administrators_is_signed_out_within_minutes()
    {
        await App.SignedIn();
        App.Services.GetRequiredService<SettingsStore>().Change(s => s.IdleMinutes = 0);
        var page = App.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = @".\localadmin", password = "windows pass" }).Ok();

        App.Windows.Accounts.Single(a => a.Name == "localadmin").Groups = ["Users"];
        for (var i = 0; i < 6; i++)
        {
            App.Clock.Advance(TimeSpan.FromMinutes(1));
            await page.GetAsync("/api/status");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        var page = await App.SignedIn();

        await page.PostAsync("/api/signout", null);

        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Signing_out_needs_the_page_header_so_another_site_cannot_do_it()
    {
        var page = await App.SignedIn();
        page.DefaultRequestHeaders.Remove("X-Rabbid-Lab");

        Assert.Equal(HttpStatusCode.Forbidden, await page.PostAsync("/api/signout", null).Status());
        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Active_Directory_and_Windows_sessions_end_a_week_after_signing_in_however_much_they_are_used()
    {
        App.Services.GetRequiredService<SettingsStore>().Change(s => s.IdleMinutes = 0); // Sign out when idle off: days untouched
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });
        App.Services.GetRequiredService<Accounts>().AddAdmin("rescue", "rescue pass");
        var domain = App.Page();
        var windows = App.Page();
        var local = App.Page();
        await domain.PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" }).Ok();
        await windows.PostAsJsonAsync("/api/signin", new { username = @".\localadmin", password = "windows pass" }).Ok();
        await local.PostAsJsonAsync("/api/signin", new { username = @".\rescue", password = "rescue pass" }).Ok();

        // kept open for a week, as if they signed in eight days ago
        foreach (var session in App.Services.GetRequiredService<Sessions>().All())
        {
            session.Started -= TimeSpan.FromDays(8);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await domain.GetAsync("/api/status").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await windows.GetAsync("/api/status").Status());

        // Rabbid Lab's own account: its password is checked here
        Assert.Equal(HttpStatusCode.OK, await local.GetAsync("/api/status").Status());
    }
}
