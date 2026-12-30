using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

public sealed class WakeTests : AppTests
{
    private static object Card(string mac, string ip) => new
    {
        nics = new[] { new { name = "Ethernet", mac, kind = "wired", ip, prefix = 24, up = true, wake = true } },
    };

    private static async Task<List<JsonElement>> Wake(HttpClient admin, params string[] clients)
    {
        var woken = await admin.PostAsJsonAsync("/api/devices/wake", new { clients }).Json();
        return woken.Items("results");
    }

    [Fact]
    public void The_magic_packet_is_six_FFs_then_the_MAC_sixteen_times()
    {
        var mac = WakeOnLan.Mac("aa-bb-cc-65-16-51")!;
        Assert.Equal("AA:BB:CC:65:16:51", WakeOnLan.Text(mac));
        Assert.Equal(mac, WakeOnLan.Mac("AABBCC651651"));
        Assert.Null(WakeOnLan.Mac("00:00:00:00:00:00"));
        Assert.Null(WakeOnLan.Mac("AA:BB:CC:65:16"));

        var packet = WakeOnLan.Packet(mac);
        Assert.Equal(102, packet.Length);
        Assert.All(packet.Take(6), b => Assert.Equal(0xFF, b));
        Assert.Equal(mac, packet.Skip(96).ToArray());
        Assert.Equal("192.0.2.255", WakeOnLan.Broadcast(IPAddress.Parse("192.0.2.28"), 24)!.ToString());
        Assert.Equal("10.1.7.255", WakeOnLan.Broadcast(IPAddress.Parse("10.1.5.9"), 22)!.ToString());
        Assert.Equal("10.1.4.0/22", WakeOnLan.Network(IPAddress.Parse("10.1.5.9"), 22));
        Assert.True(WakeOnLan.SameNetwork(IPAddress.Parse("192.0.2.10"), IPAddress.Parse("192.0.2.186"), 24));
        Assert.False(WakeOnLan.SameNetwork(IPAddress.Parse("192.0.2.10"), IPAddress.Parse("198.51.100.20"), 24));
    }

    [Fact]
    public async Task A_computer_on_the_servers_network_is_woken_by_the_server_and_one_without_a_card_says_so()
    {
        var admin = await App.Admin();
        var (garage, garageClient) = await App.Join("FRONT-DESK");
        var (old, _) = await App.Join("OLD-PC", "1.1.168");
        await garageClient.PostAsJsonAsync("/api/clients/inventory", Card("aa-bb-cc-65-16-51", "192.0.2.37")).Ok();

        var results = await Wake(admin, garage, old);
        Assert.True(results[0].Is("sent"));
        Assert.Equal(Waker.Server, results[0].GetProperty("via")[0].GetString());
        Assert.False(results[1].Is("sent"));
        Assert.Contains("network card", results[1].Text("problem"));

        var sent = Assert.Single(App.Wake.Sent);
        Assert.Equal("192.0.2.10", sent.From);
        Assert.Equal(["AA:BB:CC:65:16:51"], sent.Macs);

        // A client that sends no NICs (older, or Windows wouldn't say) keeps the last ones, since Wake needs them while it is off.
        await garageClient.PostAsJsonAsync("/api/clients/inventory", new { disks = Array.Empty<object>() }).Ok();
        var inventory = (await admin.GetJson($"/api/clients/{garage}/inventory")).GetProperty("inventory");
        Assert.Equal("AA:BB:CC:65:16:51", inventory.GetProperty("nics")[0].Text("mac"));
    }

    [Fact]
    public async Task A_computer_on_another_network_is_woken_by_an_online_client_there()
    {
        var admin = await App.Admin();
        var (lab, labClient) = await App.Join("LAB-PC");
        var (relay, relayClient) = await App.Join("LAB-HELPER");
        await labClient.PostAsJsonAsync("/api/clients/inventory", Card("AA:BB:CC:00:11:22", "203.0.113.20")).Ok();
        await relayClient.PostAsJsonAsync("/api/clients/inventory", Card("AA:BB:CC:00:11:33", "203.0.113.30")).Ok();

        // Nobody there listening: it can't go anywhere, and says why.
        var nobody = Assert.Single(await Wake(admin, lab));
        Assert.False(nobody.Is("sent"));
        Assert.Contains("203.0.113.0/24", nobody.Text("problem"));
        Assert.Empty(App.Wake.Sent);

        var next = relayClient.PostAsync("/api/clients/next", null);
        var commands = App.Services.GetRequiredService<ClientCommands>();
        while (!commands.Listening(relay) && !next.IsCompleted)
        {
            await Task.Delay(10);
        }

        var waking = Wake(admin, lab);
        var response = await next;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var order = await response.Json();
        Assert.Equal("wake", order.Text("action"));
        Assert.Equal("AA:BB:CC:00:11:22", order.GetProperty("macs")[0].GetString());

        await relayClient.PostAsJsonAsync("/api/clients/done", new { id = order.Text("id"), ok = true }).Ok();

        var woke = Assert.Single(await waking);
        Assert.True(woke.Is("sent"));
        Assert.Equal("LAB-HELPER", woke.GetProperty("via")[0].GetString());
    }
}
