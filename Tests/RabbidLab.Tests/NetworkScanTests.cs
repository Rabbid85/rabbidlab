using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>scans that keep what they find, and the checks between them</summary>
public sealed class NetworkScanTests : IDisposable
{
    private const string Lab = "10.10.1.0/24";
    private const string GatewayMac = "74:AC:B9:1E:22:01";
    private const string PrinterMac = "3C:52:82:6A:10:F4";
    private const string LaptopMac = "A4:BB:6D:21:9C:40";

    private static readonly FakeNetProbe.Host Gateway = new(true, 1, 64, [22, 53, 443], GatewayMac, null, null, null);
    private static readonly FakeNetProbe.Host Printer = new(true, 3, 64, [9100, 631], PrinterMac, null, null, "HP LaserJet Pro M404");

    private readonly string data = Directory.CreateTempSubdirectory("rabbidlab-net-").FullName;
    private readonly TestApp app;

    public NetworkScanTests() => app = new TestApp(data);

    public void Dispose()
    {
        app.Dispose();
        Directory.Delete(data, recursive: true);
    }

    private FakeNetProbe Net => app.Net;

    private NetworkScan Scan => app.Services.GetRequiredService<NetworkScan>();

    [Fact]
    public async Task A_scan_keeps_what_it_finds_marks_new_devices_and_what_went_quiet()
    {
        Net.Gateway = "10.10.1.1";
        Net.Hosts["10.10.1.1"] = Gateway;
        Net.Hosts["10.10.1.10"] = new(true, 1, 128, [53, 88, 135, 389, 445], "00:50:56:B0:64:14", "dc01.contoso.com", "DC01", null);
        Net.Hosts["10.10.1.50"] = new(false, null, null, [445, 135], LaptopMac, null, "GREG-LT", null); // blocks ping

        await Scan.RunNow(Lab);
        Net.Hosts["10.10.1.60"] = Printer;
        Net.Hosts.Remove("10.10.1.50");
        await Scan.RunNow(Lab);

        var devices = Scan.Devices().ToDictionary(d => d.GetProperty("ip").GetString()!);
        Assert.Equal(["10.10.1.1", "10.10.1.10", "10.10.1.50", "10.10.1.60"], devices.Keys);
        Assert.Equal("router", devices["10.10.1.1"].GetProperty("kind").GetString());
        Assert.Equal("Ubiquiti", devices["10.10.1.1"].GetProperty("vendor").GetString());
        Assert.Equal(Lab, devices["10.10.1.1"].GetProperty("range").GetString());
        Assert.Equal(JsonValueKind.Null, devices["10.10.1.1"].GetProperty("page").ValueKind); // not asked
        Assert.Equal("server", devices["10.10.1.10"].GetProperty("kind").GetString());
        Assert.Equal("dc01", devices["10.10.1.10"].GetProperty("name").GetString());
        Assert.Equal("pc", devices["10.10.1.50"].GetProperty("kind").GetString());
        Assert.False(devices["10.10.1.50"].IsOnline());
        Assert.False(devices["10.10.1.10"].GetProperty("isNew").GetBoolean()); // the first scan marks nothing
        Assert.True(devices["10.10.1.60"].GetProperty("isNew").GetBoolean());
        Assert.Equal("printer", devices["10.10.1.60"].GetProperty("kind").GetString());

        var joined = app.Services.GetRequiredService<ActivityLog>().Recent().Where(entry => entry.Action == "network.new").ToList();
        Assert.Contains("10.10.1.60", Assert.Single(joined).Title);
        Assert.Equal("net.new", AlertFacts.FromActivity(joined[0])?.Event);
    }

