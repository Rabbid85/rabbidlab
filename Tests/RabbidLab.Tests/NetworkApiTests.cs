using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>what the Network page sends and gets back, and who may</summary>
public sealed class NetworkApiTests : IDisposable
{
    private const string Mac = "74:AC:B9:1E:22:01";

    private readonly string data = Directory.CreateTempSubdirectory("rabbidlab-net-").FullName;
    private readonly TestApp app;
    private readonly NetworkScan scan;

    public NetworkApiTests()
    {
        app = new TestApp(data);
        scan = app.Services.GetRequiredService<NetworkScan>();
        app.Net.Hosts["10.10.1.1"] = new(true, 1, 64, [22, 53, 443], Mac, "gw.contoso.com", null, null);
    }

    public void Dispose()
    {
        app.Dispose();
        Directory.Delete(data, recursive: true);
    }

    private static object Choose(params string[] cidrs) =>
        new { scan = new { targets = cidrs.Select(cidr => new { cidr, name = cidr }), pings = 2, watch = true } };

    private static async Task<JsonElement> Read(HttpResponseMessage answer)
    {
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage answer) =>
        (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString();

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
        return scan.Devices().Single().GetProperty("id").GetString()!;
    }

    private string LastLogged(string action) =>
        app.Services.GetRequiredService<ActivityLog>().Recent().First(entry => entry.Action == action).Title;

