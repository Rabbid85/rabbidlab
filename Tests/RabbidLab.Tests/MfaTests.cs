using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class MfaTests : AppTests
{
    private string Code(string secret) => Totp.Code(secret, Totp.Step(App.Clock.GetUtcNow()));

    private string Wrong(string secret)
    {
        var step = Totp.Step(App.Clock.GetUtcNow());
        var right = new[] { step - 1, step, step + 1 }.Select(s => Totp.Code(secret, s)).ToHashSet();
        return Enumerable.Range(0, 10).Select(i => i.ToString("D6")).First(c => !right.Contains(c));
    }

    private Task<HttpResponseMessage> Password(HttpClient page, string username, string password = "user password") =>
        page.PostAsJsonAsync("/api/signin", new { username, password });

    private static async Task<bool> SignedIn(HttpClient page) =>
        (await page.GetJson("/api/signin")).GetProperty("user").ValueKind == JsonValueKind.Object;

    private static async Task Noticed(HttpClient page, HttpResponseMessage coded)
    {
        Assert.Equal(HttpStatusCode.OK, coded.StatusCode);

        var said = await coded.Json();
        Assert.False(await SignedIn(page));

        await page.PostAsJsonAsync("/api/signin/notice", new { ticket = said.Text("ticket"), accept = true }).Ok();
    }

    private async Task<(string Role, HttpClient Page)> InRole(HttpClient admin, string role, string account, params string[] permissions)
    {
        var id = await admin.PostAsJsonAsync("/api/roles", new { name = role, color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{id}", new { name = role, color = "#5FD4A0", permissions }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new { username = account, password = "user password", roles = new[] { id } }).Ok();
        var page = App.Page();
        await Password(page, account).Ok();
        await page.Confirm("user password");
        return (id, page);
    }

    [Fact]
    public void The_codes_are_the_ones_every_authenticator_app_shows()
    {
        // RFC 6238, appendix B: the SHA-1 secret, and the last six digits of its codes.
        var secret = Totp.Encode(Encoding.ASCII.GetBytes("12345678901234567890"));
        string At(long seconds) => Totp.Code(secret, Totp.Step(DateTimeOffset.FromUnixTimeSeconds(seconds)));
        var now = DateTimeOffset.FromUnixTimeSeconds(1111111109);

        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", secret);
        Assert.Equal("12345678901234567890", Encoding.ASCII.GetString(Totp.Decode("gezd gnbv gy3t qojq gezd gnbv gy3t qojq")));
        Assert.Equal(["287082", "081804", "005924", "279037"], new[] { At(59), At(1111111109), At(1234567890), At(2000000000) });
        Assert.Equal(Totp.Step(now), Totp.Match(secret, "081 804", now));
        Assert.Equal(Totp.Step(now) - 1, Totp.Match(secret, Totp.Code(secret, Totp.Step(now) - 1), now));
        Assert.Equal(Totp.Step(now) + 1, Totp.Match(secret, Totp.Code(secret, Totp.Step(now) + 1), now));
        Assert.Null(Totp.Match(secret, Totp.Code(secret, Totp.Step(now) + 2), now));
        Assert.Null(Totp.Match(secret, "81804", now));
        Assert.Null(Totp.Match(secret, null, now));
        Assert.Equal(32, Totp.NewSecret().Length);
        Assert.StartsWith("otpauth://totp/Rabbid%20Lab:acole?secret=ABC&issuer=Rabbid%20Lab", Totp.Uri("Rabbid Lab", "acole", "ABC"));
        Assert.StartsWith("<svg", QrPicture.Of(Totp.Uri("Rabbid Lab", "acole", secret)));
    }

    [Theory]
    [InlineData(true, true, true)] // Rabbid Lab Dev with it on, from any computer
    [InlineData(true, false, false)] // switched off in Settings, Developer
    [InlineData(false, true, false)] // the release never skips
    public void Skipping_MFA_is_Rabbid_Lab_Dev_only_and_switched_on(bool dev, bool allowed, bool skips) =>
        Assert.Equal(skips, RabbidLab.Server.SignIn.SkipsMfa(dev, allowed));

    [Fact]
    public async Task The_release_never_offers_or_takes_a_skip()
    {
        await App.SignedIn();
        var page = App.RawPage();
        var first = await Password(page, "admin", "correct horse").Json();
        Assert.False(first.Is("skip"));

        var skipped = await page.PostAsJsonAsync("/api/signin/mfa", new { ticket = first.Text("ticket"), skip = true });
        Assert.Equal(HttpStatusCode.Forbidden, skipped.StatusCode);
        Assert.False(await SignedIn(page));
    }

    [Fact]
    public async Task Setting_Rabbid_Lab_up_asks_for_MFA_before_anyone_is_signed_in()
    {
        var page = App.RawPage();
        var first = await page.PostAsJsonAsync("/api/setup/local", new { username = "admin", password = "correct horse" }).Json();
        var secret = first.GetProperty("setup").Text("secret");

        Assert.Equal("setup", first.Text("mfa"));
        Assert.False(first.Is("reset"));
        Assert.False(first.TryGetProperty("user", out _));
        Assert.False(await SignedIn(page));

        await Noticed(page, await page.PostAsJsonAsync("/api/signin/mfa", new { ticket = first.Text("ticket"), code = Code(secret) }));
        Assert.True(await SignedIn(page));
        Assert.Equal(1, (await page.GetJson("/api/mfa")).Number("admins"));
    }

    [Fact]
    public async Task Signing_in_takes_the_password_then_a_code_and_a_code_works_once()
    {
        var admin = await App.SignedIn();
        var secret = App.MfaSecrets["admin"];
        Assert.Equal(JsonValueKind.String, (await admin.GetJson("/api/mfa")).GetProperty("since").ValueKind);
        Assert.DoesNotContain(secret, File.ReadAllText(Path.Combine(Data, "mfa.json"))); // kept encrypted

        var page = App.RawPage();
        var first = await Password(page, "admin", "correct horse").Json();
        var ticket = first.Text("ticket");
        Assert.Equal("code", first.Text("mfa"));
        Assert.False(first.TryGetProperty("user", out _));
        Assert.False(first.TryGetProperty("setup", out _));
        Assert.False(await SignedIn(page));

        // The code the first sign-in typed was taken then; a wrong one and no ticket get nowhere either.
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await page.PostAsJsonAsync("/api/signin/mfa", new { ticket, code = Code(secret) }).Status());
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await page.PostAsJsonAsync("/api/signin/mfa", new { ticket, code = Wrong(secret) }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await page.PostAsJsonAsync("/api/signin/mfa", new { ticket = "nope", code = Code(secret) }).Status());
        Assert.False(await SignedIn(page));

        App.Clock.Advance(TimeSpan.FromSeconds(60)); // past the codes the first sign-in and its Confirm it's you took
        var code = Code(secret);
        var second = await page.PostAsJsonAsync("/api/signin/mfa", new { ticket, code });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("admin", (await second.Json()).GetProperty("user").Text("username"));
        Assert.True(await SignedIn(page));

        // The ticket is spent, and so is the code: another browser with the password and that same code stays out.
        Assert.Equal(HttpStatusCode.BadRequest, await page.PostAsJsonAsync("/api/signin/mfa", new { ticket, code }).Status());

        var other = App.RawPage();
        var again = (await Password(other, "admin", "correct horse").Json()).Text("ticket");
        Assert.Equal(HttpStatusCode.Unauthorized, await other.PostAsJsonAsync("/api/signin/mfa", new { ticket = again, code }).Status());

        // A ticket is good for ten minutes.
        App.Clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await other.PostAsJsonAsync("/api/signin/mfa", new { ticket = again, code = Code(secret) }).Status());
    }

    [Fact]
    public async Task Everyone_sets_it_up_at_their_first_sign_in_and_roles_have_no_switch_for_it()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/accounts", new
        {
            username = "mlopez",
            password = "user password",
            roles = Array.Empty<string>(),
        }).Ok();

        var mlopez = App.RawPage();
        var first = await Password(mlopez, "mlopez").Json();
        var ticket = first.Text("ticket");
        var secret = first.GetProperty("setup").Text("secret");
        Assert.Equal("setup", first.Text("mfa"));
        Assert.Equal("mlopez", first.GetProperty("setup").Text("account"));
        Assert.StartsWith("<svg", first.GetProperty("setup").Text("qr"));
        Assert.False(await SignedIn(mlopez));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await mlopez.PostAsJsonAsync("/api/signin/mfa", new { ticket, code = Wrong(secret) }).Status());

        await Noticed(mlopez, await mlopez.PostAsJsonAsync("/api/signin/mfa", new { ticket, code = Code(secret) }));
        Assert.True(await SignedIn(mlopez));
        Assert.Equal(JsonValueKind.Null, (await mlopez.GetJson("/api/mfa")).GetProperty("admins").ValueKind); // not theirs to see

        // A ticket to set up with, got with the password before the account had MFA, can't replace the app set up since.
        await admin.PostAsJsonAsync("/api/accounts", new
        {
            username = "kiosk1",
            password = "user password",
            roles = Array.Empty<string>(),
        }).Ok();
        var kiosk = App.RawPage();
        var early = await Password(kiosk, "kiosk1").Json();
        var real = await Password(App.RawPage(), "kiosk1").Json();
        var realSecret = real.GetProperty("setup").Text("secret");
        Assert.Equal(
            HttpStatusCode.OK,
            await App.RawPage().PostAsJsonAsync("/api/signin/mfa", new { ticket = real.Text("ticket"), code = Code(realSecret) }).Status());

        var stolen = await kiosk.PostAsJsonAsync("/api/signin/mfa", new
        {
            ticket = early.Text("ticket"),
            code = Code(early.GetProperty("setup").Text("secret")),
        });
        Assert.Equal(HttpStatusCode.BadRequest, stolen.StatusCode);
        Assert.False(await SignedIn(kiosk));

        // From then on it's the code, and the roles page shows who has it.
        App.Clock.Advance(TimeSpan.FromSeconds(30));
        var next = App.RawPage();
        var asked = await Password(next, "mlopez").Json();
        Assert.Equal("code", asked.Text("mfa"));
        Assert.Equal(
            HttpStatusCode.OK,
            await next.PostAsJsonAsync("/api/signin/mfa", new { ticket = asked.Text("ticket"), code = Code(secret) }).Status());

        var roles = await admin.GetJson("/api/roles");
        Assert.Equal(JsonValueKind.String, roles.Items("people").First(p => p.Text("username") == "mlopez").GetProperty("mfa").ValueKind);

        // There's no role switch to turn it off.
        var off = await admin.PostAsJsonAsync("/api/roles/admin/mfa", new { on = false });
        Assert.Equal(HttpStatusCode.BadRequest, off.StatusCode);
        Assert.Contains("required for everyone", await off.Error());
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/roles").Status());
    }

    [Fact]
    public async Task Moving_to_a_new_phone_takes_a_code_and_five_wrong_codes_wait()
    {
        var admin = await App.SignedIn();
        var secret = App.MfaSecrets["admin"];
        App.Clock.Advance(TimeSpan.FromSeconds(30));

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/mfa/off", new { code = Wrong(secret) }).Status());
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await admin.PostAsJsonAsync("/api/mfa/off", new { code = Code(secret) }).Status());
        Assert.Equal(JsonValueKind.String, (await admin.GetJson("/api/mfa")).GetProperty("since").ValueKind);

        // Once the wait is over, a code from the old app takes it off this session's account...
        App.Clock.Advance(TimeSpan.FromMinutes(11));
        await Password(admin, "admin", "correct horse").Ok();
        App.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(HttpStatusCode.OK, await admin.PostAsJsonAsync("/api/mfa/off", new { code = Code(secret) }).Status());
        Assert.Equal(JsonValueKind.Null, (await admin.GetJson("/api/mfa")).GetProperty("since").ValueKind);

        // ...and a new sign-in has to set one up again: it's required.
        Assert.Equal("setup", (await Password(App.RawPage(), "admin", "correct horse").Json()).Text("mfa"));

        // The new phone, from Settings: the first code has to be the new secret's.
        var again = (await admin.PostAsJsonAsync("/api/mfa/setup", new { }).Json()).Text("secret");
        Assert.NotEqual(secret, again);
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/mfa/on", new { code = Wrong(again) }).Status());
        Assert.Equal(HttpStatusCode.OK, await admin.PostAsJsonAsync("/api/mfa/on", new { code = Code(again) }).Status());

        // With it on, a new app can't take the old one's place without a code from the old one.
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/mfa/on", new { code = Code(again) }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/mfa/setup", new { }).Status());
    }

    [Fact]
    public async Task A_reset_gives_a_one_time_code_that_setting_it_up_again_takes()
    {
        var admin = await App.SignedIn();
        var (_, lead) = await InRole(admin, "Lead", "lead1", "access.view", "access.mfa");
        var (deskRole, desk) = await InRole(admin, "Help desk", "desk1", "seats.view");

        // below Lead's tier
        await admin.PostAsJsonAsync($"/api/roles/{deskRole}", new { name = "Help desk", color = "#5FD4A0", tier = 2 }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new
        {
            username = "fresh1",
            password = "user password",
            roles = Array.Empty<string>(),
        }).Ok();
        object Whose(string username) => new { source = "local", username };

        var above = await lead.PostAsJsonAsync("/api/mfa/reset", Whose("admin"));
        var notAllowed = await desk.PostAsJsonAsync("/api/mfa/reset", Whose("lead1"));
        var none = await lead.PostAsJsonAsync("/api/mfa/reset", Whose("fresh1")); // never signed in, so never set it up
        var own = await admin.PostAsJsonAsync("/api/mfa/reset", Whose("admin")); // that's Move to a new phone, which takes a code
        var below = await lead.PostAsJsonAsync("/api/mfa/reset", Whose("desk1"));

        Assert.Equal(HttpStatusCode.Forbidden, above.StatusCode);
        Assert.Contains("Only someone in a higher tier than Administrator can reset their MFA", await above.Error());
        Assert.Equal(HttpStatusCode.Forbidden, notAllowed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, own.StatusCode);
        Assert.Equal(HttpStatusCode.OK, below.StatusCode);

        var given = await below.Json();
        var oneTime = given.Text("code");
        Assert.Matches("^[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$", oneTime);
        Assert.Equal(24, given.Number("hours"));
        Assert.DoesNotContain(oneTime.Replace("-", ""), File.ReadAllText(Path.Combine(Data, "mfa.json"))); // only its hash

        // desk1's old authenticator no longer works. Enrolling a new one needs the password, the one-time code and the new app's code.
        var page = App.RawPage();
        var first = await Password(page, "desk1").Json();
        var ticket = first.Text("ticket");
        var secret = first.GetProperty("setup").Text("secret");
        Assert.Equal("setup", first.Text("mfa"));
        Assert.True(first.Is("reset"));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await page.PostAsJsonAsync("/api/signin/mfa", new { ticket, code = Code(secret) }).Status());
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await page.PostAsJsonAsync("/api/signin/mfa", new { ticket, code = Code(secret), reset = "AAAA-BBBB-CCCC" }).Status());
        Assert.False(await SignedIn(page));

        var ok = await page.PostAsJsonAsync("/api/signin/mfa", new
        {
            ticket,
            code = Code(secret),
            reset = oneTime.ToLowerInvariant().Replace("-", " "),
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.True(await SignedIn(page));

        // The code is used up: from now on it's just the new app's code.
        App.Clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("code", (await Password(App.RawPage(), "desk1").Json()).Text("mfa"));
        Assert.Equal("code", (await Password(App.RawPage(), "admin", "correct horse").Json()).Text("mfa"));

        // --reset-mfa does this for an account nobody else can reset: it takes the same kind of one-time code.
        var mfa = App.Services.GetRequiredService<Mfa>();
        Assert.Single(mfa.WithName("ADMIN"));

        mfa.Reset("local", "admin");
        var afterCommand = await Password(App.RawPage(), "admin", "correct horse").Json();
        Assert.Equal("setup", afterCommand.Text("mfa"));
        Assert.True(afterCommand.Is("reset"));
    }

    [Fact]
    public async Task A_reset_whose_code_ran_out_keeps_the_account_closed_until_it_is_reset_again()
    {
        var admin = await App.SignedIn();
        await InRole(admin, "Help desk", "desk1", "seats.view");
        object Desk() => new { source = "local", username = "desk1" };
        var first = (await admin.PostAsJsonAsync("/api/mfa/reset", Desk()).Json()).Text("code");

        // A day later nobody used the code. The password alone must not enrol a new app: that is what MFA is there to prevent.
        App.Clock.Advance(Mfa.ResetLife + TimeSpan.FromMinutes(1));
        var closed = await Password(App.RawPage(), "desk1");
        Assert.Equal(HttpStatusCode.Forbidden, closed.StatusCode);

        var said = await closed.Refusal();
        Assert.Contains("has expired", said.Text("error"));
        Assert.False(said.TryGetProperty("ticket", out _));
        Assert.False(said.TryGetProperty("setup", out _));

        // It shows as expired, and can be reset again from the console or the server.
        admin = await App.SignedIn();
        var people = (await admin.GetJson("/api/roles")).Items("people");
        Assert.Equal("expired", people.Single(p => p.Text("username") == "desk1").Text("mfaReset"));
        Assert.Single(App.Services.GetRequiredService<Mfa>().WithName("DESK1"));

        var again = await admin.PostAsJsonAsync("/api/mfa/reset", Desk());
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var oneTime = (await again.Json()).Text("code");

        // The new code opens it; the one that ran out doesn't.
        var page = App.RawPage();
        var open = await Password(page, "desk1").Json();
        var ticket = open.Text("ticket");
        var secret = open.GetProperty("setup").Text("secret");
        Assert.True(open.Is("reset"));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await page.PostAsJsonAsync("/api/signin/mfa", new { ticket, code = Code(secret), reset = first }).Status());
        Assert.Equal(
            HttpStatusCode.OK,
            await page.PostAsJsonAsync("/api/signin/mfa", new { ticket, code = Code(secret), reset = oneTime }).Status());
        Assert.True(await SignedIn(page));
    }
}
