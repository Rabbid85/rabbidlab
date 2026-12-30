using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Signing in with the company's Microsoft 365 or Google Workspace (CompanySignIn.cs), against a pretend Microsoft and Google that sign their tokens with their own key.</summary>
public sealed class CompanySignInTests : IDisposable
{
    private const string Tenant = "6f1c2c8e-1d1a-4c55-9a44-0d6e2b7f9a10";
    private const string MsClient = "3b9e1a52-77c4-4f0e-8d2a-5e6c1f0b9d21";
    private const string GClient = "481902-7rq2abc.apps.googleusercontent.com";
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-co-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;
    private readonly FakeCompany co;

    public CompanySignInTests()
    {
        app = new TestApp(data);
        co = app.Company;
    }

    public void Dispose()
    {
        app.Dispose();
        try
        {
            Directory.Delete(data, true);
        }
        catch (IOException)
        {
            // a file still open; the temp folder is cleared some other day
        }
    }

    // --- Setting it up ---

    /// <summary>AD set up by awiles (Administrator, with MFA), and a page signed in as him that has confirmed who it is.</summary>
    private async Task<HttpClient> Admin()
    {
        var admin = app.Page();
        (await admin.PostAsJsonAsync("/api/setup/directory", new { domain = "amw.com", username = "awiles", password = "domain pass" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "domain pass");
        return admin;
    }

    private static object MsSetup(string? secret = "s3cret~value") => new { kind = "microsoft", tenant = Tenant, clientId = MsClient, secret };

    private static object GSetup() => new { kind = "google", domain = "amw.com", clientId = GClient, secret = "GOCSPX-4hT9wLq2" };

    /// <summary>Set up, tried with awiles's own account, and turned on. Turning it on switches nobody, so awiles is then set to it, and whoever else the test names.</summary>
    private async Task<HttpClient> On(object setup, params string[] also)
    {
        var admin = await Admin();
        (await admin.PostAsJsonAsync("/api/settings/signin/company/setup", setup)).EnsureSuccessStatusCode();
        var tried = await Round(admin, "/api/signin/company/start?try=1", "awiles");
        Assert.Equal("/signin.html?tried=1", tried.Headers.Location!.OriginalString);
        (await admin.PostAsJsonAsync("/api/settings/signin/company/on", new { })).EnsureSuccessStatusCode();
        await Set(admin, "company", ["awiles", .. also]);
        return admin;
    }

    /// <summary>Sets accounts to the company's sign-in, or back to their password. Only an account that has signed in here can be set, so jreyes does that first, with his password.</summary>
    private async Task Set(HttpClient admin, string with, params string[] who)
    {
        if (who.Contains("jreyes") && !(await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("people").EnumerateArray().Any(p => p.GetProperty("username").GetString() == "jreyes"))
        {
            (await app.Page().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" })).EnsureSuccessStatusCode();
        }
        (await admin.PostAsJsonAsync("/api/settings/signin/company/people", new { usernames = who, with })).EnsureSuccessStatusCode();
    }

    /// <summary>Claims as the company sends them for one of the fake domain's people. Change them per test.</summary>
    private JsonObject Claims(string kind, string who, string nonce, bool? mfa = true)
    {
        var now = app.Clock.GetUtcNow().ToUnixTimeSeconds();
        var email = app.Directory.Emails[who];
        JsonObject c = kind == "microsoft"
            ? new() { ["iss"] = $"https://login.microsoftonline.com/{Tenant}/v2.0", ["aud"] = MsClient, ["tid"] = Tenant, ["sub"] = "ms-" + who, ["oid"] = Guid.NewGuid().ToString(),
                ["preferred_username"] = email, ["onprem_sid"] = app.Directory.Sids[who] }
            : new() { ["iss"] = "https://accounts.google.com", ["aud"] = GClient, ["azp"] = GClient, ["sub"] = "g-" + who, ["email"] = email, ["email_verified"] = true, ["hd"] = "amw.com" };
        c["iat"] = now;
        c["exp"] = now + 3600;
        c["nonce"] = nonce;
        if (mfa is { } m)
        {
            c["amr"] = m ? new JsonArray("pwd", "mfa") : new JsonArray("pwd");
        }
        return c;
    }

    /// <summary>Off to the company and back: the company signs in this person (claims changed by the test) and sends the browser back with a code.</summary>
    private async Task<HttpResponseMessage> Round(HttpClient browser, string start, string who, Action<JsonObject>? change = null, bool? mfa = true)
    {
        var go = await browser.GetAsync(start);
        Assert.True(go.StatusCode == HttpStatusCode.Redirect, $"{go.StatusCode}: {await go.Content.ReadAsStringAsync()}");
        var at = go.Headers.Location!;
        var q = System.Web.HttpUtility.ParseQueryString(at.Query);
        var kind = at.Host == "accounts.google.com" ? "google" : "microsoft";
        var claims = Claims(kind, who, q["nonce"]!, mfa);
        change?.Invoke(claims);
        co.Next = claims;
        return await browser.GetAsync($"/api/signin/company/back?code=code-{Guid.NewGuid():N}&state={Uri.EscapeDataString(q["state"]!)}");
    }

    // What the sign-in page sends once the Use at your own risk notice was accepted in it.
    private static readonly object Accepted = new { notice = RiskNotice.Wording };

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Try_it_then_turn_on_then_microsoft_signs_in_without_rabbid_labs_code_when_its_own_step_was_done()
    {
        var admin = await Admin();
        (await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup())).EnsureSuccessStatusCode();
        // Not before Try it.
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/settings/signin/company/on", new { })).StatusCode);
        var go = await admin.GetAsync("/api/signin/company/start?try=1");
        var at = go.Headers.Location!;
        Assert.Equal($"/{Tenant}/oauth2/v2.0/authorize", at.AbsolutePath);
        var q = System.Web.HttpUtility.ParseQueryString(at.Query);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Equal("http://localhost/api/signin/company/back", q["redirect_uri"]);
        co.Next = Claims("microsoft", "awiles", q["nonce"]!);
        var back = await admin.GetAsync($"/api/signin/company/back?code=abc&state={Uri.EscapeDataString(q["state"]!)}");
        Assert.Equal("/signin.html?tried=1", back.Headers.Location!.OriginalString);
        // PKCE: the verifier sent with the code is the one the challenge was made from.
        var form = System.Web.HttpUtility.ParseQueryString(co.Forms.Last());
        Assert.Equal(q["code_challenge"], Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"]!))).TrimEnd('=').Replace('+', '-').Replace('/', '_'));
        Assert.Equal("s3cret~value", form["client_secret"]);
        var s = await admin.GetFromJsonAsync<JsonElement>("/api/settings/signin/company");
        Assert.True(s.GetProperty("tried").GetProperty("ok").GetBoolean());
        Assert.Equal("awiles", s.GetProperty("tried").GetProperty("account").GetString());
        Assert.Equal("done", s.GetProperty("tried").GetProperty("step").GetString());
        Assert.DoesNotContain("s3cret", s.GetRawText());
        (await admin.PostAsJsonAsync("/api/settings/signin/company/on", new { })).EnsureSuccessStatusCode();
        // Turning it on switched nobody.
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/settings/signin/company")).GetProperty("set").GetInt32());
        await Set(admin, "company", "awiles");
        Assert.Equal(1, (await admin.GetFromJsonAsync<JsonElement>("/api/settings/signin/company")).GetProperty("set").GetInt32());

        // Someone signing in: the button, then Microsoft, then in. The page is not told who is set to it.
        var page = app.RawPage();
        var signin = await page.GetFromJsonAsync<JsonElement>("/api/signin");
        Assert.Equal("microsoft", signin.GetProperty("company").GetProperty("kind").GetString());
        Assert.False(signin.GetProperty("company").TryGetProperty("only", out _));
        var cookies = new CookieContainer();
        var browser = Browser(cookies);
        Assert.Equal("/signin.html?company=1", (await Round(browser, "/api/signin/company/start", "awiles")).Headers.Location!.OriginalString);
        var done = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal("awiles", (await Json(done)).GetProperty("user").GetProperty("username").GetString());
        Assert.Equal("awiles", (await browser.GetFromJsonAsync<JsonElement>("/api/signin")).GetProperty("user").GetProperty("username").GetString());
        var people = await admin.GetFromJsonAsync<JsonElement>("/api/settings/signin/company");
        Assert.Equal(1, people.GetProperty("people").GetInt32());
    }

    /// <summary>A browser of its own, keeping cookies, with the page's header.</summary>
    private HttpClient Browser(CookieContainer cookies)
    {
        var c = app.CreateDefaultClient(new Uri("http://localhost"), new CookieKeeper(cookies));
        c.DefaultRequestHeaders.Add("X-Rabbid-Lab", "1");
        return c;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task When_the_company_skipped_its_step_or_does_not_say_rabbid_lab_asks_for_its_code(bool? mfa)
    {
        await On(MsSetup());
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "awiles", mfa: mfa);
        var step = await Json(await browser.PostAsJsonAsync("/api/signin/company", Accepted));
        Assert.Equal("code", step.GetProperty("mfa").GetString());
        Assert.Equal("Microsoft", step.GetProperty("company").GetString());
        // Not signed in until the code.
        Assert.Equal(JsonValueKind.Null, (await browser.GetFromJsonAsync<JsonElement>("/api/signin")).GetProperty("user").ValueKind);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync("/api/signin/mfa", new { ticket = step.GetProperty("ticket").GetString(), code = "000000" })).StatusCode);
        var coded = await browser.PostAsJsonAsync("/api/signin/mfa", new { ticket = step.GetProperty("ticket").GetString(), code = app.MfaCode("awiles") });
        Assert.Equal(HttpStatusCode.OK, coded.StatusCode);
        Assert.Equal("awiles", (await browser.GetFromJsonAsync<JsonElement>("/api/signin")).GetProperty("user").GetProperty("username").GetString());
    }

    [Fact]
    public async Task An_account_set_to_it_cannot_use_its_password_away_from_the_server_and_one_left_on_its_password_cannot_use_the_company()
    {
        var admin = await On(MsSetup());
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "helpdesk", password = "local pass 1" })).EnsureSuccessStatusCode();
        // jreyes was left on his password: it works, and Microsoft is refused for him.
        Assert.Equal(HttpStatusCode.OK, (await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" })).StatusCode);
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        var no = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, no.StatusCode);
        Assert.Contains("signs in with its password and code", (await Json(no)).GetProperty("error").GetString());
        Assert.Equal(JsonValueKind.Null, (await browser.GetFromJsonAsync<JsonElement>("/api/signin")).GetProperty("user").ValueKind);
        // awiles is set to it: his password is refused before it goes to the domain.
        var sent = app.Directory.SignIns;
        var refused = await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "AWiles", password = "domain pass" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True((await Json(refused)).GetProperty("company").GetBoolean());
        Assert.Equal(sent, app.Directory.SignIns);
        // Under another spelling (the first part of a UPN that is not the logon name) the right password is answered like a wrong one, so it can't be tested that way.
        app.Directory.Upns["first.admin"] = "awiles";
        var spelled = await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "first.admin", password = "domain pass" });
        Assert.Equal(HttpStatusCode.Unauthorized, spelled.StatusCode);
        Assert.Equal((await Json(await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "nobody.here", password = "x" }))).GetProperty("error").GetString(), (await Json(spelled)).GetProperty("error").GetString());
        var local = await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "helpdesk", password = "local pass 1", local = true });
        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
    }

    [Fact]
    public async Task Set_back_to_its_password_an_account_uses_it_again_and_the_company_is_refused()
    {
        var admin = await On(MsSetup(), "jreyes");
        var roles = await admin.GetFromJsonAsync<JsonElement>("/api/roles");
        Assert.Equal("Microsoft 365", roles.GetProperty("company").GetProperty("name").GetString());
        Assert.True(roles.GetProperty("company").GetProperty("change").GetBoolean());
        Assert.All(roles.GetProperty("people").EnumerateArray(), p => Assert.Equal("company", p.GetProperty("signIn").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" })).StatusCode);
        var back = await admin.PostAsJsonAsync("/api/settings/signin/company/people", new { usernames = new[] { "JReyes", "awiles", "jreyes" }, with = "password" });
        Assert.Equal(new[] { "jreyes", "awiles" }, (await Json(back)).GetProperty("changed").EnumerateArray().Select(u => u.GetString()));
        Assert.Equal(HttpStatusCode.OK, (await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "user pass" })).StatusCode);
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/signin/company", Accepted)).StatusCode);
        Assert.Equal("password", (await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("people").EnumerateArray().First(p => p.GetProperty("username").GetString() == "jreyes").GetProperty("signIn").GetString());
        // Each change is in the activity log, by account.
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();
        Assert.Contains("Set jreyes to sign in with Microsoft 365", log);
        Assert.Contains("Set jreyes to sign in with a password and a code", log);
    }

    [Fact]
    public async Task How_an_account_signs_in_is_changed_only_by_an_administrator_who_confirmed_and_only_for_ad_accounts_that_signed_in_here()
    {
        var admin = await On(MsSetup(), "jreyes");
        // jreyes (User only) signs in with Microsoft and may not change anyone's, his own included.
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        (await browser.PostAsJsonAsync("/api/signin/company", Accepted)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/settings/signin/company/people", new { usernames = new[] { "jreyes" }, with = "password" })).StatusCode);
        // An administrator who has not confirmed who they are is asked to first.
        var unconfirmed = Browser(new CookieContainer());

        await Round(unconfirmed, "/api/signin/company/start", "awiles");
        (await unconfirmed.PostAsJsonAsync("/api/signin/company", Accepted)).EnsureSuccessStatusCode();
        var ask = await unconfirmed.PostAsJsonAsync("/api/settings/signin/company/people", new { usernames = new[] { "jreyes" }, with = "password" });
        Assert.Equal(HttpStatusCode.Forbidden, ask.StatusCode);
        Assert.True((await Json(ask)).TryGetProperty("confirm", out _));
        // Someone who never signed in here, a local account, and nonsense are all refused, and nothing changes.
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "helpdesk", password = "local pass 1" })).EnsureSuccessStatusCode();
        foreach (var body in new object[] { new { usernames = new[] { "awiles", "nobody" }, with = "password" }, new { usernames = new[] { "helpdesk" }, with = "company" },
            new { usernames = new[] { "awiles" }, with = "either" }, new { usernames = Array.Empty<string>(), with = "company" }, new { with = "company" },
            new { usernames = new[] { "jreyes", null }, with = "company" } })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/settings/signin/company/people", body)).StatusCode);
        }
        Assert.Equal(2, (await admin.GetFromJsonAsync<JsonElement>("/api/settings/signin/company")).GetProperty("set").GetInt32());
        // Off: nothing to set, and nobody stays set for when it is turned on again.
        (await admin.PostAsJsonAsync("/api/settings/signin/company/off", new { })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/settings/signin/company/people", new { usernames = new[] { "awiles" }, with = "company" })).StatusCode);
        var off = await admin.GetFromJsonAsync<JsonElement>("/api/roles");
        Assert.Equal(JsonValueKind.Null, off.GetProperty("company").ValueKind);
        Assert.All(off.GetProperty("people").EnumerateArray(), p => Assert.Equal(JsonValueKind.Null, p.GetProperty("signIn").ValueKind));
        (await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup())).EnsureSuccessStatusCode();
        await Round(admin, "/api/signin/company/start?try=1", "awiles");
        (await admin.PostAsJsonAsync("/api/settings/signin/company/on", new { })).EnsureSuccessStatusCode();
        Assert.Equal(0, (await admin.GetFromJsonAsync<JsonElement>("/api/settings/signin/company")).GetProperty("set").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "awiles", password = "domain pass" })).StatusCode);
    }

    [Fact]
    public async Task On_the_server_itself_an_account_set_to_it_still_gets_in_with_its_password()
    {
        await On(MsSetup());
        var r = await app.Server.SendAsync(c =>
        {
            c.Request.Method = "POST";
            c.Request.Path = "/api/signin";
            c.Request.Scheme = "http";
            c.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost");
            c.Connection.RemoteIpAddress = IPAddress.Loopback;
            c.Request.Headers["X-Rabbid-Lab"] = "1";
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { username = "awiles", password = "domain pass" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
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
        (await admin.PostAsJsonAsync("/api/settings/signin/company/off", new { })).EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await app.RawPage().GetFromJsonAsync<JsonElement>("/api/signin")).GetProperty("company").ValueKind);
        // awiles was set to it: with it off, his password works again.
        Assert.Equal(HttpStatusCode.OK, (await app.RawPage().PostAsJsonAsync("/api/signin", new { username = "awiles", password = "domain pass" })).StatusCode);
    }

    [Fact]
    public async Task A_cloud_only_account_or_one_not_in_ad_is_refused()
    {
        await On(MsSetup(), "jreyes");
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes", c => c.Remove("onprem_sid"));
        var r = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("not synced from Active Directory", (await Json(r)).GetProperty("error").GetString());
        app.Directory.Disabled.Add("jreyes");
        await Round(browser, "/api/signin/company/start", "jreyes");
        Assert.Contains("no account in amw.com", (await Json(await browser.PostAsJsonAsync("/api/signin/company", Accepted))).GetProperty("error").GetString());
    }

    [Fact]
    public async Task An_answer_meant_for_another_browser_is_not_taken()
    {
        await On(MsSetup());
        var mine = Browser(new CookieContainer());
        var go = await mine.GetAsync("/api/signin/company/start");
        var q = System.Web.HttpUtility.ParseQueryString(go.Headers.Location!.Query);
        co.Next = Claims("microsoft", "awiles", q["nonce"]!);
        // Someone else's browser brought back with this state: no cookie of its own, so nothing.
        var other = Browser(new CookieContainer());
        var back = await other.GetAsync($"/api/signin/company/back?code=abc&state={Uri.EscapeDataString(q["state"]!)}");
        Assert.Equal("/signin.html?company=gone", back.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync("/api/signin/company", Accepted)).StatusCode);
        // The right browser still finishes its own, once: the state is then used up.
        var state = Uri.EscapeDataString(q["state"]!);
        Assert.Equal("/signin.html?company=1", (await mine.GetAsync($"/api/signin/company/back?code=abc&state={state}")).Headers.Location!.OriginalString);
        Assert.Equal("/signin.html?company=gone", (await mine.GetAsync($"/api/signin/company/back?code=abc&state={state}")).Headers.Location!.OriginalString);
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
        await Round(browser, "/api/signin/company/start", "awiles", c =>
        {
            switch (wrong)
            {
                case "nonce": c["nonce"] = "another"; break;
                case "aud": c["aud"] = Guid.NewGuid().ToString(); break;
                case "iss": c["iss"] = "https://login.microsoftonline.com/common/v2.0"; break;
                case "tid": c["tid"] = Guid.NewGuid().ToString(); break;
                case "exp": c["exp"] = app.Clock.GetUtcNow().AddMinutes(-10).ToUnixTimeSeconds(); break;
            }
        });
        var r = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await browser.GetFromJsonAsync<JsonElement>("/api/signin")).GetProperty("user").ValueKind);
    }

    [Fact]
    public void Only_an_rs256_signature_from_a_listed_key_counts()
    {
        var now = DateTimeOffset.UtcNow;
        var body = new JsonObject { ["iss"] = "https://accounts.google.com", ["aud"] = GClient, ["exp"] = now.AddHours(1).ToUnixTimeSeconds(), ["nonce"] = "n1" };
        var expected = new ExpectedToken(["https://accounts.google.com"], GClient, "n1", now);
        Assert.NotNull(IdToken.Check(co.Mint(body), JsonElement.Parse(co.Keys().ToJsonString()), expected).Claims);
        // alg none, no signature.
        var none = FakeCompany.B64(Encoding.UTF8.GetBytes("{\"alg\":\"none\",\"kid\":\"k1\"}")) + "." + FakeCompany.B64(Encoding.UTF8.GetBytes(body.ToJsonString())) + ".";
        Assert.Null(IdToken.Check(none, JsonElement.Parse(co.Keys().ToJsonString()), expected).Claims);
        // Signed by a key nobody listed, under a listed key's id.
        using var stranger = RSA.Create(2048);
        Assert.Null(IdToken.Check(co.Mint(body, stranger), JsonElement.Parse(co.Keys().ToJsonString()), expected).Claims);
        // A changed body under the old signature.
        var parts = co.Mint(body).Split('.');
        body["aud"] = "someone-else";
        Assert.Null(IdToken.Check($"{parts[0]}.{FakeCompany.B64(Encoding.UTF8.GetBytes(body.ToJsonString()))}.{parts[2]}", JsonElement.Parse(co.Keys().ToJsonString()), expected).Claims);
    }

    [Fact]
    public async Task A_new_signing_key_is_fetched_once_when_a_token_names_it()
    {
        await On(MsSetup());
        co.Rotate();
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "awiles");
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/signin/company", Accepted)).StatusCode);
    }

    [Fact]
    public async Task Google_matches_by_email_the_first_time_then_by_its_own_id()
    {
        await On(GSetup(), "jreyes");
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/api/signin/company", Accepted)).StatusCode);
        // The email changed at Google: still jreyes, by Google's ID for the account.
        var again = Browser(new CookieContainer());
        await Round(again, "/api/signin/company/start", "jreyes", c => c["email"] = "jordan.reyes@amw.com");
        Assert.Equal("jreyes", (await Json(await again.PostAsJsonAsync("/api/signin/company", Accepted))).GetProperty("user").GetProperty("username").GetString());
        // Another Google account with jreyes's email gets nothing: jreyes already signs in with one.
        var other = Browser(new CookieContainer());
        await Round(other, "/api/signin/company/start", "jreyes", c => c["sub"] = "999999");
        Assert.Contains("another Google account", (await Json(await other.PostAsJsonAsync("/api/signin/company", Accepted))).GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("hd")]
    [InlineData("email_verified")]
    public async Task Google_only_takes_verified_accounts_in_the_workspace_domain(string wrong)
    {
        await On(GSetup(), "jreyes");
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes", c => { if (wrong == "hd") c["hd"] = "gmail.com"; else c["email_verified"] = false; });
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/signin/company", Accepted)).StatusCode);
    }

    [Fact]
    public async Task A_locked_account_stays_locked()
    {
        await On(MsSetup(), "jreyes");
        var locks = app.Services.GetRequiredService<SignInLocks>();
        var key = SignInLocks.Key(SignIn.Directory, "jreyes");
        for (var i = 0; i < 10; i++)
        {
            locks.Wrong(new WrongTry(key, "10.0.0.9") { IsKnown = true, Most = 3 });
        }
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        var r = await browser.PostAsJsonAsync("/api/signin/company", Accepted);
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.True((await Json(r)).GetProperty("locked").GetBoolean());
    }

    [Fact]
    public async Task Only_an_administrator_sets_it_up_or_turns_it_on()
    {
        await On(MsSetup(), "jreyes");

        // jreyes signs in (User only) and may not change it.
        var browser = Browser(new CookieContainer());
        await Round(browser, "/api/signin/company/start", "jreyes");
        (await browser.PostAsJsonAsync("/api/signin/company", Accepted)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/settings/signin/company/off", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsJsonAsync("/api/settings/signin/company/setup", GSetup())).StatusCode);
    }

    [Fact]
    public async Task A_setup_that_wont_do_is_refused_and_the_secret_is_kept_when_left_empty()
    {
        var admin = await Admin();
        var bad = await admin.PostAsJsonAsync("/api/settings/signin/company/setup", new { kind = "microsoft", tenant = "amw.com", clientId = MsClient, secret = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("tenant ID", (await Json(bad)).GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup(secret: null))).StatusCode);
        (await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup())).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/settings/signin/company/setup", MsSetup(secret: ""))).EnsureSuccessStatusCode();
        await Round(admin, "/api/signin/company/start?try=1", "awiles");
        Assert.Equal("s3cret~value", System.Web.HttpUtility.ParseQueryString(co.Forms.Last())["client_secret"]);
    }
}

