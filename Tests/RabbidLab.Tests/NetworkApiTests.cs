using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>what the Network page sends and gets back, and who may</summary>
public sealed class NetworkApiTests : AppTests
{
    private const string Mac = "74:AC:B9:1E:22:01";
    private readonly NetworkScan scan;

    public NetworkApiTests()
    {
        scan = App.Services.GetRequiredService<NetworkScan>();
        App.Net.Hosts["10.10.1.1"] = new(true, 1, 64, [22, 53, 443], Mac, "gw.contoso.com", null, null);
    }

    private static object Choose(params string[] cidrs) =>
        new { scan = new { targets = cidrs.Select(cidr => new { cidr, name = cidr }), pings = 2, watch = true } };

    private static async Task<JsonElement> Read(HttpResponseMessage answer)
    {
        answer.EnsureSuccessStatusCode();
        return await answer.Json();
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage answer) =>
        await answer.Error();

    private async Task Finish()
    {
        while (scan.Busy)
        {
            await Task.Delay(20);
        }
    }

    private async Task<string> FindDevice()
    {
        await scan.RunNow("10.10.1.0/30");
        return scan.Devices().Single().Text("id");
    }

    private string LastLogged(string action) =>
        App.Services.GetRequiredService<ActivityLog>().Recent().First(entry => entry.Action == action).Title;

    [Fact]
    public async Task Scan_now_scans_once_without_a_job_and_keeps_what_was_chosen()
    {
        var admin = await App.SignedIn();

        await Read(await admin.PostAsJsonAsync("/api/network/scan", Choose("10.10.1.0/30", "10.10.2.0/30")));
        await Finish();
        var page = await admin.GetJson("/api/network");
        await Read(await admin.PostAsJsonAsync("/api/network/scan", new { range = "10.10.2.0/30" }));
        await Finish();
        var afterOneRange = await admin.GetJson("/api/network");
        var offer = await admin.GetJson("/api/network/offer");

        Assert.Equal("10.10.1.1", Assert.Single(page.Items("devices")).Text("ip"));
        Assert.False(page.GetProperty("jobs").Is("any"));
        Assert.Equal(
            ["10.10.1.0/30", "10.10.2.0/30"],
            page.Items("ranges").Select(range => range.Text("cidr")));
        Assert.Equal(2, page.GetProperty("chosen").Number("pings"));
        Assert.False(page.GetProperty("chosen").Is("watch")); // only a job watches
        Assert.Equal(2, afterOneRange.GetProperty("chosen").Items("targets").Count);
        Assert.Equal("Scanned 10.10.2.0/30", LastLogged("network.scan"));
        Assert.Contains(offer.Items("groups"), g => g.Text("key") == ScanSteps.TypedGroup);

        scan.Reset();
        Assert.Empty((await admin.GetJson("/api/network")).Items("ranges"));
    }

