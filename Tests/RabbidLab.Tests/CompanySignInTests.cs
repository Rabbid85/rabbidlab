using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class CompanySignInTests : AppTests
{
    private const string Tenant = "6f1c2c8e-1d1a-4c55-9a44-0d6e2b7f9a10";
    private const string MsClient = "3b9e1a52-77c4-4f0e-8d2a-5e6c1f0b9d21";
    private const string GClient = "481902-7rq2abc.apps.googleusercontent.com";
    private readonly FakeCompany company;

    public CompanySignInTests()
    {
        company = App.Company;
    }

    // --- Setting it up ---

    private async Task<HttpClient> Admin()
    {
        var admin = App.Page();
        await admin.PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        }).Ok();
        await admin.Confirm("domain pass");
        return admin;
    }

    private static object MsSetup(string? secret = "s3cret~value") => new
    {
        kind = "microsoft",
        tenant = Tenant,
        clientId = MsClient,
        secret,
    };

    private static object GSetup() => new { kind = "google", domain = "contoso.com", clientId = GClient, secret = "GOCSPX-4hT9wLq2" };

    private async Task<HttpClient> On(object setup, params string[] also)
    {
        var admin = await Admin();
        await admin.PostAsJsonAsync("/api/settings/signin/company/setup", setup).Ok();
        var tried = await Round(admin, "/api/signin/company/start?try=1", "acole");
        Assert.Equal("/signin.html?tried=1", tried.Headers.Location!.OriginalString);

        await admin.PostAsJsonAsync("/api/settings/signin/company/on", new { }).Ok();
        await Set(admin, "company", ["acole", .. also]);
        return admin;
    }

    private async Task Set(HttpClient admin, string with, params string[] who)
    {
        if (who.Contains("jreyes") && !(await admin.GetJson("/api/roles")).Items("people").Any(p => p.Text("username") == "jreyes"))
        {
            await App.Page().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" }).Ok();
        }

        await admin.PostAsJsonAsync("/api/settings/signin/company/people", new { usernames = who, with }).Ok();
    }

    private JsonObject Claims(string kind, string who, string nonce, bool? mfa = true)
    {
        var now = App.Clock.GetUtcNow().ToUnixTimeSeconds();
        var email = App.Directory.Emails[who];
        JsonObject claims = kind == "microsoft"
            ? new()
            {
                ["iss"] = $"https://login.microsoftonline.com/{Tenant}/v2.0",
                ["aud"] = MsClient,
                ["tid"] = Tenant,
                ["sub"] = "ms-" + who,
                ["oid"] = Guid.NewGuid().ToString(),
                ["preferred_username"] = email,
                ["onprem_sid"] = App.Directory.Sids[who],
            }
            : new()
            {
                ["iss"] = "https://accounts.google.com",
                ["aud"] = GClient,
                ["azp"] = GClient,
                ["sub"] = "g-" + who,
                ["email"] = email,
                ["email_verified"] = true,
                ["hd"] = "contoso.com",
            };
        claims["iat"] = now;
        claims["exp"] = now + 3600;
        claims["nonce"] = nonce;
        if (mfa is { } m)
        {
            claims["amr"] = m ? new JsonArray("pwd", "mfa") : new JsonArray("pwd");
        }

        return claims;
    }

    private async Task<HttpResponseMessage> Round(
        HttpClient browser,
        string start,
        string who,
        Action<JsonObject>? change = null,
        bool? mfa = true)
    {
        var go = await browser.GetAsync(start);
        Assert.True(go.StatusCode == HttpStatusCode.Redirect, $"{go.StatusCode}: {await go.Content.ReadAsStringAsync()}");

        var at = go.Headers.Location!;
        var query = System.Web.HttpUtility.ParseQueryString(at.Query);
        var kind = at.Host == "accounts.google.com" ? "google" : "microsoft";
        var claims = Claims(kind, who, query["nonce"]!, mfa);
        change?.Invoke(claims);
        company.Next = claims;
        return await browser.GetAsync($"/api/signin/company/back?code=code-{Guid.NewGuid():N}&state={Uri.EscapeDataString(query["state"]!)}");
    }

    // What the sign-in page sends once the Use at your own risk notice was accepted in it.
    private static readonly object Accepted = new { notice = RiskNotice.Wording };

    [Fact]
    public async Task Try_it_then_turn_on_then_microsoft_signs_in_without_rabbid_labs_code_when_its_own_step_was_done()
    {
        var admin = await Admin();
        await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup()).Ok();

        // Not before Try it.
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/settings/signin/company/on", new { }).Status());

        var start = await admin.GetAsync("/api/signin/company/start?try=1");
        var at = start.Headers.Location!;
        Assert.Equal($"/{Tenant}/oauth2/v2.0/authorize", at.AbsolutePath);

        var query = System.Web.HttpUtility.ParseQueryString(at.Query);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal("http://localhost/api/signin/company/back", query["redirect_uri"]);

        company.Next = Claims("microsoft", "acole", query["nonce"]!);
        var back = await admin.GetAsync($"/api/signin/company/back?code=abc&state={Uri.EscapeDataString(query["state"]!)}");
        Assert.Equal("/signin.html?tried=1", back.Headers.Location!.OriginalString);

        // PKCE: the verifier sent with the code is the one the challenge was made from.
        var form = System.Web.HttpUtility.ParseQueryString(company.Forms.Last());
        Assert.Equal(
            query["code_challenge"],
            Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!)))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_'));
        Assert.Equal("s3cret~value", form["client_secret"]);

        var settings = await admin.GetJson("/api/settings/signin/company");
        Assert.True(settings.GetProperty("tried").Is("ok"));
        Assert.Equal("acole", settings.GetProperty("tried").Text("account"));
        Assert.Equal("done", settings.GetProperty("tried").Text("step"));
        Assert.DoesNotContain("s3cret", settings.GetRawText());

        await admin.PostAsJsonAsync("/api/settings/signin/company/on", new { }).Ok();

        // Turning it on switched nobody.
        Assert.Equal(0, (await admin.GetJson("/api/settings/signin/company")).Number("set"));

        await Set(admin, "company", "acole");
        Assert.Equal(1, (await admin.GetJson("/api/settings/signin/company")).Number("set"));

        // Someone signing in: the button, then Microsoft, then in. The page is not told who is set to it.
        var page = App.RawPage();
        var signin = await page.GetJson("/api/signin");
        Assert.Equal("microsoft", signin.GetProperty("company").Text("kind"));
        Assert.False(signin.GetProperty("company").TryGetProperty("only", out _));

        var cookies = new CookieContainer();
        var browser = Browser(cookies);
        Assert.Equal(
            "/signin.html?company=1",
            (await Round(browser, "/api/signin/company/start", "acole")).Headers.Location!.OriginalString);

        var done = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal("acole", (await done.Json()).GetProperty("user").Text("username"));
        Assert.Equal("acole", (await browser.GetJson("/api/signin")).GetProperty("user").Text("username"));

        var people = await admin.GetJson("/api/settings/signin/company");
        Assert.Equal(1, people.Number("people"));
    }

    private HttpClient Browser(CookieContainer cookies)
    {
        var browser = App.CreateDefaultClient(new Uri("http://localhost"), new CookieKeeper(cookies));
        browser.DefaultRequestHeaders.Add("X-Rabbid-Lab", "1");
        return browser;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task When_the_company_skipped_its_step_or_does_not_say_rabbid_lab_asks_for_its_code(bool? mfa)
    {
        await On(MsSetup());
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "acole", mfa: mfa);
        var step = await browser.PostAsJsonAsync("/api/signin/company", Accepted).Json();
        Assert.Equal("code", step.Text("mfa"));
        Assert.Equal("Microsoft", step.Text("company"));

        // Not signed in until the code.
        Assert.Equal(JsonValueKind.Null, (await browser.GetJson("/api/signin")).GetProperty("user").ValueKind);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await browser.PostAsJsonAsync("/api/signin/mfa", new { ticket = step.Text("ticket"), code = "000000" }).Status());

        var coded = await browser.PostAsJsonAsync("/api/signin/mfa", new { ticket = step.Text("ticket"), code = App.MfaCode("acole") });
        Assert.Equal(HttpStatusCode.OK, coded.StatusCode);
        Assert.Equal("acole", (await browser.GetJson("/api/signin")).GetProperty("user").Text("username"));
    }

    [Fact]
    public async Task An_account_set_to_it_cannot_use_its_password_away_from_the_server_and_one_left_on_its_password_cannot_use_the_company(
)
    {
        var admin = await On(MsSetup());
        await admin.PostAsJsonAsync("/api/accounts", new { username = "helpdesk", password = "local pass 1" }).Ok();

        // jreyes was left on his password: it works, and Microsoft is refused for him.
        Assert.Equal(
            HttpStatusCode.OK,
            await App.RawPage().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" }).Status());

        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        var response = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("signs in with its password and code", await response.Error());
        Assert.Equal(JsonValueKind.Null, (await browser.GetJson("/api/signin")).GetProperty("user").ValueKind);

        // acole is set to it: his password is refused before it goes to the domain.
        var sent = App.Directory.SignIns;
        var refused = await App.RawPage().PostAsJsonAsync("/api/signin", new { username = "ACole", password = "domain pass" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True((await refused.Refusal()).Is("company"));
        Assert.Equal(sent, App.Directory.SignIns);

        // Under another spelling (the first part of a UPN that is not the logon name) the right password is answered like a wrong one, so it can't be tested that way.
        App.Directory.Upns["first.admin"] = "acole";
        var spelled = await App.RawPage().PostAsJsonAsync("/api/signin", new { username = "first.admin", password = "domain pass" });
        Assert.Equal(HttpStatusCode.Unauthorized, spelled.StatusCode);
        Assert.Equal(
            await App.RawPage().PostAsJsonAsync("/api/signin", new { username = "nobody.here", password = "x" }).Error(),
            await spelled.Error());

        var local = await App.RawPage().PostAsJsonAsync("/api/signin", new
        {
            username = "helpdesk",
            password = "local pass 1",
            local = true,
        });
        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
    }

    [Fact]
    public async Task Set_back_to_its_password_an_account_uses_it_again_and_the_company_is_refused()
    {
        var admin = await On(MsSetup(), "jreyes");
        var roles = await admin.GetJson("/api/roles");
        Assert.Equal("Microsoft 365", roles.GetProperty("company").Text("name"));
        Assert.True(roles.GetProperty("company").Is("change"));
        Assert.All(roles.Items("people"), p => Assert.Equal("company", p.Text("signIn")));
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await App.RawPage().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" }).Status());

        var back = await admin.PostAsJsonAsync("/api/settings/signin/company/people", new
        {
            usernames = new[] { "JReyes", "acole", "jreyes" },
            with = "password",
        });
        Assert.Equal(new[] { "jreyes", "acole" }, (await back.Json()).Items("changed").Select(u => u.GetString()));
        Assert.Equal(
            HttpStatusCode.OK,
            await App.RawPage().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" }).Status());

        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        Assert.Equal(HttpStatusCode.Forbidden, await browser.PostAsJsonAsync("/api/signin/company", Accepted).Status());
        Assert.Equal(
            "password",
            (await admin.GetJson("/api/roles")).Items("people").First(p => p.Text("username") == "jreyes").Text("signIn"));

        // Each change is in the activity log, by account.
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();
        Assert.Contains("Set jreyes to sign in with Microsoft 365", log);
        Assert.Contains("Set jreyes to sign in with a password and a code", log);
    }

    [Fact]
    public async Task How_an_account_signs_in_is_changed_only_by_an_administrator_who_confirmed_and_only_for_ad_accounts_that_signed_in_here(
)
    {
        var admin = await On(MsSetup(), "jreyes");

        // jreyes (User only) signs in with Microsoft and may not change anyone's, his own included.
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        await browser.PostAsJsonAsync("/api/signin/company", Accepted).Ok();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await browser.PostAsJsonAsync("/api/settings/signin/company/people", new
            {
                usernames = new[] { "jreyes" },
                with = "password",
            }).Status());

        // An administrator who has not confirmed who they are is asked to first.
        var unconfirmed = Browser(new CookieContainer());

        await Round(unconfirmed, "/api/signin/company/start", "acole");
        await unconfirmed.PostAsJsonAsync("/api/signin/company", Accepted).Ok();
        var ask = await unconfirmed.PostAsJsonAsync("/api/settings/signin/company/people", new
        {
            usernames = new[] { "jreyes" },
            with = "password",
        });
        Assert.Equal(HttpStatusCode.Forbidden, ask.StatusCode);
        Assert.True((await ask.Refusal()).TryGetProperty("confirm", out _));

        // Someone who never signed in here, a local account, and nonsense are all refused, and nothing changes.
        await admin.PostAsJsonAsync("/api/accounts", new { username = "helpdesk", password = "local pass 1" }).Ok();
        foreach (var body in new object[]
        {
            new { usernames = new[] { "acole", "nobody" }, with = "password" },
            new { usernames = new[] { "helpdesk" }, with = "company" },
            new { usernames = new[] { "acole" }, with = "either" },
            new { usernames = Array.Empty<string>(), with = "company" },
            new { with = "company" },
            new { usernames = new[] { "jreyes", null }, with = "company" },
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsJsonAsync("/api/settings/signin/company/people", body).Status());
        }

        Assert.Equal(2, (await admin.GetJson("/api/settings/signin/company")).Number("set"));

        // Off: nothing to set, and nobody stays set for when it is turned on again.
        await admin.PostAsJsonAsync("/api/settings/signin/company/off", new { }).Ok();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/settings/signin/company/people", new
            {
                usernames = new[] { "acole" },
                with = "company",
            }).Status());

        var off = await admin.GetJson("/api/roles");
        Assert.Equal(JsonValueKind.Null, off.GetProperty("company").ValueKind);
        Assert.All(off.Items("people"), p => Assert.Equal(JsonValueKind.Null, p.GetProperty("signIn").ValueKind));

        await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup()).Ok();
        await Round(admin, "/api/signin/company/start?try=1", "acole");
        await admin.PostAsJsonAsync("/api/settings/signin/company/on", new { }).Ok();
        Assert.Equal(0, (await admin.GetJson("/api/settings/signin/company")).Number("set"));
        Assert.Equal(
            HttpStatusCode.OK,
            await App.RawPage().PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" }).Status());
    }

    [Fact]
    public async Task On_the_server_itself_an_account_set_to_it_still_gets_in_with_its_password()
    {
        await On(MsSetup());
        var r = await App.Server.SendAsync(c =>
        {
            c.Request.Method = "POST";
            c.Request.Path = "/api/signin";
            c.Request.Scheme = "http";
            c.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost");
            c.Connection.RemoteIpAddress = IPAddress.Loopback;
            c.Request.Headers["X-Rabbid-Lab"] = "1";
            var bytes = JsonSerializer.SerializeToUtf8Bytes(
                new { username = "acole", password = "domain pass" },
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            c.Request.ContentType = "application/json";
            c.Request.ContentLength = bytes.Length;
            c.Request.Body = new MemoryStream(bytes);
            c.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>(new HasBody());
        });

        // The password was right: on to the code, as before it was on.
        Assert.Equal(200, r.Response.StatusCode);
    }

    [Fact]
    public async Task Turned_off_ad_passwords_work_again()
    {
        var admin = await On(MsSetup());
        await admin.PostAsJsonAsync("/api/settings/signin/company/off", new { }).Ok();
        Assert.Equal(JsonValueKind.Null, (await App.RawPage().GetJson("/api/signin")).GetProperty("company").ValueKind);

        // acole was set to it: with it off, his password works again.
        Assert.Equal(
            HttpStatusCode.OK,
            await App.RawPage().PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" }).Status());
    }

    [Fact]
    public async Task A_cloud_only_account_or_one_not_in_ad_is_refused()
    {
        await On(MsSetup(), "jreyes");
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes", c => c.Remove("onprem_sid"));
        var response = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("not synced from Active Directory", await response.Error());

        App.Directory.Disabled.Add("jreyes");
        await Round(browser, "/api/signin/company/start", "jreyes");
        Assert.Contains("no account in contoso.com", await browser.PostAsJsonAsync("/api/signin/company", Accepted).Error());
    }

    [Fact]
    public async Task An_answer_meant_for_another_browser_is_not_taken()
    {
        await On(MsSetup());
        var mine = Browser(new CookieContainer());
        var start = await mine.GetAsync("/api/signin/company/start");
        var query = System.Web.HttpUtility.ParseQueryString(start.Headers.Location!.Query);
        company.Next = Claims("microsoft", "acole", query["nonce"]!);

        // Someone else's browser brought back with this state: no cookie of its own, so nothing.
        var other = Browser(new CookieContainer());
        var back = await other.GetAsync($"/api/signin/company/back?code=abc&state={Uri.EscapeDataString(query["state"]!)}");
        Assert.Equal("/signin.html?company=gone", back.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.BadRequest, await other.PostAsJsonAsync("/api/signin/company", Accepted).Status());

        // The right browser still finishes its own, once: the state is then used up.
        var state = Uri.EscapeDataString(query["state"]!);
        Assert.Equal(
            "/signin.html?company=1",
            (await mine.GetAsync($"/api/signin/company/back?code=abc&state={state}")).Headers.Location!.OriginalString);
        Assert.Equal(
            "/signin.html?company=gone",
            (await mine.GetAsync($"/api/signin/company/back?code=abc&state={state}")).Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("nonce")]
    [InlineData("aud")]
    [InlineData("iss")]
    [InlineData("tid")]
    [InlineData("exp")]
    public async Task A_token_that_does_not_check_out_signs_nobody_in(string wrong)
    {
        await On(MsSetup());
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "acole", claims =>
        {
            switch (wrong)
            {
                case "nonce": claims["nonce"] = "another"; break;
                case "aud": claims["aud"] = Guid.NewGuid().ToString(); break;
                case "iss": claims["iss"] = "https://login.microsoftonline.com/common/v2.0"; break;
                case "tid": claims["tid"] = Guid.NewGuid().ToString(); break;
                case "exp": claims["exp"] = App.Clock.GetUtcNow().AddMinutes(-10).ToUnixTimeSeconds(); break;
            }
        });
        var response = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await browser.GetJson("/api/signin")).GetProperty("user").ValueKind);
    }

    [Fact]
    public void Only_an_rs256_signature_from_a_listed_key_counts()
    {
        var now = DateTimeOffset.UtcNow;
        var body = new JsonObject
        {
            ["iss"] = "https://accounts.google.com",
            ["aud"] = GClient,
            ["exp"] = now.AddHours(1).ToUnixTimeSeconds(),
            ["nonce"] = "n1",
        };
        var expected = new ExpectedToken(["https://accounts.google.com"], GClient, "n1", now);
        Assert.NotNull(IdToken.Check(company.Mint(body), JsonElement.Parse(company.Keys().ToJsonString()), expected).Claims);

        // alg none, no signature.
        var none = FakeCompany.B64(Encoding.UTF8.GetBytes("{\"alg\":\"none\",\"kid\":\"k1\"}"))
            + "."
            + FakeCompany.B64(Encoding.UTF8.GetBytes(body.ToJsonString()))
            + ".";
        Assert.Null(IdToken.Check(none, JsonElement.Parse(company.Keys().ToJsonString()), expected).Claims);

        // Signed by a key nobody listed, under a listed key's id.
        using var stranger = RSA.Create(2048);
        Assert.Null(IdToken.Check(company.Mint(body, stranger), JsonElement.Parse(company.Keys().ToJsonString()), expected).Claims);

        // A changed body under the old signature.
        var parts = company.Mint(body).Split('.');
        body["aud"] = "someone-else";
        Assert.Null(
            IdToken.Check(
                $"{parts[0]}.{FakeCompany.B64(Encoding.UTF8.GetBytes(body.ToJsonString()))}.{parts[2]}",
                JsonElement.Parse(company.Keys().ToJsonString()),
                expected).Claims);
    }

    [Fact]
    public async Task A_new_signing_key_is_fetched_once_when_a_token_names_it()
    {
        await On(MsSetup());
        company.Rotate();
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "acole");
        Assert.Equal(HttpStatusCode.OK, await browser.PostAsJsonAsync("/api/signin/company", Accepted).Status());
    }

    [Fact]
    public async Task Google_matches_by_email_the_first_time_then_by_its_own_id()
    {
        await On(GSetup(), "jreyes");
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        Assert.Equal(HttpStatusCode.OK, await browser.PostAsJsonAsync("/api/signin/company", Accepted).Status());

        // The email changed at Google: still jreyes, by Google's ID for the account.
        var again = Browser(new CookieContainer());
        await Round(again, "/api/signin/company/start", "jreyes", c => c["email"] = "jordan.reyes@contoso.com");
        Assert.Equal("jreyes", (await again.PostAsJsonAsync("/api/signin/company", Accepted).Json()).GetProperty("user").Text("username"));

        // Another Google account with jreyes's email gets nothing: jreyes already signs in with one.
        var other = Browser(new CookieContainer());
        await Round(other, "/api/signin/company/start", "jreyes", c => c["sub"] = "999999");
        Assert.Contains("another Google account", await other.PostAsJsonAsync("/api/signin/company", Accepted).Error());
    }

    [Theory]
    [InlineData("hd")]
    [InlineData("email_verified")]
    public async Task Google_only_takes_verified_accounts_in_the_workspace_domain(string wrong)
    {
        await On(GSetup(), "jreyes");
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes", claims =>
        {
            if (wrong == "hd")
            {
                claims["hd"] = "gmail.com";
            }
            else
            {
                claims["email_verified"] = false;
            }
        });
        Assert.Equal(HttpStatusCode.Forbidden, await browser.PostAsJsonAsync("/api/signin/company", Accepted).Status());
    }

    [Fact]
    public async Task A_locked_account_stays_locked()
    {
        await On(MsSetup(), "jreyes");
        var locks = App.Services.GetRequiredService<SignInLocks>();
        var key = SignInLocks.Key(SignIn.Directory, "jreyes");
        for (var i = 0; i < 10; i++)
        {
            locks.Wrong(new WrongTry(key, "10.0.0.9") { IsKnown = true, Most = 3 });
        }

        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        var response = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True((await response.Refusal()).Is("locked"));
    }

    [Fact]
    public async Task Only_an_administrator_sets_it_up_or_turns_it_on()
    {
        await On(MsSetup(), "jreyes");

        // jreyes signs in (User only) and may not change it.
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        await browser.PostAsJsonAsync("/api/signin/company", Accepted).Ok();
        Assert.Equal(HttpStatusCode.Forbidden, await browser.PostAsJsonAsync("/api/settings/signin/company/off", new { }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await browser.PostAsJsonAsync("/api/settings/signin/company/setup", GSetup()).Status());
    }

    [Fact]
    public async Task A_setup_that_wont_do_is_refused_and_the_secret_is_kept_when_left_empty()
    {
        var admin = await Admin();
        var bad = await admin.PostAsJsonAsync("/api/settings/signin/company/setup", new
        {
            kind = "microsoft",
            tenant = "contoso.com",
            clientId = MsClient,
            secret = "x",
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("tenant ID", await bad.Error());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup(secret: null)).Status());

        await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup()).Ok();
        await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup(secret: "")).Ok();
        await Round(admin, "/api/signin/company/start?try=1", "acole");
        Assert.Equal("s3cret~value", System.Web.HttpUtility.ParseQueryString(company.Forms.Last())["client_secret"]);
    }
}

// TestServer's SendAsync otherwise takes a request as one without a body.
internal sealed class HasBody : Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature
{
    public bool CanHaveBody => true;
}

public sealed class CookieKeeper(CookieContainer jar) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var cookie = jar.GetCookieHeader(request.RequestUri!);
        if (cookie.Length > 0)
        {
            request.Headers.Add("Cookie", cookie);
        }

        var answer = await base.SendAsync(request, stop);
        if (answer.Headers.TryGetValues("Set-Cookie", out var set))
        {
            foreach (var s in set)
            {
                jar.SetCookies(request.RequestUri!, s);
            }
        }

        return answer;
    }
}