    [Fact]
    public async Task Scan_now_scans_once_without_a_job_and_keeps_what_was_chosen()
    {
        var admin = await app.SignedIn();

        await Read(await admin.PostAsJsonAsync("/api/network/scan", Choose("10.10.1.0/30", "10.10.2.0/30")));
        await Finish();
        var page = await admin.GetFromJsonAsync<JsonElement>("/api/network");
        await Read(await admin.PostAsJsonAsync("/api/network/scan", new { range = "10.10.2.0/30" }));
        await Finish();
        var afterOneRange = await admin.GetFromJsonAsync<JsonElement>("/api/network");
        var offer = await admin.GetFromJsonAsync<JsonElement>("/api/network/offer");

        Assert.Equal("10.10.1.1", Assert.Single(page.GetProperty("devices").EnumerateArray()).GetProperty("ip").GetString());
        Assert.False(page.GetProperty("jobs").GetProperty("any").GetBoolean());
        Assert.Equal(
            ["10.10.1.0/30", "10.10.2.0/30"],
            page.GetProperty("ranges").EnumerateArray().Select(range => range.GetProperty("cidr").GetString()));
        Assert.Equal(2, page.GetProperty("chosen").GetProperty("pings").GetInt32());
        Assert.False(page.GetProperty("chosen").GetProperty("watch").GetBoolean()); // only a job watches
        Assert.Equal(2, afterOneRange.GetProperty("chosen").GetProperty("targets").GetArrayLength());
        Assert.Equal("Scanned 10.10.2.0/30", LastLogged("network.scan"));
        Assert.Contains(offer.GetProperty("groups").EnumerateArray(), g => g.GetProperty("key").GetString() == ScanSteps.TypedGroup);

        scan.Reset();
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>("/api/network")).GetProperty("ranges").EnumerateArray());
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
        var admin = await app.SignedIn();

        var answer = await admin.PostAsync("/api/network/scan", new StringContent(form, null, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.StartsWith(problem, await ErrorOf(answer));
        Assert.False(scan.Busy);
    }

    [Fact]
    public async Task Only_one_scan_runs_and_nothing_is_reset_meanwhile()
    {
        var admin = await app.SignedIn();
        app.Net.Hold = new TaskCompletionSource();
        await Read(await admin.PostAsJsonAsync("/api/network/scan", Choose("10.10.1.0/30")));

        var second = await admin.PostAsJsonAsync("/api/network/scan", Choose("10.10.2.0/30"));
        var reset = await admin.PostAsJsonAsync("/api/network/reset", new { });
        app.Net.Hold.SetResult();
        await Finish();

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, reset.StatusCode);
    }

    [Fact]
    public async Task A_device_gets_a_name_and_type_of_its_own_and_can_lose_them_again()
    {
        var id = await FindDevice();
        var admin = await app.SignedIn();
        var address = $"/api/network/devices/{id}";

        var answer = await admin.PostAsJsonAsync(address, new { name = " Front desk ", kind = "printer" });
        var edited = (await Read(answer)).GetProperty("devices")[0];
        var restored = (await Read(await admin.PostAsJsonAsync(address, new { name = "", kind = "" }))).GetProperty("devices")[0];
        var sameAsFound = (await Read(await admin.PostAsJsonAsync(address, new { name = "gw" }))).GetProperty("devices")[0];
        var wrongKind = await admin.PostAsJsonAsync(address, new { kind = "toaster" });
        var gone = await admin.PostAsJsonAsync("/api/network/devices/nobody", new { name = "x" });

        Assert.Equal("Front desk", edited.GetProperty("name").GetString());
        Assert.Equal("gw", edited.GetProperty("reported").GetString());
        Assert.Equal("printer", edited.GetProperty("kind").GetString());
        Assert.True(edited.GetProperty("custom").GetBoolean());
        Assert.Equal("gw", restored.GetProperty("name").GetString());
        Assert.False(restored.GetProperty("custom").GetBoolean());
        Assert.False(sameAsFound.GetProperty("custom").GetBoolean());
        Assert.Equal("Pick a type from the list.", await ErrorOf(wrongKind));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task The_new_mark_comes_off_and_a_device_can_be_removed()
    {
        await FindDevice();
        app.Net.Hosts["10.10.1.2"] = new(true, 1, 64, [80], "3C:52:82:6A:10:F4", null, null, null);
        await scan.RunNow("10.10.1.0/30");
        var id = scan.Devices().Single(d => d.GetProperty("isNew").GetBoolean()).GetProperty("id").GetString()!;
        var admin = await app.SignedIn();

        var known = await Read(await admin.PostAsJsonAsync("/api/network/known", new { ids = new[] { id } }));
        var left = await Read(await admin.PostAsJsonAsync("/api/network/forget", new { ids = new[] { id } }));

        Assert.DoesNotContain(known.GetProperty("devices").EnumerateArray(), d => d.GetProperty("isNew").GetBoolean());
        Assert.Equal("10.10.1.1", Assert.Single(left.GetProperty("devices").EnumerateArray()).GetProperty("ip").GetString());
        Assert.Equal("Removed 1 device from Network", LastLogged("network.forget"));

        await Read(await admin.PostAsJsonAsync("/api/network/reset", new { }));
        Assert.Equal("Reset Network: removed 1 device", LastLogged("network.reset"));
    }

    [Fact]
    public async Task Scanning_and_settings_take_their_own_permissions()
    {
        app.Net.Local =
        [
            new("10.10.1.0/24", "This network", "Ethernet on LAB01, address 10.10.1.5", false),
            new("10.8.0.0/24", "Work VPN", "VPN connection on LAB01, address 10.8.0.6", true),
        ];
        var admin = await app.SignedIn();
        var made = await Read(await admin.PostAsJsonAsync("/api/roles", new { name = "Viewer", color = "#5FD4A0" }));
        var role = made.GetProperty("id").GetString();
        var viewerRole = new { name = "Viewer", color = "#5FD4A0", permissions = new[] { "network.view" } };
        (await admin.PostAsJsonAsync($"/api/roles/{role}", viewerRole)).EnsureSuccessStatusCode();
        var account = new { username = "viewer1", password = "user password", roles = new[] { role } };
        (await admin.PostAsJsonAsync("/api/accounts", account)).EnsureSuccessStatusCode();
        var viewer = await app.SignedIn("viewer1", "user password");

        var seen = await Read(await viewer.GetAsync("/api/network"));
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("jobs").GetProperty("list").ValueKind);
        Assert.Equal(JsonValueKind.Null, seen.GetProperty("community").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/network/offer")).StatusCode);
        foreach (var action in new[] { "scan", "rescan", "known", "forget", "reset", "settings", "devices/any" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/network/{action}", new { })).StatusCode);
        }

        var settings = await Read(await admin.PostAsJsonAsync("/api/network/settings", new { community = " lab-read " }));
        var emptied = await Read(await admin.PostAsJsonAsync("/api/network/settings", new { community = "" }));
        var server = (await admin.GetFromJsonAsync<JsonElement>("/api/network/offer")).GetProperty("groups")[0];
        Assert.Equal("lab-read", settings.GetProperty("community").GetString());
        Assert.Equal("public", emptied.GetProperty("community").GetString());
        Assert.Equal("This server", server.GetProperty("key").GetString());
        Assert.Equal([false, true], server.GetProperty("ranges").EnumerateArray().Select(range => range.GetProperty("vpn").GetBoolean()));
    }
}