    [Fact]
    public async Task A_device_that_never_answers_its_questions_cannot_hold_the_scan_up()
    {
        Net.Hosts["10.10.1.20"] = new(true, 2, 128, [135, 445], LaptopMac, "pc20.contoso.com", null, null);
        await Scan.RunNow(Lab);

        Net.Stuck.Add("10.10.1.20");
        var timer = Stopwatch.StartNew();
        await Scan.RunNow(Lab);

        var device = Scan.Device(LaptopMac);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(15), $"the scan took {timer.Elapsed}");
        Assert.True(device.IsOnline());
        Assert.Equal("pc", device.GetProperty("kind").GetString()); // still what the last scan learned
        Assert.Equal("pc20", device.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Addresses_take_their_turn_in_order_at_a_steady_pace()
    {
        Net.Pace = TimeSpan.FromMilliseconds(20);

        await Scan.RunNow("10.10.1.0/29");

        Assert.Equal(["10.10.1.1", "10.10.1.2", "10.10.1.3", "10.10.1.4", "10.10.1.5", "10.10.1.6"], Net.Pinged.Select(p => p.Ip));
        // five paces are 100 ms, and a turn may start 4 ms early
        Assert.True(Stopwatch.GetElapsedTime(Net.Pinged[0].At, Net.Pinged[^1].At) >= TimeSpan.FromMilliseconds(80));
    }

    [Fact]
    public async Task Each_address_gets_the_pings_and_timeout_the_job_asks_for()
    {
        Net.Hosts["10.10.1.1"] = Gateway;

        await Scan.RunNow("10.10.1.0/30", new ScanOptions(Timeout: 2500, Pings: 3));

        Assert.Single(Net.Pinged, p => p.Ip == "10.10.1.1"); // answered the first
        Assert.Equal(3, Net.Pinged.Count(p => p.Ip == "10.10.1.2"));
        Assert.All(Net.Waits, wait => Assert.Equal(TimeSpan.FromMilliseconds(2500), wait));
    }

    [Fact]
    public async Task A_scan_asks_devices_what_they_say_about_themselves_only_when_the_job_says_to()
    {
        const string mac = "00:11:32:AB:CD:01";
        const string certificate = "For nas01.contoso.com, self-signed, until Jan 1, 2030";
        Net.Hosts["10.10.1.5"] = new(true, 1, 64, [22, 443, 5001], mac, null, null, null);
        Net.Pages["10.10.1.5:443"] = "<html><head><title>  Synology\n DiskStation &amp; more</title></head><body>Synology</body></html>";
        Net.Certificates["10.10.1.5"] = certificate;
        Net.Banners["10.10.1.5"] = "SSH-2.0-OpenSSH_8.2p1";

        await Scan.RunNow("10.10.1.0/29");
        var plain = Scan.Device(mac);
        await Scan.RunNow("10.10.1.0/29", new ScanOptions(Deep: true));
        var deep = Scan.Device(mac);

        Assert.Equal(JsonValueKind.Null, plain.GetProperty("page").ValueKind);
        Assert.Equal("Synology DiskStation & more", deep.GetProperty("page").GetString());
        Assert.Equal(certificate, deep.GetProperty("certificate").GetString());
        Assert.Equal("SSH-2.0-OpenSSH_8.2p1", deep.GetProperty("ssh").GetString());
        Assert.Equal("Synology NAS", deep.GetProperty("product").GetString());
    }

    [Fact]
    public async Task A_scan_says_where_the_ping_has_got_to_and_what_has_answered()
    {
        Net.Hosts["10.10.1.1"] = Gateway;
        Net.Hold = new TaskCompletionSource();
        var countAtEnd = -1;
        Scan.Ended += () => countAtEnd = Scan.LastFound;

        Assert.True(Scan.Start("admin", NetworkScanSteps.RangeOf(Lab)));
        // the gateway answers, and the 96 after it are as many as go at once
        for (var i = 0; i < 300 && Scan.Page().GetProperty("ranges")[0].GetProperty("at").GetInt32() < 97; i++)
        {
            await Task.Delay(10);
        }
        var held = Scan.Page();

        var range = held.GetProperty("ranges")[0];
        Assert.Equal(97, range.GetProperty("at").GetInt32());
        Assert.Equal(1, range.GetProperty("done").GetInt32());
        Assert.Equal(["10.10.1.1"], held.GetProperty("scan").GetProperty("up").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(1, held.GetProperty("scan").GetProperty("found").GetInt32());
        Assert.False(Scan.Start("admin", NetworkScanSteps.RangeOf("10.10.2.0/24")));

        Net.Hold.SetResult();
        for (var i = 0; i < 300 && countAtEnd < 0; i++)
        {
            await Task.Delay(10);
        }
        Assert.False(Scan.Busy);
        Assert.Equal(1, countAtEnd);
    }

    [Fact]
    public async Task Watching_checks_found_devices_between_scans()
    {
        Net.Hosts["10.10.1.1"] = Gateway;
        Net.Hosts["10.10.1.50"] = new(false, null, null, [443], LaptopMac, null, null, null);
        Net.Hosts["10.10.1.60"] = Printer;
        await Scan.RunNow(Lab);

        Net.Hosts.Remove("10.10.1.1");
        var printers = await Scan.Check([Lab], CancellationToken.None);

        Assert.False(Scan.Device(GatewayMac).IsOnline());
        Assert.True(Scan.Device(LaptopMac).IsOnline()); // blocks ping
        Assert.True(Scan.Device(PrinterMac).IsOnline());
        Assert.Equal("10.10.1.60", Assert.Single(printers).Ip);
        Assert.Empty(await Scan.Check(["10.10.9.0/24"], CancellationToken.None));
    }

    [Fact]
    public async Task Scanning_a_device_again_finds_it_by_any_port_a_scan_would()
    {
        // no ping and no ARP, only https
        Net.Hosts["10.10.1.70"] = new(false, null, null, [443], null, null, "KIOSK", null);
        await Scan.RunNow(Lab);
        var id = Scan.Devices().Single().GetProperty("id").GetString()!;

        await Scan.Rescan([id], CancellationToken.None);
        var stillThere = Scan.Devices().Single();
        Net.Hosts.Clear();
        await Scan.Rescan([id], CancellationToken.None);

        Assert.True(stillThere.IsOnline());
        Assert.Equal(443, Assert.Single(stillThere.GetProperty("ports").EnumerateArray()).GetInt32());
        Assert.False(Scan.Devices().Single().IsOnline());
    }

    [Fact]
    public async Task A_device_whose_address_went_to_another_one_is_offline()
    {
        Net.Hosts["10.10.1.50"] = new(true, 1, 128, [445], LaptopMac, null, "GREG-LT", null);
        await Scan.RunNow(Lab);

        Net.Hosts["10.10.1.50"] = Printer;
        await Scan.RunNow(Lab);
        var afterScan = Scan.Device(LaptopMac);
        await Scan.Check([Lab], CancellationToken.None);
        var afterCheck = Scan.Device(LaptopMac);
        await Scan.Rescan([afterCheck.GetProperty("id").GetString()!], CancellationToken.None);

        Assert.False(afterScan.IsOnline());
        Assert.False(afterCheck.IsOnline());
        Assert.False(Scan.Device(LaptopMac).IsOnline());
        Assert.True(Scan.Device(PrinterMac).IsOnline());
        Assert.Equal(2, Scan.Devices().Count);
    }

    [Fact]
    public async Task A_device_that_moved_keeps_its_row()
    {
        Net.Hosts["10.10.1.60"] = Printer;
        await Scan.RunNow(Lab);

        Net.Hosts.Remove("10.10.1.60");
        Net.Hosts["10.10.1.61"] = Printer;
        await Scan.RunNow(Lab);

        var device = Assert.Single(Scan.Devices());
        Assert.Equal("10.10.1.61", device.GetProperty("ip").GetString());
        Assert.False(device.GetProperty("isNew").GetBoolean());
    }

    [Fact]
    public void Devices_from_an_old_file_move_onto_their_ranges_cidr()
    {
        var path = Path.Combine(data, "network.json");
        File.WriteAllText(path, """
            { "ranges": [ { "id": "r1", "name": "This network", "cidr": "10.10.1.0/24" } ], "schedule": "day", "seeded": true,
              "devices": [ { "id": "d1", "ip": "10.10.1.7", "range": "r1", "kind": "pc", "online": true } ] }
            """);

        var device = Assert.Single(Scan.Devices());

        Assert.Equal(Lab, device.GetProperty("range").GetString());
        Assert.DoesNotContain("\"ranges\": [", File.ReadAllText(path));
    }

    [Fact]
    public async Task Reset_removes_what_was_found_and_the_next_scan_marks_nothing_new()
    {
        Net.Hosts["10.10.1.1"] = Gateway;
        await Scan.RunNow(Lab);
        Net.Hosts["10.10.1.60"] = Printer;
        await Scan.RunNow(Lab);
        Assert.Contains(Scan.Devices(), d => d.GetProperty("isNew").GetBoolean());
        Assert.Equal(JsonValueKind.String, Scan.Page().GetProperty("ranges")[0].GetProperty("last").ValueKind);

        Assert.Equal(2, Scan.Reset());

        var page = Scan.Page();
        Assert.Empty(Scan.Devices());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("lastScan").ValueKind);
        Assert.Equal(JsonValueKind.Null, page.GetProperty("ranges")[0].GetProperty("last").ValueKind);
        await Scan.RunNow(Lab);
        Assert.Equal(2, Scan.Devices().Count);
        Assert.DoesNotContain(Scan.Devices(), d => d.GetProperty("isNew").GetBoolean());
    }
}
