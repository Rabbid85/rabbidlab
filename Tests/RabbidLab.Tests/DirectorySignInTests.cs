using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>signing in with Active Directory or a Windows account</summary>
public sealed class DirectorySignInTests : AppTests
{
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

        Assert.Equal(new[] { "contoso.com", "lab.contoso.com" }, domains.Texts("domains"));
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
}
