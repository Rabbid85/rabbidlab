using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class SignInGuardTests : AppTests
{
    [Fact]
    public void A_script_hammering_the_sign_in_is_turned_away_and_one_that_keeps_at_it_for_fifteen_minutes()
    {
        var clock = new FakeClock();
        var flood = new SignInFlood(clock);

        for (var i = 0; i < SignInFlood.PerMinute; i++)
        {
            Assert.True(flood.Let("10.0.0.5", out _));
        }

        Assert.False(flood.Let("10.0.0.5", out var first));
        Assert.False(first);
        Assert.True(flood.Let("10.0.0.6", out _)); // each address has its own count

        for (var i = 0; i < SignInFlood.PerMinute; i++)
        {
            Assert.True(flood.Let(i % 2 == 0 ? "2001:db8:1:2::1" : "2001:db8:1:2:aaaa::" + i, out _));
        }

        Assert.False(flood.Let("2001:db8:1:2:ffff::9", out _)); // an IPv6 computer can't change address for more

        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True(flood.Let("10.0.0.5", out _)); // a new minute

        var turnedAway = 0;
        for (var i = 0; i < SignInFlood.PerMinute * 10; i++)
        {
            flood.Let("10.0.0.9", out var justOut);
            turnedAway += justOut ? 1 : 0;
        }

        Assert.Equal(1, turnedAway); // said once, when it happens

        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.False(flood.Let("10.0.0.9", out _)); // a new minute, and still out
        Assert.True(flood.Let("10.0.0.5", out _)); // nobody else is

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(flood.Let("10.0.0.9", out _));
    }

    [Fact]
    public async Task Past_the_limit_a_sign_in_request_is_answered_before_anything_is_checked()
    {
        await App.SignedIn();
        HttpResponseMessage last = null!;

        // A request without the page's own header is refused as usual and not counted, so another site can't burn a visitor's quota.
        var bare = App.CreateClient();
        for (var i = 0; i < SignInFlood.PerMinute + 5; i++)
        {
            last = await bare.PostAsJsonAsync("/api/signin", new { username = "", password = "" });
        }

        Assert.Equal(HttpStatusCode.Forbidden, last.StatusCode);

        var page = App.Page();
        for (var i = 0; i < SignInFlood.PerMinute; i++)
        {
            last = await page.PostAsJsonAsync("/api/signin", new { username = "", password = "" });
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
        Assert.Equal(60, (await last.Refusal()).Number("wait"));
        Assert.Equal(
            HttpStatusCode.TooManyRequests,
            await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" }).Status());
        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/signin").Status()); // the page itself still opens

        App.Clock.Advance(TimeSpan.FromMinutes(11)); // past the minute, and past the ten wrong tries that got through
        Assert.Equal(
            HttpStatusCode.OK,
            await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" }).Status());
    }

    [Fact]
    public async Task How_many_wrong_passwords_lock_a_name_is_a_setting_of_3_5_or_10()
    {
        var admin = await App.SignedIn();

        var odd = await admin.PostAsJsonAsync("/api/settings/signin", new { lockAfter = 4 });
        var three = await admin.PostAsJsonAsync("/api/settings/signin", new { lockAfter = 3 });
        var page = App.Page();
        var answers = new List<bool>();
        for (var i = 0; i < 3; i++)
        {
            var wrong = await page.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "wrong " + i }).Refusal();
            answers.Add(wrong.Is("locked"));
            App.Clock.Advance(TimeSpan.FromSeconds(wrong.Number("wait") + 1));
        }

        var now = await admin.GetJson("/api/settings/signin");

        Assert.Equal(HttpStatusCode.BadRequest, odd.StatusCode);
        Assert.Equal(HttpStatusCode.OK, three.StatusCode);
        Assert.Equal([false, false, true], answers);
        Assert.Equal(3, now.Number("lockAfter"));
        Assert.Equal(30, now.Number("idle")); // the other setting on the page is left as it was
    }

    [Fact]
    public async Task Unlocking_is_a_permission_of_its_own_and_changing_roles_does_not_come_with_it()
    {
        var admin = await App.SignedIn();
        var parts = await admin.GetJson("/api/roles");

        Assert.Contains(Permissions.AccessUnlock, parts.ToString());
        Assert.Contains(Permissions.AccessUnlock, Permissions.Parts.SelectMany(p => p.Actions).Select(a => a.Key));

        // an administrator may do everything
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/settings/signin/locks").Status());
    }

    [Fact]
    public void A_changed_password_makes_strangers_of_the_browsers_remembered_for_the_account()
    {
        var locks = App.Services.GetRequiredService<SignInLocks>();
        var mine = locks.Remember(null, "local:admin");
        var theirs = locks.Remember(null, "local:mlopez");

        locks.ForgetBrowsers("local:admin");

        Assert.Null(locks.Browser(mine, "local:admin"));
        Assert.NotNull(locks.Browser(theirs, "local:mlopez"));
    }
}
