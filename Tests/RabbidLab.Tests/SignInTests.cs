using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>local accounts, their passwords and what a wrong one leads to</summary>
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

        // both take the same steps, or the time it takes would say which names exist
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

        // a new phone, the old app's code and then a draft until its first code
        await admin.PostAsJsonAsync("/api/mfa/off", new { code = App.MfaCode("admin") }).Ok();
        var secret = (await admin.PostAsJsonAsync("/api/mfa/setup", new { }).Json()).Text("secret");

        var mfa = App.Services.GetRequiredService<Mfa>();
        var drafts = (System.Collections.IDictionary) typeof(Mfa)
            .GetField("drafts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(mfa)!;
        var held = drafts.Values.Cast<object>().Single().ToString()!;
        Assert.DoesNotContain(secret, held);

        await admin.PostAsJsonAsync("/api/mfa/on", new { code = Totp.Code(secret, Totp.Step(App.Clock.GetUtcNow())) }).Ok();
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

        // thirty names, tries for one name are checked one at a time and this is the limit per address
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

        // --add-admin on the server itself is the way back in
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
    public void A_password_hashed_with_fewer_rounds_still_signs_in_and_is_hashed_again()
    {
        // saved before the rounds went up, 210,000
        var file = Path.Combine(Data, "accounts.json");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2("correct horse", salt, 210_000, HashAlgorithmName.SHA256, 32);
        var old = $"pbkdf2-sha256:210000:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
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