// TestServer's SendAsync otherwise takes a request as one without a body.
internal sealed class HasBody : Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature
{
    public bool CanHaveBody => true;
}

/// <summary>Keeps cookies for a test browser (Path and expiry as a browser does), and doesn't follow redirects.</summary>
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

/// <summary>Microsoft's and Google's token and key addresses, as a test sees them: tokens signed with this key, holding what the test put in Next.</summary>
public sealed class FakeCompany : HttpMessageHandler
{
    private RSA key = RSA.Create(2048);
    private string kid = "k1";

    public JsonObject? Next { get; set; }

    /// <summary>Every form sent to a token address.</summary>
    public List<string> Forms { get; } = [];

    /// <summary>A new signing key under a new id, as the companies do now and then.</summary>
    public void Rotate()
    {
        key = RSA.Create(2048);
        kid = "k" + Guid.NewGuid().ToString("N")[..6];
    }

    public JsonObject Keys()
    {
        var p = key.ExportParameters(false);
        return new JsonObject { ["keys"] = new JsonArray(new JsonObject { ["kty"] = "RSA", ["kid"] = kid, ["use"] = "sig", ["n"] = B64(p.Modulus!), ["e"] = B64(p.Exponent!) }) };
    }

    public string Mint(JsonObject body, RSA? with = null)
    {
        var head = B64(Encoding.UTF8.GetBytes(new JsonObject { ["alg"] = "RS256", ["kid"] = kid, ["typ"] = "JWT" }.ToJsonString()));
        var payload = B64(Encoding.UTF8.GetBytes(body.ToJsonString()));
        var signature = (with ?? key).SignData(Encoding.ASCII.GetBytes(head + "." + payload), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{head}.{payload}.{B64(signature)}";
    }

    public static string B64(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var url = request.RequestUri!.ToString();
        if (url.EndsWith("/discovery/v2.0/keys", StringComparison.Ordinal) || url == "https://www.googleapis.com/oauth2/v3/certs")
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Keys().ToJsonString(), Encoding.UTF8, "application/json") };
        }
        if (url.EndsWith("/oauth2/v2.0/token", StringComparison.Ordinal) || url == "https://oauth2.googleapis.com/token")
        {
            var form = await request.Content!.ReadAsStringAsync(stop);
            lock (Forms)
            {
                Forms.Add(form);
            }
            var token = Next is null ? null : Mint(Next);
            return new HttpResponseMessage(token is null ? HttpStatusCode.BadRequest : HttpStatusCode.OK)
            {
                Content = new StringContent(token is null ? "{\"error\":\"invalid_grant\"}" : new JsonObject { ["id_token"] = token, ["token_type"] = "Bearer" }.ToJsonString(), Encoding.UTF8, "application/json"),
            };
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
