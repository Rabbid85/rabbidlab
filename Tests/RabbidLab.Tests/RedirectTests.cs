using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class RedirectTests
{
    private static Redirect.Plan? Plan(int port)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Redirect:Port"] = port.ToString();
        builder.Configuration["Kestrel:Endpoints:Console:Url"] = "https://*:8420";
        return builder.AddRedirectPort();
    }

    [Fact]
    public void A_port_another_program_listens_on_is_taken()
    {
        // How another console's redirect holds the port: one IPv6 socket that takes IPv4 too.
        using var other = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { DualMode = true };
        other.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));

        var plan = Plan(((IPEndPoint) other.LocalEndPoint!).Port);

        Assert.NotNull(plan);
        Assert.True(plan.Taken);
    }

    [Fact]
    public void A_free_port_is_used()
    {
        int port;
        using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
        {
            probe.Bind(new IPEndPoint(IPAddress.Any, 0));
            port = ((IPEndPoint) probe.LocalEndPoint!).Port;
        }

        var plan = Plan(port);

        Assert.NotNull(plan);
        Assert.False(plan.Taken);
    }

    [Fact]
    public async Task The_redirect_listens_on_the_port_it_found_free_and_sends_requests_on()
    {
        int port;
        using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
        {
            probe.Bind(new IPEndPoint(IPAddress.Any, 0));
            port = ((IPEndPoint) probe.LocalEndPoint!).Port;
        }

        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Redirect:Port"] = port.ToString();
        builder.Configuration["Kestrel:Endpoints:Console:Url"] = "http://127.0.0.1:0";
        var plan = builder.AddRedirectPort();

        // The port is held from here on: nothing else can take it before the server listens on it.
        using (var other = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp) { DualMode = true })
        {
            Assert.Throws<SocketException>(() => other.Bind(new IPEndPoint(IPAddress.IPv6Any, port)));
        }

        builder.ListenHereOnly();
        await using var app = builder.Build();
        app.UseRedirectPort(plan);
        await app.StartAsync();
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });

        var sent = await http.GetAsync($"http://127.0.0.1:{port}/links?x=1");

        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        Assert.Equal("http://127.0.0.1:0/links?x=1", sent.Headers.Location?.OriginalString);

        await app.StopAsync();
    }

    [Fact]
    public void A_shared_port_80_asks_only_for_the_consoles_own_names()
    {
        var names = Redirect.OwnNames(
            "HelpDesk",
            [
                "lab",
                "lab.contoso.com",
                "helpdesk",
                "SRV01-VM-GEN-01",
                "srv01-vm-gen-01.contoso.com",
                "172.16.30.7",
                "localhost",
                "bad name",
            ],
            "SRV01-VM-GEN-01",
            "contoso.com");

        Assert.Equal(["helpdesk", "helpdesk.contoso.com", "lab", "lab.contoso.com"], names);
    }

    [Fact]
    public void The_redirect_keeps_the_name_and_drops_a_default_port()
    {
        Assert.Equal(
            "https://helpdesk:8420/links?x=1",
            Redirect.Target(new Redirect.Plan(80, "https", 8420, true), "helpdesk", "/links?x=1"));
        Assert.Equal("https://helpdesk/", Redirect.Target(new Redirect.Plan(80, "https", 443, true), "helpdesk", "/"));
    }
}
