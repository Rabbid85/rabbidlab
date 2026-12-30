using System.Text;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class DeviceReadingTests
{
    private const double Gigabyte = 1024.0 * 1024 * 1024;

    private const string Pools = """
        [{"name":"tank","status":"DEGRADED","healthy":false,"size":4000,"free":1000,
          "scan":{"function":"SCRUB","state":"FINISHED","end_time":{"$date":1766275200000}},
          "topology":{"data":[{"type":"RAIDZ2","status":"DEGRADED","children":[
            {"type":"DISK","status":"ONLINE","disk":"sda"},{"type":"DISK","status":"FAULTED","disk":"sdb"},
            {"type":"DISK","status":"UNAVAIL","disk":null,"unavail_disk":{"name":"sdq","serial":"GONE1"}}]}],
            "spare":[{"type":"DISK","status":"AVAIL","disk":"sdc"}]}}]
        """;

    private static readonly Dictionary<string, string> TrueNasAnswers = new()
    {
        ["system.info"] = """
            {"version":"TrueNAS-25.10.1","hostname":"truenas","uptime_seconds":5529600.5,"cores":24,"system_serial":"9ABC123",
            "system_product":"PowerEdge R730xd"}
            """,
        ["pool.query"] = Pools,
        ["pool.dataset.query"] = """[{"id":"tank","used":{"parsed":1500},"available":{"parsed":500}}]""",
        ["boot.get_state"] = """
            {"name":"boot-pool","status":"ONLINE","healthy":true,"size":100,"free":60,"topology":{"data":[{"type":"DISK",
            "status":"ONLINE","disk":"sdd"}]}}
            """,
        ["disk.query"] = """
            [{"name":"sda","serial":"A1","size":12000,"model":"WD120EFBX"},{"name":"sdb","serial":"B1","size":12000,"model":"WD120EFBX"},
            {"name":"sdc","serial":"C1","size":12000,"model":null}]
            """,
        ["disk.temperatures"] = """{"sda":36,"sdb":null,"sdc":31}""",
        ["vm.query"] = """
            [{"name":"home-assistant","memory":8192,"status":{"state":"RUNNING"}},
            {"name":"win11-test","memory":4096,"status":{"state":"STOPPED"}}]
            """,
        ["app.query"] = """[{"id":"plex","name":"plex","state":"RUNNING"},{"id":"pihole","name":"pihole","state":"STOPPED"}]""",
        ["pool.snapshottask.query"] = """
            [{"dataset":"tank/media","lifetime_value":2,"lifetime_unit":"WEEK","state":{"state":"FINISHED",
            "datetime":{"$date":1766275200000}}}]
            """,
        ["replication.query"] = """[{"name":"offsite","target_dataset":"backup/tank","state":{"state":"ERROR"}}]""",
    };

    private static readonly Dictionary<string, string> TrueNasLive = new()
    {
        ["reporting.realtime"] = $$$"""
            {"cpu":{"cpu":{"usage":11.4}},"memory":{"physical_memory_total":{{{128 * Gigabyte}}},
            "physical_memory_available":{{{40 * Gigabyte}}},"arc_size":{{{60 * Gigabyte}}}}}
            """,
        ["app.stats"] = $$"""[{"app_name":"plex","cpu_usage":9,"memory":{{4 * Gigabyte}}}]""",
    };

    private static Sensor At(string kind, string address) => new() { Id = "s", Kind = kind, Target = address };

    [Fact]
    public async Task TrueNAS_is_read_over_its_websocket_with_pools_disks_memory_VMs_and_apps()
    {
        await using var truenas = new FakeTrueNas(TrueNasAnswers, TrueNasLive);

        var probe = await TrueNas.Check(At("nas", truenas.Address), new Login(null, FakeTrueNas.Key), CancellationToken.None);
        var wrong = await TrueNas.Check(At("nas", truenas.Address), new Login(null, "2-old"), CancellationToken.None);

        Assert.False(wrong.Ok);
        Assert.Equal("Sign-in failed: check the API key", wrong.Note);
        Assert.False(probe.Ok);
        Assert.Equal("Pool health: tank DEGRADED · boot-pool ONLINE", probe.Note);

        var device = probe.Reading!;
        Assert.Equal("TrueNAS-25.10.1", device.Os);
        Assert.Equal(["9ABC123"], device.Serials);
        Assert.Equal(11.4, device.Cpu);

        var tank = device.Stores[0];
        Assert.Equal((2000, 1500), (tank.Size, tank.Used)); // what fits on it, not the parity too
        Assert.Equal(("bad", "Degraded", "RAIDZ2"), (tank.State, tank.Problem, tank.Layout));
        Assert.Equal(new DateTime(2025, 12, 21, 0, 0, 0, DateTimeKind.Utc), tank.Scrubbed);
        Assert.Equal("Stripe", device.Stores[1].Layout);

        Assert.Equal(["sda", "sdb", "sdc", "sdq"], device.Disks.Select(disk => disk.Name));
        Assert.Equal(["ok", "bad", "ok", "bad"], device.Disks.Select(disk => disk.State));
        Assert.Equal(36, device.Disks[0].Celsius);
        Assert.Null(device.Disks[1].Celsius);

        // ZFS gives its cache back, so it doesn't count as used
        var memory = device.Memory!;
        Assert.Equal(22, memory.Percent);
        Assert.Equal(60 * Gigabyte, memory.Cache);
        Assert.Equal([12 * Gigabyte, 16 * Gigabyte], memory.Parts.Select(part => part.Size));

        Assert.Equal([true, false], device.Vms.Select(vm => vm.On));
        Assert.Equal(4 * Gigabyte, device.Apps[0].Memory);
        Assert.Equal("2 weeks", device.Snapshots.Single().Kept);
        Assert.Equal(("bad", "backup/tank"), (device.Replication.Single().State, device.Replication.Single().To));
    }

    [Fact]
    public async Task A_key_that_can_only_read_pools_still_gives_the_pools()
    {
        var few = new Dictionary<string, string> { ["system.info"] = TrueNasAnswers["system.info"], ["pool.query"] = Pools };
        await using var truenas = new FakeTrueNas(few, []);

        var probe = await TrueNas.Check(At("nas", truenas.Address), new Login(null, FakeTrueNas.Key), CancellationToken.None);

        Assert.Equal(["pools", "disks", "space"], probe.Parts!.Select(part => part.Key));
        Assert.Equal((4000, 3000), (probe.Reading!.Stores[0].Size, probe.Reading.Stores[0].Used));
        Assert.Null(probe.Reading.Memory);
        Assert.Empty(probe.Reading.Vms);
    }

    [Fact]
    public async Task A_TrueNAS_key_never_goes_out_over_plain_http()
    {
        var probe = await TrueNas.Check(At("nas", "http://192.0.2.9"), new Login(null, FakeTrueNas.Key), CancellationToken.None);

        Assert.False(probe.Ok);
        Assert.Contains("Use https://", probe.Note);
    }

    [Fact]
    public async Task A_single_ESXi_host_is_the_device_itself()
    {
        using var esxi = new FakeVSphere(isVCenter: false);

        var probe = await VMware.Check(
            At("vmware", $"http://127.0.0.1:{esxi.Port}"),
            new Login("monitor", "secret"),
            CancellationToken.None);

        var device = probe.Reading!;
        Assert.Equal("VMware ESXi 8.0.3 build-24022510", device.Os);
        Assert.Equal("PowerEdge R740", device.Model);
        Assert.Contains("7TAG123", device.Serials);
        Assert.Equal(25, device.Cpu);
        Assert.Equal(["datastore1"], device.Stores.Select(store => store.Name));
        Assert.Equal(("ok", "VMFS"), (device.Stores[0].Full, device.Stores[0].Layout));
        Assert.Equal(["DC01", "old-dc"], device.Vms.Select(vm => vm.Name)); // the template isn't one of them
        Assert.Equal([true, false], device.Vms.Select(vm => vm.On));
        Assert.Equal(8 * Gigabyte, device.Vms[0].Memory);
        Assert.Equal(50, device.Memory!.Percent);
        Assert.Empty(device.Hosts);
    }

    [Fact]
    public async Task A_vCenter_has_a_reading_for_every_host()
    {
        using var vcenter = new FakeVSphere();

        var probe = await VMware.Check(
            At("vmware", $"http://127.0.0.1:{vcenter.Port}"),
            new Login("monitor", "secret"),
            CancellationToken.None);

        var device = probe.Reading!;
        Assert.Equal("Cluster", device.FactsName);
        Assert.Equal(["1 of 2", "1 on, 1 off", "1 warning"], device.Facts.Select(fact => fact.Value));
        Assert.Equal(["esx01", "192.0.2.21"], device.Hosts[0].Addresses);
        Assert.Equal(2, device.Hosts[0].Reading.Vms.Count);
        Assert.Equal("Memory", probe.Parts!.Single(part => part.Key == "memory").Name);
        Assert.Equal("esx01 50 % used", probe.Parts!.Single(part => part.Key == "memory").Now);
    }

    [Fact]
    public async Task UniFi_gives_the_gateway_the_clients_and_what_is_offline()
    {
        static (string, byte[]) J(string json) => ("application/json", Encoding.UTF8.GetBytes(json));
        const string api = "/proxy/network/integration/v1";
        using var console = new LinksTests.TinySite(
            new()
            {
                [$"{api}/info"] = J("""{"applicationVersion":"9.5.21"}"""),
                [$"{api}/sites?offset=0"] = J("""{"totalCount":1,"data":[{"id":"home","name":"Default"}]}"""),
                [$"{api}/sites/home/devices?offset=0"] = J("""
                {"totalCount":3,"data":[
                  {"id":"gw","name":"Gateway","model":"UDM Pro","state":"ONLINE","features":["switching"]},
                  {"id":"ap","name":"Attic","model":"U6 Pro","state":"OFFLINE","features":["accessPoint"],"firmwareUpdatable":true},
                  {"id":"sw","name":"Rack","model":"USW Pro 24","state":"ONLINE","features":["switching"]}]}
                """),
                [$"{api}/sites/home/clients?offset=0"] = J(
                    """{"totalCount":2,"data":[{"id":"1","type":"WIRED"},{"id":"2","type":"WIRELESS"}]}"""),
                [$"{api}/sites/home/devices/gw/statistics/latest"] = J(
                    """
                        {"uptimeSec":1641600,"cpuUtilizationPct":17.5,"memoryUtilizationPct":57,"uplink":{"txRateBps":22000000,
                        "rxRateBps":184000000}}
                        """),
            });

        var probe = await UniFi.Check(At("unifi", $"http://127.0.0.1:{console.Port}"), new Login(null, "key"), CancellationToken.None);

        Assert.False(probe.Ok);
        Assert.Equal("Devices: 2 of 3 online · Attic is offline", probe.Note);

        var device = probe.Reading!;
        Assert.Equal(("UniFi Network 9.5.21", "UDM Pro"), (device.Os, device.Model));
        Assert.Equal(new TrafficReading(184000000, 22000000), device.Internet);
        Assert.Equal(57, device.Memory!.Percent);
        Assert.Equal(["2, 1 on Wi-Fi", "0 of 1 online", "1 of 1 online", "1 device"], device.Facts.Select(fact => fact.Value));
    }

    // --- which checks are one device ---
    private static Sensor Make(string id, string kind, string target, string? partOf = null) =>
        new() { Id = id, Kind = kind, Target = target, PartOf = partOf };

    private static Dictionary<string, string> HeadsOf(List<Sensor> sensors, Dictionary<string, DeviceReading> readings)
    {
        var devices = new SensorDevices(sensors, sensor => readings.GetValueOrDefault(sensor.Id));
        return sensors.ToDictionary(sensor => sensor.Id, sensor => devices.HeadOf(sensor).Id);
    }

    [Fact]
    public void A_page_its_sign_in_and_the_iDRAC_of_that_server_are_one_device()
    {
        var heads = HeadsOf(
            [
                Make("nas", "nas", "192.0.2.23"),
                Make("nas-page", "web", "https://192.0.2.23/"),
                Make("plex", "web", "http://192.0.2.23:32400/"),
                Make("ping", "ping", "192.0.2.23"),
                Make("idrac", "hw", "192.0.2.14"),
                Make("idrac-page", "web", "https://192.0.2.14/"),
                Make("other-idrac", "hw", "192.0.2.15"),
            ],
            new()
            {
                ["nas"] = new DeviceReading { Serials = ["9ABC123"] },
                ["idrac"] = new DeviceReading { Serials = ["9abc123", "CN701"] },
                ["other-idrac"] = new DeviceReading { Serials = ["0000000", "None"] },
            });

        Assert.Equal("nas-page", heads["nas"]);
        Assert.Equal("nas-page", heads["nas-page"]);
        Assert.Equal("nas-page", heads["idrac"]);
        Assert.Equal("nas-page", heads["idrac-page"]);
        Assert.Equal("plex", heads["plex"]); // an app on the NAS isn't the NAS
        Assert.Equal("ping", heads["ping"]);
        Assert.Equal("other-idrac", heads["other-idrac"]);
    }

    [Fact]
    public void A_host_page_gets_what_its_vCenter_knows_and_with_that_its_iDRAC()
    {
        var host = new DeviceReading { Os = "VMware ESXi 8", Serials = ["7TAG123"] };
        List<Sensor> sensors =
        [
            Make("vcenter", "vmware", "192.0.2.19"),
            Make("esx01", "web", "https://192.0.2.21/"),
            Make("idrac", "hw", "192.0.2.11"),
        ];
        var readings = new Dictionary<string, DeviceReading>
        {
            ["vcenter"] = new() { Hosts = [new HostReading(["esx01.lab", "192.0.2.21"], host)] },
            ["idrac"] = new() { Serials = ["7TAG123"] },
        };

        var devices = new SensorDevices(sensors, sensor => readings.GetValueOrDefault(sensor.Id));

        Assert.Same(host, devices.LentTo(sensors[1])!.Host.Reading);
        Assert.Equal("esx01", devices.HeadOf(sensors[2]).Id);
        Assert.Equal("vcenter", devices.HeadOf(sensors[0]).Id);
    }

    [Fact]
    public void What_was_picked_by_hand_beats_what_we_worked_out()
    {
        var heads = HeadsOf(
            [
                Make("nas", "nas", "192.0.2.23"),
                Make("page", "web", "https://192.0.2.23/", partOf: "page"),
                Make("ups", "snmp", "192.0.2.40", partOf: "nas"),
            ],
            []);

        Assert.Equal("page", heads["page"]);
        Assert.Equal("nas", heads["nas"]);
        Assert.Equal("nas", heads["ups"]);
    }
}
