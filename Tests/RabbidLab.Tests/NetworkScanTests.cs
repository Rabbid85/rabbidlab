using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Network: ranges, device classification from its answers, vendor from MAC, scans that keep what they find, and what a scan job asks of a scan.</summary>
public sealed class NetworkScanTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-net-" + Guid.NewGuid().ToString("N"));
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public NetworkScanTests() => Directory.CreateDirectory(data);

    public void Dispose()
    {
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // Left for the temp folder's own cleanup.
        }
    }

    // One range to scan, as a scan job hands it over.
    private static List<NetRange> On(string cidr) => [new() { Id = cidr, Name = "Lab", Cidr = cidr }];

    private static JsonElement View(NetworkScan scan, string cidr) => JsonSerializer.SerializeToElement(scan.View(true, On(cidr)), Web);

    [Fact]
    public void Ranges_are_ipv4_cidr_of_a_sensible_size()
    {
        Assert.Equal(254, NetworkScan.Addresses("10.10.1.0/24")!.Count);
        Assert.Equal("10.10.1.1", NetworkScan.Addresses("10.10.1.0/24")![0].ToString());
        Assert.Equal("10.10.1.254", NetworkScan.Addresses("10.10.1.0/24")![^1].ToString());
        Assert.Equal("10.10.1.0/24", NetworkScan.Normal("10.10.1.77/24"));
        Assert.Null(NetworkScan.Normal("10.0.0.0/8")); // too big
        Assert.Null(NetworkScan.Normal("fe80::/64"));
        Assert.Null(NetworkScan.Normal("printer"));
        Assert.Equal(254, NetworkScan.Size("10.10.1.0/24"));
        Assert.Equal(4094, NetworkScan.Size("10.10.0.0/20"));
        Assert.Equal(0, NetworkScan.Size("10.0.0.0/8"));
        Assert.True(NetworkScan.InRange("10.10.1.200", "10.10.1.0/24"));
        Assert.False(NetworkScan.InRange("10.10.2.1", "10.10.1.0/24"));
    }

    [Fact]
    public void A_device_is_identified_by_what_it_answered()
    {
        NetFacts F(int? ttl = null, int[]? ports = null, string? snmp = null, bool gateway = false, string? os = null) => new("10.0.0.5", true, 2, ttl, null, null, null, [.. ports ?? []], snmp, null, gateway, os);
        Assert.Equal("router", NetworkScan.Classify(F(64, [22, 443], gateway: true), "Ubiquiti").Kind);
        Assert.Equal("printer", NetworkScan.Classify(F(255, [80, 9100]), "HP").Kind);
        Assert.Equal("camera", NetworkScan.Classify(F(64, [80, 554]), "Reolink").Kind);
        Assert.Equal("server", NetworkScan.Classify(F(128, [53, 88, 389, 445]), "VMware").Kind); // a domain controller
        Assert.Equal("server", NetworkScan.Classify(F(128, [445], os: "Windows Server 2022 Standard"), "Dell").Kind);
        Assert.Equal("pc", NetworkScan.Classify(F(128, [135, 445]), "Dell").Kind);
        Assert.Equal("pc", NetworkScan.Classify(F(128), null).Kind); // TTL 128 is Windows, even with every port shut
        Assert.Equal("nas", NetworkScan.Classify(F(64, [80, 445, 5000]), "Synology").Kind);
        Assert.Equal("switch", NetworkScan.Classify(F(64, [22], snmp: "Cisco IOS Software, C2960"), "Cisco").Kind);
        Assert.Equal("ap", NetworkScan.Classify(F(64, [22], snmp: "UniFi AP-AC-Pro"), "Ubiquiti").Kind);
        Assert.Equal("phone", NetworkScan.Classify(F(64), "Apple").Kind);
        Assert.Equal("phone", NetworkScan.Classify(F(64), "Private address").Kind); // a randomised Wi-Fi address
        Assert.Equal("iot", NetworkScan.Classify(F(64, [80]), "Espressif").Kind);
        Assert.Equal("unknown", NetworkScan.Classify(F(64, [80]), null).Kind);
    }

    [Fact]
    public void Vendors_come_from_the_mac_address()
    {
        Assert.Equal("Synology", NetworkScan.Vendor("00:11:32:AB:CD:01"));
        Assert.Equal("Ubiquiti", NetworkScan.Vendor("74-AC-B9-1E-22-01"));
        Assert.Equal("VMware", NetworkScan.Vendor("005056b06414"));
        Assert.Equal("Private address", NetworkScan.Vendor("DA:A1:19:00:00:01")); // locally administered
        Assert.Null(NetworkScan.Vendor(null));
    }

    [Fact]
    public void Netbios_and_arp_answers_are_read()
    {
        // A node status answer: the header and question echoed (56 bytes), two names, then the MAC.
        var answer = new byte[57 + 2 * 18 + 6];
        answer[56] = 2;
        System.Text.Encoding.ASCII.GetBytes("AMW            ").CopyTo(answer, 57);
        answer[57 + 15] = 0x00;
        answer[57 + 16] = 0x80; // a group name
        System.Text.Encoding.ASCII.GetBytes("DC01           ").CopyTo(answer, 75);
        answer[75 + 15] = 0x00;
        new byte[] { 0x00, 0x50, 0x56, 0xB0, 0x64, 0x14 }.CopyTo(answer, 93);
        Assert.Equal(("DC01", "00:50:56:B0:64:14"), WindowsNetProbe.NbStatAnswer(answer));

        var table = new byte[4 + 2 * 24];
        table[0] = 2;
        void Row(int i, byte[] mac, byte[] ip, int type)
        {
            var at = 4 + i * 24;
            table[at + 4] = 6;
            mac.CopyTo(table, at + 8);
            ip.CopyTo(table, at + 16);
            table[at + 20] = (byte) type;
        }
        Row(0, [0x74, 0xAC, 0xB9, 0x1E, 0x22, 0x01], [192, 168, 2, 1], 3);
        Row(1, [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF], [192, 168, 2, 255], 4);
        Assert.Equal(new Dictionary<string, string> { ["192.168.2.1"] = "74:AC:B9:1E:22:01" }, WindowsNetProbe.ArpRows(table));
    }

    [Fact]
    public async Task A_scan_keeps_what_it_finds_marks_new_devices_and_what_went_quiet()
    {
        using var app = new TestApp(data);
        var net = app.Net;
        net.Gateway = "10.10.1.1";
        net.Hosts["10.10.1.1"] = new(true, 1, 64, [22, 53, 443], "74:AC:B9:1E:22:01", null, null, null);
        net.Hosts["10.10.1.10"] = new(true, 1, 128, [53, 88, 135, 389, 445], "00:50:56:B0:64:14", "dc01.amw.com", "DC01", null);
        net.Hosts["10.10.1.50"] = new(false, null, null, [445, 135], "A4:BB:6D:21:9C:40", null, "GREG-LT", null); // blocks ping
        var scan = app.Services.GetRequiredService<NetworkScan>();

        await scan.Run("admin", On("10.10.1.0/24"));
        net.Hosts["10.10.1.60"] = new(true, 3, 64, [9100, 631], "3C:52:82:6A:10:F4", null, null, "HP LaserJet Pro M404");
        net.Hosts.Remove("10.10.1.50");
        await scan.Run("admin", On("10.10.1.0/24"));
        var view = View(scan, "10.10.1.0/24");

        var devices = view.GetProperty("devices").EnumerateArray().ToDictionary(d => d.GetProperty("ip").GetString()!);
        Assert.Equal(["10.10.1.1", "10.10.1.10", "10.10.1.50", "10.10.1.60"], devices.Keys);
        Assert.Equal("router", devices["10.10.1.1"].GetProperty("kind").GetString());
        Assert.Equal("Ubiquiti", devices["10.10.1.1"].GetProperty("vendor").GetString());
        Assert.Equal("10.10.1.0/24", devices["10.10.1.1"].GetProperty("range").GetString()); // filed under its range's CIDR
        Assert.Equal("server", devices["10.10.1.10"].GetProperty("kind").GetString());
        Assert.Equal("dc01", devices["10.10.1.10"].GetProperty("name").GetString());
        Assert.Equal("pc", devices["10.10.1.50"].GetProperty("kind").GetString()); // found though it blocks ping
        Assert.False(devices["10.10.1.50"].GetProperty("online").GetBoolean()); // gone quiet in the second scan
        Assert.False(devices["10.10.1.10"].GetProperty("isNew").GetBoolean()); // the first scan learns, it doesn't flag
        Assert.True(devices["10.10.1.60"].GetProperty("isNew").GetBoolean());
        Assert.Equal("printer", devices["10.10.1.60"].GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, devices["10.10.1.1"].GetProperty("page").ValueKind); // not asked what it says about itself
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(), e => e.Action == "network.new" && e.Title.Contains("10.10.1.60"));
        Assert.Equal("net.new", EventAlerts.FromActivity(app.Services.GetRequiredService<ActivityLog>().Recent().First(e => e.Action == "network.new"))?.Event);
    }

    [Fact]
    public async Task A_device_that_never_answers_its_questions_cannot_hold_the_scan_up()
    {
        using var app = new TestApp(data);
        var net = app.Net;
        net.Hosts["10.10.1.20"] = new(true, 2, 128, [135, 445], "A4:BB:6D:21:9C:41", "pc20.amw.com", null, null);
        var scan = app.Services.GetRequiredService<NetworkScan>();
        await scan.Run("admin", On("10.10.1.0/24"));

        net.Stuck.Add("10.10.1.20");
        var timer = System.Diagnostics.Stopwatch.StartNew();
        await scan.Run("admin", On("10.10.1.0/24"));
        timer.Stop();
        var d = View(scan, "10.10.1.0/24").GetProperty("devices").EnumerateArray().Single();

        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(15), $"the scan took {timer.Elapsed}");
        Assert.True(d.GetProperty("online").GetBoolean()); // it answered, so it's online
        Assert.Equal("pc", d.GetProperty("kind").GetString()); // and keeps what the last scan learned
        Assert.Equal("pc20", d.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Addresses_take_their_turn_in_order_at_a_steady_pace()
    {
        using var app = new TestApp(data);
        var net = app.Net;
        net.Pace = TimeSpan.FromMilliseconds(20);
        var scan = app.Services.GetRequiredService<NetworkScan>();

        await scan.Run("admin", On("10.10.1.0/29"));

        Assert.Equal(["10.10.1.1", "10.10.1.2", "10.10.1.3", "10.10.1.4", "10.10.1.5", "10.10.1.6"], net.Pinged.Select(p => p.Ip));
        // Six turns are five paces apart (100 ms). A turn may start up to 4 ms early (the scan doesn't wait for less) and the first is timed just after the scan began, so allow a fifth of that. Unpaced it would be about 0.
        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(net.Pinged[0].At, net.Pinged[^1].At) >= TimeSpan.FromMilliseconds(80));
    }

    [Fact]
    public async Task Each_address_gets_the_pings_and_timeout_the_job_asks_for()
    {
        using var app = new TestApp(data);
        var net = app.Net;
        net.Hosts["10.10.1.1"] = new(true, 1, 64, [22], "74:AC:B9:1E:22:01", null, null, null);
        var scan = app.Services.GetRequiredService<NetworkScan>();

        await scan.Run("admin", On("10.10.1.0/30"), new ScanOptions(Timeout: 2500, Pings: 3));

        Assert.Single(net.Pinged, p => p.Ip == "10.10.1.1"); // it answered the first
        Assert.Equal(3, net.Pinged.Count(p => p.Ip == "10.10.1.2")); // nothing there: three tries
        Assert.All(net.Waits, w => Assert.Equal(TimeSpan.FromMilliseconds(2500), w));
    }

    [Fact]
    public async Task A_scan_asks_devices_what_they_say_about_themselves_only_when_the_job_says_to()
    {
        using var app = new TestApp(data);
        var net = app.Net;
        net.Hosts["10.10.1.5"] = new(true, 1, 64, [22, 443, 5001], "00:11:32:AB:CD:01", null, null, null);
        net.Pages["10.10.1.5:443"] = "<html><head><title>  Synology\n DiskStation &amp; more</title></head><body>Synology</body></html>";
        net.Certificates["10.10.1.5"] = "For nas01.amw.com, self-signed, until Jan 1, 2030";
        net.Banners["10.10.1.5"] = "SSH-2.0-OpenSSH_8.2p1";
        var scan = app.Services.GetRequiredService<NetworkScan>();

        await scan.Run("admin", On("10.10.1.0/29"));
        var plain = View(scan, "10.10.1.0/29").GetProperty("devices")[0];
        await scan.Run("admin", On("10.10.1.0/29"), new ScanOptions(Deep: true));
        var deep = View(scan, "10.10.1.0/29").GetProperty("devices")[0];

        Assert.Equal(JsonValueKind.Null, plain.GetProperty("page").ValueKind);
        Assert.Equal("Synology DiskStation & more", deep.GetProperty("page").GetString());
        Assert.Equal("For nas01.amw.com, self-signed, until Jan 1, 2030", deep.GetProperty("certificate").GetString());
        Assert.Equal("SSH-2.0-OpenSSH_8.2p1", deep.GetProperty("ssh").GetString());
        Assert.Equal("Synology NAS", deep.GetProperty("product").GetString());
    }

    [Fact]
    public async Task A_scan_says_where_the_ping_has_got_to_and_what_has_answered()
    {
        using var app = new TestApp(data);
        var net = app.Net;
        net.Hosts["10.10.1.1"] = new(true, 1, 64, [22, 53, 443], "74:AC:B9:1E:22:01", null, null, null);
        net.Hold = new TaskCompletionSource();
        var scan = app.Services.GetRequiredService<NetworkScan>();

        Assert.True(scan.Start("admin", On("10.10.1.0/24")));
        // The one device answers at its turn; the 96 after it, with nothing there, fill what may be under way at once.
        for (var i = 0; i < 300 && View(scan, "10.10.1.0/24").GetProperty("ranges")[0].GetProperty("at").GetInt32() < 97; i++)
        {
            await Task.Delay(10);
        }
        var held = View(scan, "10.10.1.0/24");
        Assert.Equal(97, held.GetProperty("ranges")[0].GetProperty("at").GetInt32());
        Assert.Equal(1, held.GetProperty("ranges")[0].GetProperty("done").GetInt32());
        Assert.Equal(["10.10.1.1"], held.GetProperty("scan").GetProperty("up").EnumerateArray().Select(a => a.GetString()));
        Assert.False(scan.Start("admin", On("10.10.2.0/24"))); // one scan at a time

        net.Hold.SetResult();
        for (var i = 0; i < 300 && scan.Busy; i++)
        {
            await Task.Delay(10);
        }
        Assert.False(scan.Busy);
        Assert.Equal(1, scan.LastFound);
    }

    [Fact]
    public async Task Watching_checks_found_devices_between_scans()
    {
        using var app = new TestApp(data);
        var net = app.Net;
        net.Hosts["10.10.1.1"] = new(true, 1, 64, [22], "74:AC:B9:1E:22:01", null, null, null);
        net.Hosts["10.10.1.60"] = new(true, 3, 64, [9100, 631], "3C:52:82:6A:10:F4", null, null, "HP LaserJet Pro M404");
        var scan = app.Services.GetRequiredService<NetworkScan>();
        await scan.Run("admin", On("10.10.1.0/24"));

        net.Hosts.Remove("10.10.1.1");
        var printers = await scan.Check(["10.10.1.0/24"], CancellationToken.None);
        var devices = View(scan, "10.10.1.0/24").GetProperty("devices").EnumerateArray().ToDictionary(d => d.GetProperty("ip").GetString()!);

        Assert.False(devices["10.10.1.1"].GetProperty("online").GetBoolean());
        Assert.True(devices["10.10.1.60"].GetProperty("online").GetBoolean());
        Assert.Equal("10.10.1.60", Assert.Single(printers).Ip); // so its supplies can be read
        Assert.Empty(await scan.Check(["10.10.9.0/24"], CancellationToken.None)); // a range nobody watches is left alone
    }

    [Fact]
    public void Devices_found_before_scan_jobs_move_onto_their_ranges_cidr()
    {
        File.WriteAllText(Path.Combine(data, "network.json"), """
            { "ranges": [ { "id": "r1", "name": "This network", "cidr": "10.10.1.0/24" } ], "schedule": "day", "seeded": true,
              "devices": [ { "id": "d1", "ip": "10.10.1.7", "range": "r1", "kind": "pc", "online": true } ] }
            """);
        using var app = new TestApp(data);
        var scan = app.Services.GetRequiredService<NetworkScan>();

        var d = View(scan, "10.10.1.0/24").GetProperty("devices")[0];

        Assert.Equal("10.10.1.0/24", d.GetProperty("range").GetString());
        Assert.DoesNotContain("\"ranges\": [", File.ReadAllText(Path.Combine(data, "network.json")));
    }

    [Fact]
    public async Task Reset_removes_what_was_found_and_the_next_scan_marks_nothing_new()
    {
        using var app = new TestApp(data);
        var net = app.Net;
        net.Hosts["10.10.1.1"] = new(true, 1, 64, [22, 53, 443], "74:AC:B9:1E:22:01", null, null, null);
        var scan = app.Services.GetRequiredService<NetworkScan>();
        await scan.Run("admin", On("10.10.1.0/24"));
        net.Hosts["10.10.1.60"] = new(true, 3, 64, [9100, 631], "3C:52:82:6A:10:F4", null, null, "HP LaserJet Pro M404");
        await scan.Run("admin", On("10.10.1.0/24"));
        Assert.Contains(View(scan, "10.10.1.0/24").GetProperty("devices").EnumerateArray(), d => d.GetProperty("isNew").GetBoolean());
        Assert.Equal(JsonValueKind.String, View(scan, "10.10.1.0/24").GetProperty("ranges")[0].GetProperty("last").ValueKind); // each range says when it was last scanned

        Assert.Equal(2, scan.Reset());

        Assert.Empty(View(scan, "10.10.1.0/24").GetProperty("devices").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, View(scan, "10.10.1.0/24").GetProperty("lastScan").ValueKind);
        Assert.Equal(JsonValueKind.Null, View(scan, "10.10.1.0/24").GetProperty("ranges")[0].GetProperty("last").ValueKind);
        await scan.Run("admin", On("10.10.1.0/24"));
        Assert.Equal(2, View(scan, "10.10.1.0/24").GetProperty("devices").GetArrayLength());
        Assert.DoesNotContain(View(scan, "10.10.1.0/24").GetProperty("devices").EnumerateArray(), d => d.GetProperty("isNew").GetBoolean());
    }

    [Fact]
    public void A_scan_step_says_what_it_scans_and_what_is_wrong_with_it()
    {
        ScanTarget T(string cidr, string? site) => new() { Cidr = cidr, Name = cidr, Site = site };
        Assert.Equal("10.99.0.0/24", ScanSteps.Label([T("10.99.0.0/24", null)]));
        Assert.Equal("This server", ScanSteps.Label([T("192.168.2.0/24", "This server")]));
        Assert.Equal("This server, HQ-ATL and added ranges", ScanSteps.Label([T("192.168.2.0/24", "This server"), T("10.10.1.0/24", "HQ-ATL"), T("10.99.0.0/24", null)]));
        Assert.Equal("HQ-ATL, BR-CHI and 2 more sites", ScanSteps.Label([T("1.0.0.0/24", "HQ-ATL"), T("2.0.0.0/24", "BR-CHI"), T("3.0.0.0/24", "BR-BOS"), T("4.0.0.0/24", "DC-ASH")]));

        Assert.Equal("Choose the ranges each Scan the network step scans.", ScanSteps.Problem(new ScanStep()));
        Assert.StartsWith("10.0.0.0/8 is not a range", ScanSteps.Problem(new ScanStep { Targets = [T("10.0.0.0/8", null)] }));
        Assert.StartsWith("A scan can ping up to 65,536 addresses", ScanSteps.Problem(new ScanStep { Targets = [.. Enumerable.Range(0, 17).Select(i => T($"10.{i}.0.0/20", null))] }));
        Assert.StartsWith("Ping settings", ScanSteps.Problem(new ScanStep { Targets = [T("10.10.1.0/24", null)], Pings = 9 }));
        Assert.Null(ScanSteps.Problem(new ScanStep { Targets = [T("10.10.1.9/24", "HQ-ATL")] }));
        Assert.Equal("10.10.1.0/24", ScanSteps.Kept(new ScanStep { Targets = [T("10.10.1.9/24", "HQ-ATL"), T("10.10.1.0/24", "HQ-ATL")] }).Targets.Single().Cidr);
    }

    [Fact]
    public async Task Scan_now_scans_once_without_a_job_and_keeps_what_was_chosen()
    {
        using var app = new TestApp(data);
        app.Net.Hosts["10.10.1.1"] = new(true, 1, 64, [22, 53, 443], "74:AC:B9:1E:22:01", null, null, null);
        var admin = await app.SignedIn();
        var scan = app.Services.GetRequiredService<NetworkScan>();
        async Task<JsonElement> Page() => await admin.GetFromJsonAsync<JsonElement>("/api/network");
        async Task Done()
        {
            while (scan.Busy)
            {
                await Task.Delay(20);
            }
        }
        object Of(params string[] cidrs) => new { scan = new { targets = cidrs.Select(c => new { cidr = c, name = c }), pings = 2, watch = true } };

        var wrong = await admin.PostAsJsonAsync("/api/network/scan", Of("10.0.0.0/8"));
        var gone = await admin.PostAsJsonAsync("/api/network/scan", new { range = "10.10.1.0/30" });
        (await admin.PostAsJsonAsync("/api/network/scan", Of("10.10.1.0/30", "10.10.2.0/30"))).EnsureSuccessStatusCode();
        await Done();
        var page = await Page();
        (await admin.PostAsJsonAsync("/api/network/scan", new { range = "10.10.2.0/30" })).EnsureSuccessStatusCode();
        await Done();
        var offer = await admin.GetFromJsonAsync<JsonElement>("/api/network/offer");

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, gone.StatusCode);
        Assert.Equal("10.10.1.1", Assert.Single(page.GetProperty("devices").EnumerateArray()).GetProperty("ip").GetString());
        Assert.False(page.GetProperty("jobs").GetProperty("any").GetBoolean()); // no job was made
        Assert.Equal(["10.10.1.0/30", "10.10.2.0/30"], page.GetProperty("ranges").EnumerateArray().Select(r => r.GetProperty("cidr").GetString()));
        Assert.Equal(2, page.GetProperty("chosen").GetProperty("pings").GetInt32());
        Assert.False(page.GetProperty("chosen").GetProperty("watch").GetBoolean()); // only a job watches
        Assert.Equal(2, (await Page()).GetProperty("chosen").GetProperty("targets").GetArrayLength()); // one range scanned again leaves the choice alone
        Assert.Contains(offer.GetProperty("groups").EnumerateArray(), g => g.GetProperty("key").GetString() == ScanSteps.TypedGroup);
        scan.Reset();
        Assert.Empty((await Page()).GetProperty("ranges").EnumerateArray());
    }

    [Fact]
    public async Task Scanning_and_settings_take_their_own_permissions()
    {
        using var app = new TestApp(data);
        app.Net.Local = [new("10.10.1.0/24", "This network", "Ethernet on LAB01, address 10.10.1.5", false), new("10.8.0.0/24", "Work VPN", "VPN connection on LAB01, address 10.8.0.6", true)];
        var admin = await app.SignedIn();
        var role = (await (await admin.PostAsJsonAsync("/api/roles", new { name = "Viewer", color = "#5FD4A0" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Viewer", color = "#5FD4A0", permissions = new[] { "network.view" } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer1", password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();
        var viewer = await app.SignedIn("viewer1", "user password");

        var seen = await viewer.GetAsync("/api/network");
        var refused = await viewer.PostAsJsonAsync("/api/network/scan", new { });
        var noOffer = await viewer.GetAsync("/api/network/offer");
        var noReset = await viewer.PostAsJsonAsync("/api/network/reset", new { });
        var reset = await admin.PostAsJsonAsync("/api/network/reset", new { });
        var nothing = await admin.PostAsJsonAsync("/api/network/scan", new { });
        var community = await admin.PostAsJsonAsync("/api/network/settings", new { community = "lab-read" });
        var offer = await admin.GetFromJsonAsync<JsonElement>("/api/network/offer");

        Assert.Equal(HttpStatusCode.OK, seen.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await seen.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("jobs").GetProperty("list").ValueKind); // no jobs permission, no jobs
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noOffer.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noReset.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, nothing.StatusCode); // nothing is scanned until someone chooses what
        Assert.Equal("Choose the ranges to scan.", (await nothing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Equal("lab-read", (await community.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("community").GetString());
        var server = offer.GetProperty("groups")[0];
        Assert.Equal("This server", server.GetProperty("key").GetString());
        Assert.Equal([false, true], server.GetProperty("ranges").EnumerateArray().Select(r => r.GetProperty("vpn").GetBoolean()));
    }
}

/// <summary>A pretend network: what each address answers, this server's networks and its gateway.</summary>
public sealed class FakeNetProbe : INetProbe
{
    public sealed record Host(bool Pings, int? Ms, int? Ttl, int[] Ports, string? Mac, string? Dns, string? NetBios, string? Snmp);

    public Dictionary<string, Host> Hosts { get; } = [];

    public IReadOnlyList<LocalNet> Local { get; set; } = [];

    public string? Gateway { get; set; }

    private Host? Of(IPAddress ip) => Hosts.GetValueOrDefault(ip.ToString());

    public TimeSpan Pace { get; set; } = TimeSpan.Zero;

    // Each address pinged, in order, with its start time, and how long each ping was told to wait. Hold keeps a dead address from finishing until released, like its timeouts would.
    public List<(string Ip, long At)> Pinged { get; } = [];

    public List<TimeSpan> Waits { get; } = [];

    public TaskCompletionSource? Hold { get; set; }

    public async Task<(bool Alive, int? Ms, int? Ttl)> Ping(IPAddress ip, TimeSpan wait, CancellationToken stop)
    {
        lock (Pinged)
        {
            Pinged.Add((ip.ToString(), System.Diagnostics.Stopwatch.GetTimestamp()));
            Waits.Add(wait);
        }
        if (Hold is { } hold && Of(ip) is null)
        {
            await hold.Task;
        }
        return Of(ip) is { Pings: true } h ? (true, h.Ms, h.Ttl) : (false, (int?) null, (int?) null);
    }

    public Task<bool?> Tcp(IPAddress ip, int port, CancellationToken stop) => Task.FromResult(Of(ip) is { } h ? h.Ports.Contains(port) ? true : (bool?) false : null);

    public Dictionary<string, string> Arp() => Hosts.Where(h => h.Value.Mac is not null).ToDictionary(h => h.Key, h => h.Value.Mac!);

    // Addresses whose DNS lookup never returns and ignores cancellation: a device that is slow at everything.
    public HashSet<string> Stuck { get; } = [];

    public Task<string?> Dns(IPAddress ip, CancellationToken stop) => Stuck.Contains(ip.ToString()) ? new TaskCompletionSource<string?>().Task : Task.FromResult(Of(ip)?.Dns);

    public Task<(string? Name, string? Mac)> NetBios(IPAddress ip, CancellationToken stop) => Task.FromResult((Of(ip)?.NetBios, Of(ip)?.NetBios is null ? null : Of(ip)?.Mac));

    public Task<(string? Descr, string? Name)> Snmp(IPAddress ip, string community, CancellationToken stop) => Task.FromResult((Of(ip)?.Snmp, (string?) null));

    // What a device says about itself: its web page by address and port, its certificate and its SSH banner by address.
    public Dictionary<string, string> Pages { get; } = [];

    public Dictionary<string, string> Certificates { get; } = [];

    public Dictionary<string, string> Banners { get; } = [];

    public Task<string?> Page(IPAddress ip, int port, bool tls, CancellationToken stop) => Task.FromResult(Pages.GetValueOrDefault($"{ip}:{port}"));

    public Task<string?> Certificate(IPAddress ip, int port, CancellationToken stop) => Task.FromResult(Certificates.GetValueOrDefault(ip.ToString()));

    public Task<string?> Banner(IPAddress ip, int port, CancellationToken stop) => Task.FromResult(Banners.GetValueOrDefault(ip.ToString()));

    public IReadOnlyList<string> Gateways() => Gateway is null ? [] : [Gateway];

    public IReadOnlyList<LocalNet> LocalNetworks() => Local;
}