    [Theory]
    [InlineData("{}", "Choose the ranges to scan.")]
    [InlineData("""{ "scan": {} }""", "Choose the ranges to scan.")]
    [InlineData("""{ "scan": { "targets": null } }""", "Choose the ranges to scan.")]
    [InlineData("""{ "scan": { "targets": [null] } }""", " is not a range Rabbid Lab can scan.")]
    [InlineData("""{ "scan": { "targets": [{ "cidr": "10.0.0.0/8" }] } }""", "10.0.0.0/8 is not a range")]
    [InlineData("""{ "range": "10.10.9.0/30" }""", "That range is no longer scanned.")]
    public async Task A_scan_of_nothing_useful_is_refused(string form, string problem)
    {
        var admin = await App.SignedIn();

        var answer = await admin.PostAsync("/api/network/scan", new StringContent(form, null, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.StartsWith(problem, await ErrorOf(answer));
        Assert.False(scan.Busy);
    }

    [Fact]
    public async Task Only_one_scan_runs_and_nothing_is_reset_meanwhile()
    {
        var admin = await App.SignedIn();
        App.Net.Hold = new TaskCompletionSource();
        await Read(await admin.PostAsJsonAsync("/api/network/scan", Choose("10.10.1.0/30")));

        var second = await admin.PostAsJsonAsync("/api/network/scan", Choose("10.10.2.0/30"));
        var reset = await admin.PostAsJsonAsync("/api/network/reset", new { });
        App.Net.Hold.SetResult();
        await Finish();

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, reset.StatusCode);
    }

    [Fact]
    public async Task A_device_gets_a_name_and_type_of_its_own_and_can_lose_them_again()
    {
        var id = await FindDevice();
        var admin = await App.SignedIn();
        var address = $"/api/network/devices/{id}";

        var answer = await admin.PostAsJsonAsync(address, new { name = " Front desk ", kind = "printer" });
        var edited = (await Read(answer)).GetProperty("devices")[0];
        var restored = (await Read(await admin.PostAsJsonAsync(address, new { name = "", kind = "" }))).GetProperty("devices")[0];
        var sameAsFound = (await Read(await admin.PostAsJsonAsync(address, new { name = "gw" }))).GetProperty("devices")[0];
        var wrongKind = await admin.PostAsJsonAsync(address, new { kind = "toaster" });
        var gone = await admin.PostAsJsonAsync("/api/network/devices/nobody", new { name = "x" });

        Assert.Equal("Front desk", edited.Text("name"));
        Assert.Equal("gw", edited.Text("reported"));
        Assert.Equal("printer", edited.Text("kind"));
        Assert.True(edited.Is("custom"));
        Assert.Equal("gw", restored.Text("name"));
        Assert.False(restored.Is("custom"));
        Assert.False(sameAsFound.Is("custom"));
        Assert.Equal("Pick a type from the list.", await ErrorOf(wrongKind));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task The_new_mark_comes_off_and_a_device_can_be_removed()
    {
        await FindDevice();
        App.Net.Hosts["10.10.1.2"] = new(true, 1, 64, [80], "3C:52:82:6A:10:F4", null, null, null);
        await scan.RunNow("10.10.1.0/30");
        var id = scan.Devices().Single(d => d.Is("isNew")).Text("id");
        var admin = await App.SignedIn();

        var known = await Read(await admin.PostAsJsonAsync("/api/network/known", new { ids = new[] { id } }));
        var left = await Read(await admin.PostAsJsonAsync("/api/network/forget", new { ids = new[] { id } }));

        Assert.DoesNotContain(known.Items("devices"), d => d.Is("isNew"));
        Assert.Equal("10.10.1.1", Assert.Single(left.Items("devices")).Text("ip"));
        Assert.Equal("Removed 1 device from Network", LastLogged("network.forget"));

        await Read(await admin.PostAsJsonAsync("/api/network/reset", new { }));
        Assert.Equal("Reset Network: removed 1 device", LastLogged("network.reset"));
    }

    [Fact]
    public async Task Scanning_and_settings_take_their_own_permissions()
    {
        App.Net.Local =
        [
            new("10.10.1.0/24", "This network", "Ethernet on LAB01, address 10.10.1.5", false),
            new("10.8.0.0/24", "Work VPN", "VPN connection on LAB01, address 10.8.0.6", true),
        ];
        var admin = await App.SignedIn();
        var made = await Read(await admin.PostAsJsonAsync("/api/roles", new { name = "Viewer", color = "#5FD4A0" }));
        var role = made.Text("id");
        var viewerRole = new { name = "Viewer", color = "#5FD4A0", permissions = new[] { "network.view" } };
        await admin.PostAsJsonAsync($"/api/roles/{role}", viewerRole).Ok();
        var account = new { username = "viewer1", password = "user password", roles = new[] { role } };
        await admin.PostAsJsonAsync("/api/accounts", account).Ok();
        var viewer = await App.SignedIn("viewer1", "user password");

        var seen = await Read(await viewer.GetAsync("/api/network"));
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("jobs").GetProperty("list").ValueKind);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("community").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, await viewer.GetAsync("/api/network/offer").Status());

        foreach (var action in new[] { "scan", "rescan", "known", "forget", "reset", "settings", "devices/any" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsJsonAsync($"/api/network/{action}", new { }).Status());
        }

        var settings = await Read(await admin.PostAsJsonAsync("/api/network/settings", new { community = " lab-read " }));
        var emptied = await Read(await admin.PostAsJsonAsync("/api/network/settings", new { community = "" }));
        var server = (await admin.GetJson("/api/network/offer")).GetProperty("groups")[0];
        Assert.Equal("lab-read", settings.Text("community"));
        Assert.Equal("public", emptied.Text("community"));
        Assert.Equal("This server", server.Text("key"));
        Assert.Equal([false, true], server.Items("ranges").Select(range => range.Is("vpn")));
    }
}
