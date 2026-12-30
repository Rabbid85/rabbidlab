using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>signing in from another computer, over plain HTTP and through a proxy</summary>
public sealed class SignInNetworkTests : AppTests
{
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

    // a test server says a request has no body unless told otherwise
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

        var ticket = JsonDocument.Parse(here.Body).RootElement.Text("ticket");
        here = await From("127.0.0.1", "POST", "/api/signin/mfa", new { ticket, code = App.MfaCode("admin") });
        Assert.True(here.Status == 200, here.Body);

        // a session taken over to plain HTTP ends, here too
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
    public async Task Setting_up_from_another_computer_takes_the_setup_code_and_the_server_itself_needs_none()
    {
        // another computer over HTTPS, passed on by a proxy we trust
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

        // another site's page in the server's own browser has its address but not its name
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

        Assert.False(File.Exists(Path.Combine(Data, SetupCode.FileName)));
        Assert.Null(App.Services.GetRequiredService<SetupCode>().Current());
        var other = new { username = "other", password = "a long password" };
        Assert.Equal(409, (await From("127.0.0.1", "POST", "/api/setup/local", other, Https(code))).Status);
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
}
