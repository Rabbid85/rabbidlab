using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Updater;

namespace RabbidLab.Tests;

public sealed class SignInTests : AppTests
{
    [Fact]
    public async Task Every_page_leads_to_the_sign_in_page_and_the_api_wants_a_sign_in()
    {
        var page = App.Page();

        var home = await page.GetAsync("/");
        var status = await page.GetAsync("/api/status");
        var health = await page.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.Redirect, home.StatusCode);
        Assert.Equal("/signin.html", home.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, status.StatusCode);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/signin.html").Status());
    }

    // a script's output is up to 64 KB, and with everything around it that's more than a form may be
    [Theory]
    [InlineData("/api/clients/jobs/done", 200 * 1024, false)]
    [InlineData("/api/clients/jobs/done", 3 * 1024 * 1024, true)]
    [InlineData("/api/clients/checkin", 200 * 1024, true)]
    public async Task A_client_may_send_a_long_job_result_and_other_requests_stay_small(string path, int bytes, bool isRefused)
    {
        var response = await App.CreateClient().PostAsync(path, new StringContent(new string(' ', bytes)));

        Assert.Equal(isRefused, response.StatusCode == HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task The_sign_in_page_sees_where_updating_stands_and_nothing_more()
    {
        var page = App.Page();

        var watch = await page.GetAsync("/api/update/watch?opened=true");
        using var said = JsonDocument.Parse(await watch.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, watch.StatusCode);
        Assert.True(said.RootElement.TryGetProperty("status", out _));
        Assert.False(said.RootElement.TryGetProperty("message", out _)); // why an update failed stays behind sign-in
        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/update").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await page.PostAsync("/api/update/check", null).Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await page.PostAsync("/api/update/install", null).Status());
    }

    [Fact]
    public async Task Local_setup_signs_in_and_only_happens_once()
    {
        var page = App.Page();

        var setup = await page.PostAsJsonAsync("/api/setup/local", new { username = "admin", password = "correct horse" });
        var status = await page.GetAsync("/api/status");
        var again = await App.Page().PostAsJsonAsync("/api/setup/local", new { username = "other", password = "another pass" });
        var home = await App.Page().GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("/signin.html", home.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_password_is_stored_only_as_a_hash()
    {
        await App.SignedIn("admin", "correct horse");

        var file = File.ReadAllText(Path.Combine(Data, "accounts.json"));

        Assert.DoesNotContain("correct horse", file);
        Assert.Contains("pbkdf2-sha256", file);
    }

    [Fact]
    public async Task A_short_password_is_refused()
    {
        var setup = await App.Page().PostAsJsonAsync("/api/setup/local", new { username = "admin", password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, setup.StatusCode);
        Assert.Contains("8 characters", await setup.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Sign_in_takes_the_right_password_only()
    {
        await App.SignedIn("admin", "correct horse");

        var wrong = await App.Page().PostAsJsonAsync("/api/signin", new { username = "admin", password = "wrong one" });
        App.Clock.Advance(TimeSpan.FromSeconds(3)); // a wrong password makes the name's next try wait
        var page = App.Page();
        var right = await page.PostAsJsonAsync("/api/signin", new { username = "ADMIN", password = "correct horse" });

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Without_keep_me_signed_in_the_session_ends_minutes_after_the_page_stops_checking_in()
    {
        var page = await App.SignedIn();

        // An open console checks in at least once a minute, so it stays signed in.
        foreach (var _ in Enumerable.Range(0, 10))
        {
            App.Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());
        }

        // Closed, or the browser kept the cookie: six minutes without a check-in ends it.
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

        // A cookie for this browser session only: no expiry date, so it goes when the browser closes.
        Assert.DoesNotContain(signedIn.Headers.GetValues("Set-Cookie"), c => c.Contains("expires=", StringComparison.OrdinalIgnoreCase));

        App.Clock.Advance(TimeSpan.FromMinutes(6)); // no page open
        Assert.Equal(HttpStatusCode.Unauthorized, await page.GetAsync("/api/status").Status());
    }

    private async Task<(int Status, string Body, string? Cookie)> From(string address, string method, string path, object? body = null,
        Dictionary<string, string>? headers = null, string? cookie = null)
    {
        var c = await App.Server.SendAsync(c =>
        {
            c.Request.Method = method;
            c.Request.Path = path;
            c.Request.Scheme = "http";
            c.Connection.RemoteIpAddress = IPAddress.Parse(address);
            c.Request.Headers["X-Rabbid-Lab"] = "1";
            foreach (var (k, v) in headers ?? [])
            {
                c.Request.Headers[k] = v;
            }

            if (cookie is not null)
            {
                c.Request.Headers.Cookie = cookie;
            }

            if (body is not null)
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                c.Request.ContentType = "application/json";
                c.Request.ContentLength = bytes.Length;
                c.Request.Body = new MemoryStream(bytes);
                c.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>(new HasBody());
            }
        });
        var said = await new StreamReader(c.Response.Body).ReadToEndAsync();
        var set = c.Response.Headers.SetCookie.FirstOrDefault(
            v => v?.StartsWith(RabbidLab.Server.SignIn.Cookie + "=", StringComparison.Ordinal) == true);
        return (c.Response.StatusCode, said, set?.Split(';')[0]);
    }

    // TestServer's SendAsync otherwise takes a request as one without a body.
    private sealed class HasBody : Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    [Fact]
    public async Task Over_plain_HTTP_from_another_computer_nobody_signs_in_unless_HTTPS_came_through_a_trusted_proxy()
    {
        await App.SignedIn();
        var me = new { username = "admin", password = "correct horse", local = true };

        var plain = await From("192.0.2.40", "POST", "/api/signin", me);
        var page = await From("192.0.2.40", "GET", "/api/signin");
        var here = await From("127.0.0.1", "POST", "/api/signin", me); // on the server itself: nothing crosses the network
        var proxied = await From("127.0.0.1", "POST", "/api/signin", me, new()
        {
            ["X-Forwarded-Proto"] = "https",
            ["X-Forwarded-For"] = "192.0.2.40",
        });

        // a proxy nobody trusts
        var claimed = await From("192.0.2.50", "POST", "/api/signin", me, new() { ["X-Forwarded-Proto"] = "https" });

        Assert.Equal(403, plain.Status);
        Assert.Contains("plain HTTP", plain.Body);
        Assert.Null(plain.Cookie);
        Assert.Contains("\"plain\":\"refused\"", page.Body);
        Assert.True(here.Status == 200, here.Body);
        Assert.Equal(200, proxied.Status);
        Assert.Equal(403, claimed.Status);
        Assert.Equal(
            403,
            (await From("192.0.2.40", "POST", "/api/setup/local", new { username = "x", password = "a long password" })).Status);

        // The password step on the server itself, then its MFA code: that's the session.
        var ticket = JsonDocument.Parse(here.Body).RootElement.Text("ticket");
        here = await From("127.0.0.1", "POST", "/api/signin/mfa", new { ticket, code = App.MfaCode("admin") });
        Assert.True(here.Status == 200, here.Body);

        // A session taken over to plain HTTP from another computer ends, here too.
        Assert.Equal(200, (await From("127.0.0.1", "GET", "/api/status", cookie: here.Cookie)).Status);
        Assert.Equal(401, (await From("192.0.2.40", "GET", "/api/status", cookie: here.Cookie)).Status);
        Assert.Equal(401, (await From("127.0.0.1", "GET", "/api/status", cookie: here.Cookie)).Status);
    }

    [Theory]
    [InlineData("192.0.2.40", false, false, true, "refused")]
    [InlineData("192.0.2.40", false, true, false, "allowed")] // AllowPlainHttp: let through, and the page warns
    [InlineData("192.0.2.40", true, false, false, null)]
    [InlineData("127.0.0.1", false, false, false, null)]
    [InlineData("::1", false, false, false, null)]
    [InlineData("::ffff:127.0.0.1", false, false, false, null)]
    public void Plain_HTTP_is_from_another_computer_without_HTTPS(string address, bool https, bool allowed, bool exposed, string? said)
    {
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AllowPlainHttp"] = allowed ? "true" : null }).Build();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(config)
                .BuildServiceProvider(),
        };
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        context.Request.Scheme = https ? "https" : "http";

        Assert.Equal(exposed, PlainHttp.Exposed(context));
        Assert.Equal(said, PlainHttp.Said(context));
    }

    [Fact]
    public async Task Closing_the_last_console_tab_ends_the_session_and_a_reload_or_another_tab_keeps_it()
    {
        var admin = await App.SignedIn();
        App.Services.GetRequiredService<SettingsStore>().Change(s => s.IdleMinutes = 0);
        async Task Tab(string id, bool gone) =>
            (await admin.PostAsJsonAsync("/api/sessions/tab", new { id, gone })).EnsureSuccessStatusCode();
        await Tab("a1", false);

        // A reload: the page goes, and the new one says it's open a moment later.
        await Tab("a1", true);
        App.Clock.Advance(TimeSpan.FromSeconds(1));
        await Tab("a2", false);
        App.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/status").Status());

        // Two tabs: one closes, the other keeps the session going.
        await Tab("b1", false);
        await Tab("a2", true);
        App.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/status").Status());

        // The last tab closes: a few seconds later the session is over, and reopening means signing in.
        await Tab("b1", true);
        App.Clock.Advance(TimeSpan.FromSeconds(6));
        Assert.Equal(HttpStatusCode.Unauthorized, await admin.GetAsync("/api/status").Status());
        Assert.DoesNotContain(
            App.Services.GetRequiredService<Sessions>().All(),
            s => s.Username == "admin" && s.LastSeen > App.Clock.GetUtcNow().AddSeconds(-30));
    }

    [Fact]
    public async Task A_failed_sign_in_is_logged_by_name_only_when_the_name_is_an_account_here()
    {
        await App.SignedIn();
        var page = App.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "wrong" });

        // the password in the username box
        await page.PostAsJsonAsync("/api/signin", new { username = "Hunter2-My-Password!", password = "" });

        // an administrator of this computer
        await page.PostAsJsonAsync("/api/signin", new { username = @".\localadmin", password = "wrong" });

        var log = File.ReadAllText(Path.Combine(Data, "activity.jsonl"));
        Assert.DoesNotContain("Hunter2", log);

        var failed = log.Split('\n').Where(l => l.Contains("signin.failed")).ToList();
        Assert.Equal(3, failed.Count);
        Assert.Contains("\"admin\"", failed[0]);
        Assert.Contains(RabbidLab.Server.SignIn.Unknown, failed[1]);
        Assert.Contains("localadmin", failed[2]);
    }

    [Fact]
    public async Task A_wrong_password_asks_Windows_about_the_name_whether_or_not_it_is_an_account_here()
    {
        await App.SignedIn();
        var page = App.Page();
        App.Windows.Rechecked.Clear();

        await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "wrong" });
        await page.PostAsJsonAsync("/api/signin", new { username = "nobody", password = "wrong" });

        // The same steps for both, so how long the answer takes doesn't say which names are accounts.
        Assert.Equal(["admin", "nobody"], App.Windows.Rechecked);
    }

    [Fact]
    public async Task A_failed_domain_sign_in_is_logged_by_name_only_for_an_account_that_has_signed_in_here()
    {
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });
        var page = App.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = "acole", password = "wrong" });
        await page.PostAsJsonAsync("/api/signin", new { username = "jreyes", password = "wrong" }); // in the domain, never signed in here
        await page.PostAsJsonAsync("/api/signin", new { username = @"CONTOSO\Hunter2-My-Password!", password = "x" });

        var failed = File.ReadAllText(Path.Combine(Data, "activity.jsonl")).Split('\n').Where(l => l.Contains("signin.failed")).ToList();
        Assert.Equal(3, failed.Count);
        Assert.Contains("acole", failed[0]);
        Assert.Contains(RabbidLab.Server.SignIn.Unknown, failed[1]);
        Assert.DoesNotContain("Hunter2", failed[2]);
    }

    [Fact]
    public async Task An_MFA_secret_being_set_up_is_kept_encrypted_until_its_first_code()
    {
        var admin = await App.SignedIn();

        // Moving to a new phone: off with the old app's code, then the new secret is a draft until its first code.
        await admin.PostAsJsonAsync("/api/mfa/off", new { code = App.MfaCode("admin") }).Ok();
        var secret = (await admin.PostAsJsonAsync("/api/mfa/setup", new { }).Json()).Text("secret");

        // What the server holds for the draft isn't the secret.
        var mfa = App.Services.GetRequiredService<Mfa>();
        var drafts = (System.Collections.IDictionary) typeof(Mfa)
            .GetField("drafts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(mfa)!;
        var held = drafts.Values.Cast<object>().Single().ToString()!;
        Assert.DoesNotContain(secret, held);

        // And it still turns on with a code from it.
        await admin.PostAsJsonAsync("/api/mfa/on", new { code = Totp.Code(secret, Totp.Step(App.Clock.GetUtcNow())) }).Ok();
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

        // A page left open asks every minute or so.
        async Task Open(int minutes)
        {
            for (var i = 0; i < minutes; i++)
            {
                App.Clock.Advance(TimeSpan.FromMinutes(1));
                await admin.GetAsync("/api/status");
                await user.GetAsync("/api/status");
            }
        }

        // The domain can't be asked: both go on as they were.
        App.Directory.Unreachable = true;
        await Open(6);
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync("/api/status").Status());
        Assert.Equal(HttpStatusCode.OK, await user.GetAsync("/api/status").Status());

        App.Directory.Unreachable = false;

        // jreyes is turned off in the domain; acole's password is reset. Each is signed out at the next check.
        App.Directory.Disabled.Add("jreyes");
        App.Directory.PasswordSet["acole"] = 200;
        await Open(6);
        Assert.Equal(HttpStatusCode.Unauthorized, await user.GetAsync("/api/status").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await admin.GetAsync("/api/status").Status());

        var log = File.ReadAllText(Path.Combine(Data, "activity.jsonl"));
        Assert.Contains("The account was disabled.", log);
        Assert.Contains("password was changed or reset", log);

        // Signing in again with the new password works.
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

    [Theory]
    [InlineData("https://lab.contoso.com/", true)]
    [InlineData("https://lab.contoso.com:8420/", false)] // http://lab.contoso.com would be sent to port 443, which may have nothing on it
    [InlineData("http://lab.contoso.com/", false)]
    [InlineData("https://localhost/", false)]
    [InlineData("https://192.0.2.40/", false)]
    public async Task HSTS_is_sent_only_over_HTTPS_on_port_443_by_a_name(string address, bool sent)
    {
        var page = App.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(address),
            AllowAutoRedirect = false,
        });
        var answer = await page.GetAsync("/api/health");
        Assert.Equal(sent, answer.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task The_sign_in_page_starts_an_update_only_when_one_is_waiting_to_install_by_itself()
    {
        var page = App.Page();

        var watch = await page.GetJson("/api/update/watch");
        var nothingWaiting = await page.PostAsync("/api/update/watch/install", null);
        var elsewhere = await App.CreateClient().PostAsync("/api/update/watch/install", null);

        Assert.False(watch.Is("installHere"));
        Assert.Equal(HttpStatusCode.Forbidden, nothingWaiting.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, elsewhere.StatusCode);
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
    public async Task Setup_needs_the_page_header()
    {
        var bare = App.CreateClient();

        var setup = await bare.PostAsJsonAsync("/api/setup/local", new { username = "admin", password = "correct horse" });

        Assert.Equal(HttpStatusCode.Forbidden, setup.StatusCode);
    }

    [Fact]
    public async Task Ten_wrong_passwords_and_it_waits()
    {
        await App.SignedIn();
        var page = App.Page();

        for (var i = 0; i < 10; i++)
        {
            await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "wrong " + i });
        }

        var next = await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" });

        Assert.Equal(HttpStatusCode.TooManyRequests, next.StatusCode);
    }

    [Fact]
    public async Task Sign_ins_that_work_use_up_none_of_the_tries_and_tries_at_the_same_moment_all_count()
    {
        await App.SignedIn();

        for (var i = 0; i < 12; i++)
        {
            Assert.Equal(
                HttpStatusCode.OK,
                await App.Page().PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" }).Status());
        }

        var page = App.Page();

        // Thirty different names, because tries for one name are checked one at a time (SignInLockTests). This tests the per-address limit.
        var together = await Task.WhenAll(Enumerable.Range(0, 30).Select(i => page.PostAsJsonAsync("/api/signin", new
        {
            username = "nobody" + i,
            password = "wrong " + i,
        })));

        Assert.Equal(10, together.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
        Assert.Equal(20, together.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public void A_limiter_gives_tries_back_and_forgets_addresses_it_has_nothing_on()
    {
        var clock = new FakeClock();
        var limiter = new Limiter(3, clock);

        Assert.True(limiter.Take("a") && limiter.Take("a") && limiter.Take("a"));
        Assert.False(limiter.Take("a"));
        Assert.True(limiter.Take("b")); // each address has its own

        limiter.GiveBack("a");
        Assert.True(limiter.Take("a"));

        limiter.GiveBack("b");
        Assert.Equal(1, limiter.Tracked); // b gave back all it took

        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.True(limiter.Take("c")); // a's tries ran out, so it's forgotten
        Assert.Equal(1, limiter.Tracked);
        Assert.True(limiter.Take("a"));
    }

    [Fact]
    public async Task A_very_long_username_or_request_is_refused_and_not_written_down()
    {
        await App.SignedIn();
        var name = new string('a', 300);

        var longName = await App.Page().PostAsJsonAsync("/api/signin", new { username = name, password = "whatever it is" });
        var large = await App.Page().PostAsync(
            "/api/signin",
            new StringContent(
                "{\"username\":\"" + new string('b', 100_000) + "\",\"password\":\"x\"}",
                System.Text.Encoding.UTF8,
                "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, longName.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
        Assert.DoesNotContain(name, File.ReadAllText(Path.Combine(Data, "activity.jsonl")));
    }

    [Fact]
    public async Task Only_a_signed_in_person_doing_something_holds_an_update_back()
    {
        var engine = App.Services.GetRequiredService<UpdateEngine>();
        var anyone = App.Page();

        // Anyone at all, such as an uptime monitor.
        await anyone.GetAsync("/api/health");
        await anyone.GetAsync("/api/signin");
        await anyone.GetAsync("/api/status");
        Assert.False(engine.InUseNow);

        // What an open page asks by itself.
        var admin = await App.SignedIn(confirmed: false);
        foreach (var poll in new[]
        {
            "/api/update",
            "/api/clients",
            "/api/sessions",
            "/api/links/states",
            "/api/clients/here",
            "/api/health",
            "/api/update/watch",
        })
        {
            Assert.Equal(HttpStatusCode.OK, await admin.GetAsync(poll).Status());
        }

        Assert.False(engine.InUseNow);

        await admin.GetAsync("/api/status");
        Assert.True(engine.InUseNow);
    }

    [Fact]
    public async Task The_sign_in_page_cannot_start_an_update_while_someone_is_working()
    {
        using var key = RSA.Create(2048);
        App.Services.GetRequiredService<UpdateOptions>().ReleasePublicKey = key.ExportSubjectPublicKeyInfoPem();
        var engine = App.Services.GetRequiredService<UpdateEngine>();
        var admin = await App.SignedIn();
        await admin.GetAsync("/api/status"); // someone is working
        var signature = Convert.ToBase64String(
            key.SignData(Release.Message("99.0.0", "ab12", 42, Product.Name), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        App.Updates.Offer = new UpdateOffer("99.0.0", 42, "ab12", "https://source.test/99.0.0", signature);
        for (var i = 0; i < 100 && (await engine.TryNow(CancellationToken.None)).Status != UpdateStatus.Available; i++)
        {
            await Task.Delay(20); // the engine's own look was under way
        }

        var watch = await App.Page().GetJson("/api/update/watch");
        var install = await App.Page().PostAsync("/api/update/watch/install", null);

        Assert.Equal(UpdateStatus.Available, engine.State.Status); // ready, and waiting for whoever is working
        Assert.Equal("99.0.0", watch.Text("available"));
        Assert.False(watch.Is("installHere"));
        Assert.Equal(HttpStatusCode.Forbidden, install.StatusCode);
        Assert.Equal(UpdateStatus.Available, engine.State.Status);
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

        // Kept open and in use for a week: as if they had signed in eight days ago.
        foreach (var session in App.Services.GetRequiredService<Sessions>().All())
        {
            session.Started -= TimeSpan.FromDays(8);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await domain.GetAsync("/api/status").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await windows.GetAsync("/api/status").Status());

        // Rabbid Lab's own account: its password is checked here
        Assert.Equal(HttpStatusCode.OK, await local.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task An_unreadable_accounts_file_never_opens_setup_again()
    {
        await App.SignedIn();
        App.Dispose();
        File.WriteAllText(Path.Combine(Data, "accounts.json"), "{ \"local\": [ {");
        File.Delete(Path.Combine(Data, "accounts.json.bak"));

        using var again = new TestApp(Data);
        var page = again.Page();
        var info = await page.GetJson("/api/signin");
        var setup = await page.PostAsJsonAsync("/api/setup/local", new { username = "intruder", password = "another pass" });
        var gone = await page.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" });

        // --add-admin, on the server itself, is the way back in.
        again.Services.GetRequiredService<Accounts>().AddAdmin("rescue", "rescue pass");
        again.Services.GetRequiredService<Roles>().Grant(Roles.Admin, new Member { Kind = Member.Local, Name = "rescue" });
        var rescued = await page.PostAsJsonAsync("/api/signin", new { username = "rescue", password = "rescue pass" });

        Assert.True(info.Is("setUp"));
        Assert.Equal(HttpStatusCode.Conflict, setup.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, gone.StatusCode);
        Assert.Equal(HttpStatusCode.OK, rescued.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/activity").Status()); // an administrator
    }

    [Fact]
    public async Task Directory_setup_signs_in_whoever_set_it_up()
    {
        var page = App.Page();

        var setup = await page.PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = @"CONTOSO\acole",
            password = "domain pass",
        });

        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Directory_users_sign_in_once_it_is_set_up()
    {
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });
        var page = App.Page();

        var wrong = await page.PostAsJsonAsync("/api/signin", new { username = "acole", password = "nope" });
        App.Clock.Advance(TimeSpan.FromSeconds(3)); // a wrong password makes the name's next try wait
        var right = await page.PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" });
        var me = await page.GetJson("/api/signin");

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal("Avery Cole", me.GetProperty("user").Text("name"));
        Assert.Equal("contoso.com", me.Text("domain"));
        Assert.Equal("contoso.com", me.GetProperty("user").Text("domain"));
        Assert.Equal("dc01.contoso.com", me.GetProperty("user").Text("server")); // the controller that checked the password
    }

    [Fact]
    public async Task A_domain_contoso_com_trusts_signs_in_and_any_other_is_refused()
    {
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });
        var page = App.Page();

        var domains = await page.GetJson("/api/signin/domains");
        var theirs = await page.GetAsync("/api/signin/controllers?domain=lab.contoso.com");
        var stranger = await page.GetAsync("/api/signin/controllers?domain=evil.example");
        var refused = await page.PostAsJsonAsync("/api/signin", new
        {
            username = "acole",
            password = "domain pass",
            domain = "evil.example",
        });
        var askedFor = App.Directory.LastDomain;
        var trusted = await page.PostAsJsonAsync("/api/signin", new
        {
            username = "acole",
            password = "domain pass",
            domain = "lab.contoso.com",
        });
        var me = await page.GetJson("/api/signin");

        Assert.Equal(new[] { "contoso.com", "lab.contoso.com" }, domains.Items("domains").Select(d => d.GetString()!));
        Assert.Equal("LAB", domains.GetProperty("shortNames").Text("lab.contoso.com")); // what the page reads LAB\name by
        Assert.Equal(HttpStatusCode.OK, theirs.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, stranger.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("contoso.com", askedFor); // the stranger's domain never saw the password
        Assert.Equal(HttpStatusCode.OK, trusted.StatusCode);
        Assert.Equal("lab.contoso.com", App.Directory.LastDomain);
        Assert.Equal("acole@lab.contoso.com", me.GetProperty("user").Text("username"));
        Assert.Equal("lab.contoso.com", me.GetProperty("user").Text("domain"));
        Assert.Equal("dc1.lab.contoso.com", me.GetProperty("user").Text("server"));
    }

    [Fact]
    public async Task Directory_setup_without_a_group_lets_in_anyone_in_the_domain()
    {
        var setup = await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });

        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        Assert.Contains("\"group\": \"\"", File.ReadAllText(Path.Combine(Data, "accounts.json")));
    }

    [Fact]
    public async Task Setup_offers_the_domains_and_their_controllers()
    {
        var page = App.Page();

        var domains = await page.GetJson("/api/setup/directory/domains");
        var controllers = await page.GetJson("/api/setup/directory/controllers?domain=contoso.com");

        Assert.Equal("contoso.com", domains.GetProperty("domains")[0].GetString());
        Assert.Equal("dc01.contoso.com", controllers.GetProperty("controllers")[0].Text("name"));
        Assert.True(controllers.GetProperty("controllers")[0].Is("online"));
    }

    [Fact]
    public async Task Automatic_uses_the_quickest_controller_that_answers()
    {
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });

        Assert.Equal("dc01.contoso.com", App.Directory.LastHost);
    }

    [Fact]
    public async Task A_chosen_controller_is_kept_and_used_to_sign_in()
    {
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            server = "dc02.contoso.com",
            username = "acole",
            password = "domain pass",
        });

        await App.Page().PostAsJsonAsync("/api/signin", new { username = "acole", password = "domain pass" });

        Assert.Equal("dc02.contoso.com", App.Directory.LastHost);
        Assert.Contains("dc02.contoso.com", File.ReadAllText(Path.Combine(Data, "accounts.json")));
    }

    [Fact]
    public async Task Sign_in_shows_the_domain_and_its_controllers_once_set_up()
    {
        var before = await App.Page().GetAsync("/api/signin/controllers");
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });

        var page = App.Page();
        var info = await page.GetJson("/api/signin");
        var controllers = await page.GetJson("/api/signin/controllers");

        Assert.Equal(HttpStatusCode.NotFound, before.StatusCode);
        Assert.Equal("contoso.com", info.Text("domain"));
        Assert.Equal(JsonValueKind.Null, info.GetProperty("server").ValueKind);
        Assert.Equal("dc01.contoso.com", controllers.GetProperty("controllers")[0].Text("name"));
    }

    [Fact]
    public async Task Dot_backslash_signs_in_a_local_account_when_the_domain_is_set_up()
    {
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });
        App.Services.GetRequiredService<Accounts>().AddAdmin("rescue", "rescue pass");

        var local = await App.Page().PostAsJsonAsync("/api/signin", new { username = @".\rescue", password = "rescue pass" });
        var slash = await App.Page().PostAsJsonAsync("/api/signin", new { username = "./rescue", password = "rescue pass" });
        var plain = await App.Page().PostAsJsonAsync("/api/signin", new { username = "rescue", password = "rescue pass" });

        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
        Assert.Equal(HttpStatusCode.OK, slash.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, plain.StatusCode); // a plain name is the domain's
    }

    [Fact]
    public async Task A_computer_administrator_signs_in_with_dot_backslash()
    {
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });
        var page = App.Page();

        var wrong = await App.Page().PostAsJsonAsync("/api/signin", new { username = @".\localadmin", password = "nope" });
        App.Clock.Advance(TimeSpan.FromSeconds(3)); // a wrong password makes the name's next try wait
        var right = await page.PostAsJsonAsync("/api/signin", new { username = @".\localadmin", password = "windows pass" });
        var me = await page.GetJson("/api/signin");

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Contains("incorrect", await wrong.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal("windows", me.GetProperty("user").Text("source"));
        Assert.Equal(HttpStatusCode.OK, await page.GetAsync("/api/status").Status());
    }

    [Fact]
    public async Task Sign_in_only_uses_a_domain_controller_dns_lists()
    {
        await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });

        var elsewhere = await App.Page().PostAsJsonAsync("/api/signin", new
        {
            username = "acole",
            password = "domain pass",
            server = "ldap.example.com",
        });
        var listed = await App.Page().PostAsJsonAsync("/api/signin", new
        {
            username = "acole",
            password = "domain pass",
            server = "dc02.contoso.com",
        });

        Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Equal("dc02.contoso.com", App.Directory.LastHost);
    }

    [Fact]
    public async Task An_unreachable_domain_says_why()
    {
        App.Directory.Problem = "contoso.com wasn't found. Check the domain name.";

        var setup = await App.Page().PostAsJsonAsync("/api/setup/directory", new
        {
            domain = "contoso.com",
            username = "acole",
            password = "domain pass",
        });

        Assert.Equal(HttpStatusCode.BadRequest, setup.StatusCode);
        Assert.Contains("wasn't found", await setup.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Setting_up_from_another_computer_takes_the_setup_code_and_the_server_itself_needs_none()
    {
        // Another computer over HTTPS, as a proxy this server trusts passes it on.
        static Dictionary<string, string> Https(string? code = null)
        {
            var headers = new Dictionary<string, string> { ["X-Forwarded-Proto"] = "https", ["X-Forwarded-For"] = "192.0.2.40" };
            if (code is not null)
            {
                headers[SetupCode.Header] = code;
            }

            return headers;
        }

        var me = new { username = "admin", password = "correct horse" };
        var code = App.Services.GetRequiredService<SetupCode>().Current()!;

        var page = await From("127.0.0.1", "GET", "/api/signin", headers: Https());
        var here = await From("127.0.0.1", "GET", "/api/signin");
        var none = await From("127.0.0.1", "POST", "/api/setup/local", me, Https());
        var wrong = await From("127.0.0.1", "POST", "/api/setup/local", me, Https("AAAA-BBBB-CCCC"));
        var domains = await From("127.0.0.1", "GET", "/api/setup/directory/domains", headers: Https());
        var taken = await From("127.0.0.1", "POST", "/api/setup/code", new { }, Https(code.ToLowerInvariant().Replace("-", " ")));

        // Another site's page sent to this server by the server's own browser: its address, but not its name.
        var rebound = await From("127.0.0.1", "POST", "/api/setup/local", me, new() { ["Host"] = "evil.example" });

        Assert.Matches("^[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$", code);
        Assert.Equal(code, File.ReadAllText(Path.Combine(Data, SetupCode.FileName)));
        Assert.Contains("\"setupCode\":true", page.Body);
        Assert.DoesNotContain("\"thisDomain\":\"", page.Body);
        Assert.Contains("\"setupCode\":false", here.Body);
        Assert.Equal(403, none.Status);
        Assert.Contains("Enter the setup code", none.Body);
        Assert.Equal(403, wrong.Status);
        Assert.Equal(403, domains.Status);
        Assert.True(taken.Status == 200, taken.Body);
        Assert.Equal(403, rebound.Status);

        var made = await From("127.0.0.1", "POST", "/api/setup/local", me, Https(code));
        Assert.True(made.Status == 200, made.Body);
        Assert.Contains("\"mfa\":\"setup\"", made.Body);

        // Set up: the code is gone, and nothing can be set up again with it.
        Assert.False(File.Exists(Path.Combine(Data, SetupCode.FileName)));
        Assert.Null(App.Services.GetRequiredService<SetupCode>().Current());
        Assert.Equal(
            409,
            (await From("127.0.0.1", "POST", "/api/setup/local", new { username = "other", password = "a long password" }, Https(code))).Status);
    }

    [Fact]
    public void The_setup_code_is_there_even_when_its_file_cannot_be_read()
    {
        var services = App.Services;
        using var held = File.Open(Path.Combine(Data, SetupCode.FileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var setup = new SetupCode(services.GetRequiredService<DataFolder>(), services.GetRequiredService<Accounts>(), App.Clock);

        Assert.NotNull(setup.Current());
        Assert.Equal(setup.Current(), setup.Current());
    }

    [Theory]
    [InlineData("127.0.0.1", "localhost", null, null, 0, false, true)]
    [InlineData("::1", "[::1]:8420", null, null, 8420, false, true)]
    [InlineData("::ffff:127.0.0.1", "127.0.0.1:8420", null, null, 8420, false, true)]
    [InlineData("192.0.2.40", "localhost", null, null, 0, false, false)] // another computer
    // a proxy that keeps the name people typed, or another site's page
    [InlineData("127.0.0.1", "lab.example.com", null, null, 0, false, false)]
    [InlineData("127.0.0.1", "localhost:8443", null, null, 8420, false, false)] // a forwarder listening on another port
    [InlineData("127.0.0.1", "localhost", "Via", null, 0, false, false)] // passed on by a proxy
    [InlineData("127.0.0.1", "localhost", "CF-Connecting-IP", null, 0, false, false)] // or a tunnel
    [InlineData("127.0.0.1", "localhost", "X-Original-For", null, 0, false, false)] // forwarded headers this server already took
    [InlineData("127.0.0.1", "localhost", null, "HTTP/1.0", 0, false, false)] // nginx as it comes
    [InlineData("127.0.0.1", "localhost", null, null, 0, true, false)] // Proxy:SameComputer
    public void A_browser_on_the_server_itself_is_told_from_a_proxy_on_the_same_computer(
        string address,
        string host,
        string? header,
        string? protocol,
        int port,
        bool same,
        bool here)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Proxy:SameComputer"] = same ? "true" : null,
        }).Build();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<IConfiguration>(config).BuildServiceProvider(),
        };
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        context.Connection.LocalPort = port;
        context.Request.Host = new Microsoft.AspNetCore.Http.HostString(host);
        context.Request.Protocol = protocol ?? "HTTP/1.1";
        if (header is not null)
        {
            context.Request.Headers[header] = "1";
        }

        Assert.Equal(here, AtServer.Here(context));
        Assert.Equal(here, AtServer.Setup(context));
    }

    [Fact]
    public void A_password_hashed_with_fewer_rounds_still_signs_in_and_is_hashed_again()
    {
        // accounts.json as a version before the rounds went up left it: 210,000.
        var file = Path.Combine(Data, "accounts.json");
        var salt = RandomNumberGenerator.GetBytes(16);
        var old = $"pbkdf2-sha256:210000:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2("correct horse", salt, 210_000, HashAlgorithmName.SHA256, 32))}";
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            local = new[] { new { username = "admin", hash = old, role = "admin", stamp = "AB12", created = DateTime.UtcNow } },
            hasRoles = true,
        }));
        var accounts = App.Services.GetRequiredService<Accounts>();

        Assert.Null(accounts.Check("admin", "wrong horse"));
        Assert.Contains(":210000:", File.ReadAllText(file));
        Assert.NotNull(accounts.Check("admin", "correct horse"));
        Assert.Contains("pbkdf2-sha256:600000:", File.ReadAllText(file));
        Assert.DoesNotContain(":210000:", File.ReadAllText(file));
        Assert.NotNull(accounts.Check("admin", "correct horse"));
        Assert.Null(accounts.Check("admin", "wrong horse"));
        Assert.Equal("AB12", accounts.Find("admin")!.Stamp); // the same password: its sessions stay
    }

    [Theory]
    [InlineData("admin", "correct horse", null)]
    [InlineData("admin", "hunter2", "at least 8")]
    [InlineData("admin", "Password123", "too easy to guess")]
    [InlineData("admin", "12345678", "too easy to guess")]
    [InlineData("admin", "zzzzzzzzzz", "too easy to guess")]
    [InlineData("frontdesk", "FrontDesk", "too easy to guess")] // its own username
    public void A_password_everyone_tries_first_is_not_taken(string username, string password, string? why)
    {
        var problem = Accounts.Problem(username, password);

        Assert.True(why is null ? problem is null : problem?.Contains(why) == true, problem);
        Assert.Equal(problem, Accounts.Weak(username, password));
    }
}
