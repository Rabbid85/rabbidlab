using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ConsoleNamesTests : AppTests
{
    [Fact]
    public async Task A_name_added_with_dns_gets_its_alias_and_a_certificate_and_is_listed()
    {
        var admin = await App.SignedIn();

        var added = await admin.PostAsJsonAsync("/api/console/names", new
        {
            name = "Lab",
            dns = true,
            username = @"CONTOSO\acole",
            password = "right",
        });
        var page = await admin.GetJson("/api/console");
        var urls = page.Items("addresses").Select(a => a.Text("url")).ToList();

        added.EnsureSuccessStatusCode();
        Assert.Equal(["lab.contoso.com"], App.Dns.Added);
        Assert.Equal(["lab", "lab.contoso.com"], App.Named.Made.Single());
        Assert.Contains(urls, u => u!.Contains("//lab:"));
        Assert.Contains(urls, u => u!.Contains("//lab.contoso.com:"));
        Assert.Equal("lab", page.GetProperty("addresses")[0].Text("name"));
        Assert.Contains("Alias added in DNS", await added.Content.ReadAsStringAsync());
        Assert.Equal("contoso.com", page.Text("domain"));
    }

    [Fact]
    public async Task A_name_dns_has_for_something_else_is_not_added_or_changed()
    {
        var admin = await App.SignedIn();
        App.Dns.Records["nas.contoso.com"] = [new() { Type = "A", Data = "192.0.2.50" }];

        var taken = await admin.PostAsJsonAsync("/api/console/names", new
        {
            name = "nas",
            dns = true,
            username = @"CONTOSO\acole",
            password = "right",
        });
        var check = await admin.PostAsJsonAsync("/api/console/names/check", new
        {
            name = "nas",
            username = @"CONTOSO\acole",
            password = "right",
        }).Json();

        Assert.Equal(HttpStatusCode.BadRequest, taken.StatusCode);
        Assert.Contains("192.0.2.50", await taken.Content.ReadAsStringAsync());
        Assert.False(check.Is("ok"));
        Assert.Empty(App.Dns.Added);
        Assert.Empty(App.Named.Made);
    }

    [Fact]
    public async Task Dns_needs_an_account_and_a_domain_and_says_when_the_password_is_wrong()
    {
        var admin = await App.SignedIn();

        var noAccount = await admin.PostAsJsonAsync("/api/console/names", new { name = "lab", dns = true });
        var wrong = await admin.PostAsJsonAsync("/api/console/names", new
        {
            name = "lab",
            dns = true,
            username = @"CONTOSO\acole",
            password = "wrong",
        });
        App.Dns.Domain = null;
        var noDomain = await admin.PostAsJsonAsync("/api/console/names", new
        {
            name = "lab",
            dns = true,
            username = @"CONTOSO\acole",
            password = "right",
        });
        var onItsOwn = await admin.PostAsJsonAsync("/api/console/names", new { name = "lab.home.arpa" });

        Assert.Equal(HttpStatusCode.BadRequest, noAccount.StatusCode);
        Assert.Contains("password is wrong", await wrong.Content.ReadAsStringAsync());
        Assert.Contains("not joined to a domain", await noDomain.Content.ReadAsStringAsync());

        onItsOwn.EnsureSuccessStatusCode();
        Assert.Contains("does not resolve yet", await onItsOwn.Content.ReadAsStringAsync());
        Assert.Equal(["lab.home.arpa"], App.Named.Made.Single());
    }

    [Fact]
    public async Task Removing_a_name_takes_its_alias_out_and_makes_the_certificate_again_without_it()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/console/names", new
        {
            name = "lab",
            dns = true,
            username = @"CONTOSO\acole",
            password = "right",
        }).Ok();
        await admin.PostAsJsonAsync("/api/console/names", new { name = "monitor" }).Ok();

        var noAccount = await admin.PostAsJsonAsync("/api/console/names/remove", new { name = "lab", dns = true });
        await admin.PostAsJsonAsync("/api/console/names/remove", new
        {
            name = "lab",
            dns = true,
            username = @"CONTOSO\acole",
            password = "right",
        }).Ok();
        await admin.PostAsJsonAsync("/api/console/names/remove", new { name = "monitor" }).Ok();

        Assert.Equal(HttpStatusCode.BadRequest, noAccount.StatusCode);
        Assert.Equal(["lab.contoso.com in contoso.com on dc01.contoso.com to server1.contoso.com"], App.Dns.Removed);
        Assert.Equal(["monitor", "monitor.contoso.com"], App.Named.Made[^2]);
        Assert.Empty(App.Named.Made[^1]);
        Assert.Null(App.Named.Current);
    }

    [Fact]
    public async Task Setups_host_name_can_be_removed_with_its_alias_and_this_computers_addresses_only_come_off_the_list()
    {
        var admin = await App.SignedIn();
        App.Install.Saved = "homelab";
        App.Install.SavedAlias = new DnsAlias("homelab.contoso.com", "contoso.com", "dc01.contoso.com", "server1.contoso.com");
        var before = await admin.GetJson("/api/console");
        var hosts = before.Items("addresses").Select(a => new Uri(a.Text("url")).Host).ToList();

        var removed = await admin.PostAsJsonAsync("/api/console/names/remove", new
        {
            name = "homelab",
            dns = true,
            username = @"CONTOSO\acole",
            password = "right",
        });
        await admin.PostAsJsonAsync("/api/console/names/hide", new { name = Environment.MachineName }).Ok();
        var after = await admin.GetJson("/api/console");
        var left = after.Items("addresses").Select(a => new Uri(a.Text("url")).Host).ToList();
        await admin.PostAsJsonAsync("/api/console/names/show", new { }).Ok();
        var back = await admin.GetJson("/api/console");

        Assert.Contains("homelab", hosts);
        Assert.Equal("homelab", before.Items("addresses").First(a => a.Text("url").Contains("//homelab:")).Text("name"));

        removed.EnsureSuccessStatusCode();
        Assert.Equal(["homelab.contoso.com in contoso.com on dc01.contoso.com to server1.contoso.com"], App.Dns.Removed);
        Assert.Null(App.Install.Name());
        Assert.Null(App.Install.Alias());
        Assert.DoesNotContain("homelab", left);
        Assert.DoesNotContain(Environment.MachineName.ToLowerInvariant(), left);
        Assert.Single(after.Items("hidden"));
        Assert.Contains(back.Items("addresses"), a => new Uri(a.Text("url")).Host == Environment.MachineName.ToLowerInvariant());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task Removing_no_address_from_the_list_is_refused_and_not_logged(string? name)
    {
        var admin = await App.SignedIn();

        var refused = await admin.PostAsJsonAsync("/api/console/names/hide", new { name });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        var log = await admin.GetStringAsync("/api/activity");
        Assert.DoesNotContain("console.name.hide", log);
    }

    [Theory]
    [InlineData("lab_1", "letters, numbers and hyphens")]
    [InlineData("-lab", "letters, numbers and hyphens")]
    [InlineData("localhost", "this computer's own names")]
    [InlineData("server1.contoso.com", "this computer's own names")]
    public async Task Names_that_cant_be_used_are_refused(string name, string said)
    {
        var admin = await App.SignedIn();

        var refused = await admin.PostAsJsonAsync("/api/console/names", new { name });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains(said, await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_name_is_added_once()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/console/names", new { name = "lab" }).Ok();

        var again = await admin.PostAsJsonAsync("/api/console/names", new { name = "lab.contoso.com" });
        var look = await admin.PostAsJsonAsync("/api/console/names/look", new { name = "LAB" }).Json();

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("already in the list", look.Text("problem"));
    }

    [Fact]
    public async Task The_console_shows_an_added_name_its_certificate_and_everyone_else_its_own()
    {
        using var own = Certificate("CN=Rabbid Lab test", "localhost");
        using var named = Certificate("CN=Console addresses", "lab.test");
        var pfx = Path.Combine(Data, "own.pfx");
        await File.WriteAllBytesAsync(pfx, own.Export(X509ContentType.Pfx, "pw"));
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Kestrel:Endpoints:Console:Url"] = "https://127.0.0.1:0",
            ["Kestrel:Endpoints:Console:Certificate:Path"] = pfx,
            ["Kestrel:Endpoints:Console:Certificate:Password"] = "pw",
        });
        builder.WebHost.ServeNames(name => name == "lab.test" ? named : null);
        await using var server = builder.Build();
        server.MapGet("/", () => "ok");
        await server.StartAsync();
        var port = new Uri(server.Urls.First()).Port;

        Assert.Equal(named.Thumbprint, await Served(port, "lab.test"));
        Assert.Equal(own.Thumbprint, await Served(port, "localhost"));

        await server.StopAsync();
    }

    // A self-signed certificate for a name, with a key Windows can serve it with.
    private static X509Certificate2 Certificate(string subject, string name)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(name);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var made = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx, ""), "", X509KeyStorageFlags.Exportable);
    }

    // The certificate the console shows a browser that asks for this name.
    private static async Task<string> Served(int port, string name)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port);
        await using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = name });
        return X509CertificateLoader.LoadCertificate(ssl.RemoteCertificate!.GetRawCertData()).Thumbprint;
    }
}
