using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class SensorsTests : AppTests
{
    private static JsonElement Named(JsonElement view, string name) => view.Items("sensors").First(s => s.Text("name") == name);

    [Fact]
    public async Task A_server_card_lists_the_watched_parts_its_last_check_found_and_drops_them_when_it_stops_answering()
    {
        var admin = await App.SignedIn();
        var typed = new { name = "iDRAC read-only", username = "monitor", password = "hunter2" };
        await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "hw",
            target = "192.0.2.12",
            name = "idrac-esxi02",
            newLogin = typed,
            watch = new[] { "power", "fans" },
        }).Ok();
        var sensors = App.Services.GetRequiredService<Sensors>();
        var target = sensors.All().Single().Target;
        App.Probe.Finds[target] = new Probe(true, 900, "Power supplies: 1 of 2 OK", Warn: true, Parts: [
            new("power", "Power supplies", "1 of 2 OK · PSU 2 Critical", "warn"),
            new("fans", "Fans", "6 of 6 OK", "ok"),
            new("temps", "Temperature", "Inlet 22 °C", "ok"),
        ]);

        App.Clock.Advance(TimeSpan.FromMinutes(1));
        await sensors.Tick(CancellationToken.None);
        var found = Named(await admin.GetJson("/api/sensors"), "idrac-esxi02");
        App.Probe.Finds[target] = new Probe(false, Note: "No reply");
        App.Clock.Advance(TimeSpan.FromMinutes(5));
        await sensors.Tick(CancellationToken.None);
        admin = await App.SignedIn();
        var lost = Named(await admin.GetJson("/api/sensors"), "idrac-esxi02");

        Assert.Equal(["power", "fans"], found.Items("parts").Select(p => p.Text("key")));
        Assert.Equal("warn", found.GetProperty("parts")[0].Text("state"));
        Assert.Equal(JsonValueKind.Null, lost.GetProperty("parts").ValueKind);
    }

    [Fact]
    public async Task The_numbers_a_servers_parts_report_are_kept_for_an_hour_for_its_charts()
    {
        var admin = await App.SignedIn();
        var typed = new { name = "iDRAC read-only", username = "monitor", password = "hunter2" };
        await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "hw",
            target = "192.0.2.12",
            name = "idrac-esxi02",
            newLogin = typed,
            watch = new[] { "temps", "fans" },
        }).Ok();
        var sensors = App.Services.GetRequiredService<Sensors>();
        var target = sensors.All().Single().Target;
        foreach (var said in new[] { "Inlet 22 °C · exhaust 38 °C", "Highest 61 °C (CPU1 Temp)" })
        {
            App.Probe.Finds[target] = new Probe(true, 900, Parts: [
                new("fans", "Fans", "6 of 6 OK", "ok"),
                new("temps", "Temperature", said, "ok"),
                new("space", "Free space", "tank has 41 % free", "ok"),
            ]);
            App.Clock.Advance(TimeSpan.FromMinutes(5));
            await sensors.Tick(CancellationToken.None);

        }

        admin = await App.SignedIn();
        var series = Named(await admin.GetJson("/api/sensors"), "idrac-esxi02").GetProperty("series");

        // The hottest of what it said each time. A part that only says words has none, and neither has one it does not watch.
        Assert.Equal(new[] { 38.0, 61.0 }, series.Items("temps").Select(n => n.GetDouble()));
        Assert.Equal(new[] { "temps" }, series.EnumerateObject().Select(p => p.Name));

        // Past an hour they are gone.
        App.Probe.Finds[target] = new Probe(false, Note: "No reply");
        App.Clock.Advance(TimeSpan.FromMinutes(61));
        await sensors.Tick(CancellationToken.None);
        admin = await App.SignedIn();
        Assert.Empty(Named(await admin.GetJson("/api/sensors"), "idrac-esxi02").GetProperty("series").EnumerateObject());
    }

    [Theory]
    [InlineData("temps", "Inlet 24 °C · exhaust 41 °C", 41.0)]
    [InlineData("temps", "Highest 71 °C (CPU2 Temp)", 71.0)]
    [InlineData("space", "Warn below 10 % · tank has 41 % free", 41.0)]
    [InlineData("battery", "97 %", 97.0)]
    [InlineData("fans", "6 of 6 OK", null)]
    [InlineData("temps", "Not reported", null)]
    public void A_parts_number_is_read_from_what_it_says(string key, string says, double? number) =>
        Assert.Equal(number, ProbePart.Number(key, says));

    [Fact]
    public async Task A_device_keeps_its_name_group_and_columns_through_an_edit_and_can_hand_them_to_the_rest()
    {
        var admin = await App.SignedIn();
        var typed = new { name = "iDRAC read-only", username = "monitor", password = "hunter2" };
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "hw", target = "192.0.2.12", name = "idrac-a", newLogin = typed }).Ok();
        var view = await admin.GetJson("/api/sensors");
        var first = Named(view, "idrac-a").Text("id");
        var login = Named(view, "idrac-a").Text("login");
        view = await admin.PostAsJsonAsync("/api/sensors", new { kind = "hw", target = "192.0.2.13", name = "idrac-b", login }).Json();
        var second = Named(view, "idrac-b").Text("id");

        var columns = new[] { new[] { "hardware" }, ["disks", "cpu"], [], [] };
        var noName = await admin.PostAsJsonAsync($"/api/sensors/{first}/device", new { name = " ", columns });
        view = await admin.PostAsJsonAsync($"/api/sensors/{first}/device", new { name = "Host A", group = "Rack", columns }).Json();
        var untouched = Named(view, "idrac-b").GetProperty("shows").ValueKind;
        view = await admin.PostAsJsonAsync($"/api/sensors/{first}", new
        {
            kind = "hw",
            target = "192.0.2.12",
            name = "Host A2",
            group = "Rack",
            login,
        }).Json();
        var kept = Named(view, "Host A2").GetProperty("shows")[1].EnumerateArray().Select(part => part.GetString()).ToList();
        view = await admin.PostAsJsonAsync($"/api/sensors/{first}/device", new { name = "Host A2", columns, same = true }).Json();
        var handed = Named(view, "idrac-b").GetProperty("shows")[0][0].GetString();
        view = await admin.PostAsJsonAsync($"/api/sensors/{second}/partof", new { device = first }).Json();
        var joined = Named(view, "idrac-b").Text("device");
        var head = await admin.PostAsJsonAsync($"/api/sensors/{first}/partof", new { });
        view = await admin.PostAsJsonAsync($"/api/sensors/{second}/partof", new { }).Json();

        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        Assert.Equal(JsonValueKind.Null, untouched);
        Assert.Equal(["disks", "cpu"], kept);
        Assert.Equal("hardware", handed);
        Assert.Equal(first, joined);
        Assert.Equal(HttpStatusCode.BadRequest, head.StatusCode);
        Assert.Equal(second, Named(view, "idrac-b").Text("device"));
    }

    [Fact]
    public async Task Every_check_of_a_device_moves_to_the_group_and_a_new_one_can_join_it_right_away()
    {
        var admin = await App.SignedIn();
        var view = await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "ping",
            target = "192.0.2.20",
            name = "nas",
            group = "Lab",
        }).Json();
        var nas = Named(view, "nas").Text("id");
        view = await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "port",
            target = "192.0.2.21",
            port = 443,
            name = "nas port",
            group = "Ports",
            partOf = nas,
        }).Json();
        var joined = Named(view, "nas port").Text("device");

        view = await admin.PostAsJsonAsync($"/api/sensors/{nas}/device", new { name = "nas1", group = "Lab" }).Json();
        var sameGroup = Named(view, "nas port").Text("group");
        view = await admin.PostAsJsonAsync($"/api/sensors/{nas}/device", new { name = "nas1", group = "Storage" }).Json();
        var changed = Named(view, "nas port").Text("group");
        view = await admin.PostAsJsonAsync($"/api/sensors/{nas}/move", new { group = "Rack" }).Json();

        Assert.Equal(nas, joined);
        Assert.Equal("Ports", sameGroup);
        Assert.Equal("Storage", changed);
        Assert.Equal("Rack", Named(view, "nas1").Text("group"));
        Assert.Equal("Rack", Named(view, "nas port").Text("group"));
    }

    [Fact]
    public async Task A_web_page_can_need_a_good_status_or_text_and_a_name_an_address()
    {
        using var site = new LinksTests.TinySite(new() { ["/"] = ("text/html", "<h1>Welcome to the NAS</h1>"u8.ToArray()) });
        var probe = new NetworkProbe(TimeProvider.System);
        Task<Probe> Web(string path, string? expect, string? text = null) => probe.Check(
            new Sensor { Kind = "web", Target = $"http://127.0.0.1:{site.Port}{path}", Expect = expect, Text = text },
            CancellationToken.None);

        Assert.True((await Web("/missing", null)).Ok); // a 404 is the site answering
        Assert.False((await Web("/missing", "ok")).Ok);
        Assert.True((await Web("/", "text", "welcome")).Ok);

        var missing = await Web("/", "text", "Sign in");
        Assert.False(missing.Ok);
        Assert.Equal("Expected text not found on the page", missing.Note);

        var named = await probe.Check(new Sensor { Kind = "dns", Target = "localhost", Address = "127.0.0.1" }, CancellationToken.None);
        var wrong = await probe.Check(new Sensor { Kind = "dns", Target = "localhost", Address = "192.0.2.9" }, CancellationToken.None);
        Assert.True(named.Ok);
        Assert.False(wrong.Ok);
        Assert.StartsWith("Resolves to", wrong.Note);
    }

    [Fact]
    public async Task The_new_options_are_checked_and_kept()
    {
        var admin = await App.SignedIn();

        var noText = await admin.PostAsJsonAsync("/api/sensors", new { kind = "web", target = "https://nas.lab", expect = "text" });
        var notIp = await admin.PostAsJsonAsync("/api/sensors", new { kind = "dns", target = "nas.lab", address = "nas" });
        var view = await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "web",
            target = "https://nas.lab",
            expect = "text",
            text = "Welcome",
            name = "NAS page",
        }).Json();
        view = await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "cert",
            target = "nas.lab",
            warnDays = 60,
            name = "NAS certificate",
        }).Json();

        Assert.Equal(HttpStatusCode.BadRequest, noText.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notIp.StatusCode);
        Assert.Equal("Welcome", Named(view, "NAS page").Text("text"));
        Assert.Equal("text", Named(view, "NAS page").Text("expect"));
        Assert.Equal(60, Named(view, "NAS certificate").Number("warnDays"));
    }

    [Fact]
    public async Task Hardware_is_read_over_Redfish_and_only_what_is_watched_counts()
    {
        static (string, byte[]) J(string json) => ("application/json", Encoding.UTF8.GetBytes(json));
        using var bmc = new LinksTests.TinySite(
            new()
            {
                ["/redfish/v1/Systems"] = J("""{"Members":[{"@odata.id":"/redfish/v1/Systems/S1"}]}"""),
                ["/redfish/v1/Systems/S1"] = J(
                    """
                        {"Manufacturer":"Dell Inc.","Model":"PowerEdge R730","SKU":"4XK2Q12","Status":{"Health":"OK","HealthRollup":"OK"},
                        "Links":{"Chassis":[{"@odata.id":"/redfish/v1/Chassis/C1"}],
                        "ManagedBy":[{"@odata.id":"/redfish/v1/Managers/M1"}]},"Storage":{"@odata.id":"/redfish/v1/Systems/S1/Storage"}}
                        """),
                ["/redfish/v1/Chassis/C1"] = J(
                    """{"Power":{"@odata.id":"/redfish/v1/Chassis/C1/Power"},"Thermal":{"@odata.id":"/redfish/v1/Chassis/C1/Thermal"}}"""),
                ["/redfish/v1/Chassis/C1/Power"] = J(
                    """
                        {"PowerSupplies":[{"Name":"PS1","Status":{"State":"Enabled","Health":"OK"}},
                        {"Name":"PS2","Status":{"State":"Enabled","Health":"Critical"}}]}
                        """),
                ["/redfish/v1/Chassis/C1/Thermal"] = J(
                    """
                        {"Fans":[{"Name":"Fan1","Status":{"Health":"OK"}},{"Name":"Fan2","Status":{"State":"Absent"}}],
                        "Temperatures":[{"Name":"System Board Inlet Temp","ReadingCelsius":22,"Status":{"Health":"OK"}},
                        {"Name":"System Board Exhaust Temp","ReadingCelsius":34,"Status":{"Health":"OK"}}]}
                        """),
                ["/redfish/v1/Managers/M1"] = J("""{"FirmwareVersion":"2.80.80.80","Model":"13G Monolithic"}"""),
                ["/redfish/v1/Systems/S1/Storage"] = J("""{"Members":[{"@odata.id":"/redfish/v1/Systems/S1/Storage/RAID1"}]}"""),
                ["/redfish/v1/Systems/S1/Storage/RAID1"] = J("""{"Drives":[{"@odata.id":"/d1"},{"@odata.id":"/d2"}]}"""),
                ["/d1"] = J("""{"Name":"Disk 0","Status":{"Health":"OK"}}"""),
                ["/d2"] = J("""{"Name":"Disk 1","Status":{"Health":"Warning"}}"""),
            });
        using var nothing = new LinksTests.TinySite(new());
        var login = new Login("monitor", "secret");

        var all = await Redfish.Check(new Sensor { Kind = "hw", Target = $"http://127.0.0.1:{bmc.Port}" }, login, CancellationToken.None);
        var some = await Redfish.Check(
            new Sensor { Kind = "hw", Target = $"http://127.0.0.1:{bmc.Port}", Watch = ["fans", "temps"] },
            login,
            CancellationToken.None);
        var none = await Redfish.Check(
            new Sensor { Kind = "hw", Target = $"http://127.0.0.1:{nothing.Port}" },
            login,
            CancellationToken.None);

        Assert.False(all.Ok);
        Assert.Equal("Power supplies: 1 of 2 OK · PS2 Critical", all.Note);
        Assert.Equal("Signed in to the iDRAC on a PowerEdge R730", all.Title);
        Assert.StartsWith("Service tag 4XK2Q12 · firmware 2.80.80.80 · as monitor", all.Detail);

        var parts = all.Parts!.ToDictionary(p => p.Key);
        Assert.Equal("1 of 1 OK", parts["fans"].Now); // the empty bay isn't counted
        Assert.Equal("Inlet 22 °C · exhaust 34 °C", parts["temps"].Now);
        Assert.Equal("warn", parts["disks"].State);
        Assert.True(some.Ok);
        Assert.False(some.Warn);
        Assert.Equal("All OK", some.Note);
        Assert.False(none.Ok);
        Assert.Contains("Redfish not found", none.Note);
    }

    [Fact]
    public async Task Credentials_are_saved_once_listed_without_the_password_and_go_with_the_last_sensor()
    {
        var admin = await App.SignedIn();
        var typed = new { name = "iDRAC read-only", username = "monitor", password = "hunter2" };

        var tried = await admin.PostAsJsonAsync("/api/sensors/try", new { kind = "hw", target = "127.0.0.1:1", newLogin = typed });
        var none = await admin.PostAsJsonAsync("/api/sensors", new { kind = "hw", target = "127.0.0.1:1", name = "R730" });
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "hw", target = "127.0.0.1:1", name = "R730", newLogin = typed });
        var saved = (await admin.GetJson("/api/sensors/logins")).EnumerateArray().Single();
        var view = await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "hw",
            target = "127.0.0.1:2",
            name = "R640",
            login = saved.Text("id"),
        }).Json();
        var listed = await (await admin.GetAsync("/api/sensors/logins")).Content.ReadAsStringAsync();
        var onDisk = await File.ReadAllTextAsync(Path.Combine(Data, "sensor-logins.json"));
        foreach (var name in new[] { "R730", "R640" })
        {
            await admin.PostAsJsonAsync($"/api/sensors/{Named(view, name).Text("id")}/delete", new { });
        }

        var after = await admin.GetJson("/api/sensors/logins");

        Assert.Equal(HttpStatusCode.OK, tried.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal("monitor", saved.Text("username"));
        Assert.Equal(saved.Text("id"), Named(view, "R640").Text("login"));
        Assert.Contains("\"used\": 2", listed.Replace("\"used\":2", "\"used\": 2"));
        Assert.DoesNotContain("hunter2", listed);
        Assert.DoesNotContain("hunter2", onDisk);
        Assert.Equal(0, after.GetArrayLength());
    }

    [Fact]
    public async Task Storage_is_read_from_TrueNAS_and_Synology()
    {
        static (string, byte[]) J(string json) => ("application/json", Encoding.UTF8.GetBytes(json));
        using var truenas = new LinksTests.TinySite(
            new()
            {
                ["/api/v2.0/system/info"] = J("""{"version":"TrueNAS-SCALE-24.10.1","hostname":"truenas"}"""),
                ["/api/v2.0/pool"] = J(
                    """
                        [{"name":"tank","status":"ONLINE","healthy":true,"size":1000,"free":410,"topology":{"data":[{"type":"MIRROR",
                        "status":"ONLINE","children":[{"type":"DISK","status":"ONLINE"},{"type":"DISK","status":"ONLINE"}]}],"cache":[]}},
                        {"name":"backup","status":"DEGRADED","healthy":false,"size":1000,"free":50,"topology":{"data":[{"type":"RAIDZ1",
                        "status":"DEGRADED","children":[{"type":"DISK","status":"ONLINE"},{"type":"DISK","status":"FAULTED"}]}]}}]
                        """),
            });
        using var synology = new LinksTests.TinySite(
            new()
            {
                ["/webapi/auth.cgi"] = J("""{"success":true,"data":{"sid":"abc"}}"""),
                ["/webapi/entry.cgi?api=SYNO.DSM.Info"] = J(
                    """{"success":true,"data":{"model":"DS920+","version_string":"DSM 7.2.1-69057"}}"""),
                ["/webapi/entry.cgi?api=SYNO.Storage.CGI.Storage"] = J(
                    """
                        {"success":true,"data":{"volumes":[{"id":"volume_1","display_name":"Volume 1","status":"normal",
                        "size":{"total":"1000","used":"480"}}],"disks":[{"id":"sata1","status":"normal","smart_status":"normal"},
                        {"id":"sata2","status":"normal","smart_status":"normal"}]}}
                        """),
            });
        using var refused = new LinksTests.TinySite(new() { ["/webapi/auth.cgi"] = J("""{"success":false,"error":{"code":400}}""") });
        var key = new Login(null, "1-abc");
        var dsm = new Login("monitor", "secret");

        var nas = await TrueNas.Check(
            new Sensor { Kind = "nas", Target = $"http://127.0.0.1:{truenas.Port}" },
            key,
            CancellationToken.None);
        var space = await TrueNas.Check(
            new Sensor { Kind = "nas", Target = $"http://127.0.0.1:{truenas.Port}", Watch = ["space"] },
            key,
            CancellationToken.None);
        var station = await Synology.Check(
            new Sensor { Kind = "nas", Product = "synology", Target = $"http://127.0.0.1:{synology.Port}" },
            dsm,
            CancellationToken.None);
        var wrong = await Synology.Check(
            new Sensor { Kind = "nas", Product = "synology", Target = $"http://127.0.0.1:{refused.Port}" },
            dsm,
            CancellationToken.None);

        Assert.False(nas.Ok);
        Assert.Equal("Pool health: tank ONLINE · backup DEGRADED", nas.Note);
        Assert.Equal("Signed in to TrueNAS-SCALE-24.10.1", nas.Title);
        Assert.Equal("3 of 4 online", nas.Parts!.Single(p => p.Key == "disks").Now);
        Assert.True(space.Ok);
        Assert.True(space.Warn);
        Assert.Equal("Free space: Warn below 10 % · backup has 5 % free", space.Note);
        Assert.True(station.Ok);
        Assert.Equal("Signed in to DSM 7.2.1-69057 on a DS920+", station.Title);
        Assert.Equal("Warn below 10 % · Volume 1 has 52 % free", station.Parts!.Single(p => p.Key == "space").Now);
        Assert.Equal("2 of 2 normal", station.Parts!.Single(p => p.Key == "disks").Now);
        Assert.False(wrong.Ok);
        Assert.Equal("Sign-in failed: check the username and password", wrong.Note);
    }

    [Fact]
    public async Task VMware_hosts_datastores_and_alarms_are_read_over_the_vSphere_API()
    {
        using var vcenter = new FakeVSphere();
        using var refusing = new FakeVSphere(refuseLogin: true);
        var login = new Login("monitor", "secret");

        var all = await VMware.Check(
            new Sensor { Kind = "vmware", Target = $"http://127.0.0.1:{vcenter.Port}" },
            login,
            CancellationToken.None);
        var quiet = await VMware.Check(
            new Sensor { Kind = "vmware", Target = $"http://127.0.0.1:{vcenter.Port}", Watch = ["space", "alarms"] },
            login,
            CancellationToken.None);
        var wrong = await VMware.Check(
            new Sensor { Kind = "vmware", Target = $"http://127.0.0.1:{refusing.Port}" },
            login,
            CancellationToken.None);

        Assert.False(all.Ok);
        Assert.Equal("Hosts connected: 1 of 2 · esx02 notResponding", all.Note);
        Assert.Equal("Signed in to VMware vCenter Server 8.0.3 build-24322831", all.Title);
        Assert.Equal("2 hosts · 1 datastore · as monitor", all.Detail);
        Assert.Equal("Warn below 10 % · datastore1 has 18 % free", all.Parts!.Single(p => p.Key == "space").Now);
        Assert.Equal("1 warning", all.Parts!.Single(p => p.Key == "alarms").Now);
        Assert.True(quiet.Ok);
        Assert.True(quiet.Warn);
        Assert.Equal("Triggered alarms: 1 warning", quiet.Note);
        Assert.False(wrong.Ok);
        Assert.Equal("Sign-in failed: check the username and password", wrong.Note);
    }

    [Fact]
    public async Task A_UPS_is_read_over_SNMP_and_a_wrong_community_gets_no_answer()
    {
        using var ups = new FakeSnmpAgent("lab", new()
        {
            ["1.3.6.1.2.1.1.5.0"] = new Lextm.SharpSnmpLib.OctetString("ups01"),
            ["1.3.6.1.2.1.1.1.0"] = new Lextm.SharpSnmpLib.OctetString("APC Web/SNMP Management Card"),
            ["1.3.6.1.2.1.1.3.0"] = new Lextm.SharpSnmpLib.TimeTicks(8_640_000u),
            ["1.3.6.1.2.1.33.1.2.4.0"] = new Lextm.SharpSnmpLib.Integer32(96),
            ["1.3.6.1.2.1.33.1.4.1.0"] = new Lextm.SharpSnmpLib.Integer32(5),
        });
        Sensor At(string value) => new() { Kind = "snmp", Target = "127.0.0.1", Port = ups.Port, Value = value };

        var battery = await Snmp.Check(At("ups"), new Login(null, "lab", "community"), CancellationToken.None);
        var uptime = await Snmp.Check(At("uptime"), new Login(null, "lab", "community"), CancellationToken.None);
        var wrong = await Snmp.Check(At("uptime"), new Login(null, "public", "community"), CancellationToken.None);

        Assert.True(battery.Ok);
        Assert.True(battery.Warn);
        Assert.Equal("Power: On battery", battery.Note);
        Assert.Equal("96 %", battery.Parts!.Single(p => p.Key == "battery").Now);
        Assert.StartsWith("SNMP v2c responded", battery.Title);
        Assert.StartsWith("sysName ups01 · APC", battery.Detail);
        Assert.Equal("Up 1 day", uptime.Parts!.Single().Now);
        Assert.False(wrong.Ok);
        Assert.Equal("No response. Check the address and the community string", wrong.Note);
    }

    [Fact]
    public async Task A_sensor_picks_an_alert_type_by_name_and_a_deleted_type_hands_its_sensors_to_the_usual_one()
    {
        var admin = await App.SignedIn();
        var odd = await admin.PostAsJsonAsync("/api/alerts/types", new { name = "Odd", after = 7, again = 0, back = true });
        var nameless = await admin.PostAsJsonAsync("/api/alerts/types", new { name = " ", after = 5, again = 0, back = true });
        var critical = await admin.AddAlertType("Critical", 0, 60);
        var twice = await admin.PostAsJsonAsync("/api/alerts/types", new { name = "critical", after = 5, again = 0, back = true });
        var plain = await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.50", name = "Switch" }).Json();
        var picked = await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "ping",
            target = "192.0.2.51",
            name = "Printer",
            rule = critical,
        }).Json();
        var never = await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "ping",
            target = "192.0.2.52",
            name = "Lab PC",
            rule = "none",
        }).Json();
        var start = plain.Text("startType");
        var deleted = await admin.PostAsJsonAsync($"/api/alerts/types/{critical}/delete", new { }).Json();
        var after = await admin.GetJson("/api/sensors");

        Assert.All([odd, nameless, twice], r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        Assert.Equal(start, Named(plain, "Switch").Text("type")); // a new one starts with the usual type
        Assert.Equal(5, Named(plain, "Switch").GetProperty("alert").Number("after"));
        Assert.Equal(60, Named(picked, "Printer").GetProperty("alert").Number("again"));
        Assert.Equal(-1, Named(never, "Lab PC").GetProperty("alert").Number("after"));
        Assert.Equal(1, deleted.Number("moved"));
        Assert.Equal(start, Named(after, "Printer").Text("type"));
    }

    [Fact]
    public async Task A_seat_sensor_asks_the_client_on_that_computer()
    {
        var clients = App.Services.GetRequiredService<Clients>();
        var commands = App.Services.GetRequiredService<ClientCommands>();
        var (client, _, _, _) = clients.Join(new JoiningComputer("PC1", "Windows 11", "1.1.5", "192.0.2.5"));
        clients.Approve(client!.Id, "test");
        var probe = new NetworkProbe(TimeProvider.System, null, commands, clients);
        var offline = await probe.Check(
            new Sensor { Kind = "svc", Seat = client.Id, Service = "Spooler", Target = "PC1" },
            CancellationToken.None);

        // The client: takes two orders and answers them as Windows would.
        var serving = Task.Run(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                var order = await commands.Next(client.Id, CancellationToken.None);
                commands.Done(
                    client.Id,
                    order!.Action == RabbidLab.Shared.AccountOrder.Service
                        ? new RabbidLab.Shared.AccountAnswer
                        {
                            Id = order.Id,
                            Ok = true,
                            State = "StopPending",
                            StartType = "Automatic",
                            Detail = "Print Spooler (Spooler)",
                        }
                        : new RabbidLab.Shared.AccountAnswer
                        {
                            Id = order.Id,
                            Ok = true,
                            Total = 1_000_000_000_000,
                            Free = 50_000_000_000,
                            Detail = "OS",
                        });
            }
        });
        for (var wait = 0; !commands.Listening(client.Id) && wait < 50; wait++)
        {
            await Task.Delay(20);
        }

        var service = await probe.Check(
            new Sensor { Kind = "svc", Seat = client.Id, Service = "Spooler", Target = "PC1" },
            CancellationToken.None);
        var disk = await probe.Check(new Sensor { Kind = "disk", Seat = client.Id, Drive = "C:", Target = "PC1" }, CancellationToken.None);
        await serving;

        Assert.False(offline.Ok);
        Assert.Equal("The client on PC1 is not connected", offline.Note);
        Assert.False(service.Ok);
        Assert.Equal("Stop pending", service.Note);
        Assert.Equal("Print Spooler (Spooler) is stop pending on PC1", service.Title);
        Assert.True(disk.Ok);
        Assert.True(disk.Warn);
        Assert.Equal("C: has 5 % free", disk.Note);
    }

    [Fact]
    public async Task A_sensor_on_a_test_address_plays_its_part_never_emails_and_goes_after_30_seconds()
    {
        var sensors = App.Services.GetRequiredService<Sensors>();
        var probe = new NetworkProbe(TimeProvider.System);

        var (test, _) = sensors.Save(
            null,
            new SensorForm { Name = "Test", Kind = "ping", Target = "down-01.rabbidlab.test", Every = 60 },
            "test",
            testing: true);
        var found = await probe.Check(test!, CancellationToken.None);
        await sensors.Tick(CancellationToken.None);
        var before = sensors.All().Count;
        App.Clock.Advance(TimeSpan.FromSeconds(31));
        await sensors.Tick(CancellationToken.None);

        Assert.Equal(5, test!.Every);
        Assert.Equal("none", test.Rule);
        Assert.False(found.Ok);
        Assert.Equal(1, before);
        Assert.Empty(sensors.All());
    }

    [Fact]
    public async Task A_sensor_is_down_after_two_failed_checks_and_emails_when_its_alert_type_says()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        await admin.SetAlerts(5, me);
        var hourly = await admin.AddAlertType("Critical", 0, 60, true, me);
        await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "ping",
            target = "192.0.2.27",
            name = "ESXi 3",
            group = "Hypervisors",
        }).Ok();
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.1", name = "Gateway", rule = hourly }).Ok();
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.40", name = "UPS", rule = "none" }).Ok();
        var down = new Probe(false, Note: "No reply");

        await App.Minutes();
        var fresh = await (await App.SignedIn()).GetJson("/api/sensors");

        // One lost reply isn't down. Two are, but Normal waits five minutes before it emails.
        App.Probe.Finds["192.0.2.27"] = down;
        await App.Minutes();
        var once = Named(await (await App.SignedIn()).GetJson("/api/sensors"), "ESXi 3").Text("status");
        await App.Minutes();
        var twice = Named(await (await App.SignedIn()).GetJson("/api/sensors"), "ESXi 3");
        var early = App.Mail.Sent.Count;
        await App.Minutes(4);
        var told = App.Mail.Sent.Select(m => m.Subject).ToList();
        await App.Minutes(30);
        var notAgain = App.Mail.Sent.Count;
        App.Probe.Finds.Remove("192.0.2.27");
        await App.Minutes();
        var back = App.Mail.Sent.Select(m => m.Subject).ToList();

        // Down and straight back: nobody is emailed about it, either way.
        App.Probe.Finds["192.0.2.27"] = down;
        await App.Minutes(3);
        App.Probe.Finds.Remove("192.0.2.27");
        await App.Minutes();
        var blip = App.Mail.Sent.Count;
        var history = (await (await App.SignedIn()).GetJson($"/api/sensors/{twice.Text("id")}"))
            .Items("events")
            .Select(e => e.Text("what"))
            .ToList();

        // Critical emails as soon as it's down, and again every hour. Quiet never emails.
        App.Probe.Finds["192.0.2.1"] = down;
        App.Probe.Finds["192.0.2.40"] = down;
        await App.Minutes(2);
        var critical = App.Mail.Sent.Select(m => m.Subject).Skip(blip).ToList();
        await App.Minutes(60);
        var again = App.Mail.Sent.Select(m => m.Subject).Skip(blip).ToList();
        var quiet = Named(await (await App.SignedIn()).GetJson("/api/sensors"), "UPS").Text("status");

        Assert.Equal("up", Named(fresh, "ESXi 3").Text("status"));
        Assert.Equal(5, Named(fresh, "ESXi 3").Number("ms"));
        Assert.Equal("up", once);
        Assert.Equal("down", twice.Text("status"));
        Assert.Equal("No reply", twice.Text("note"));
        Assert.Equal(0, early);
        Assert.Equal(["ESXi 3 is down"], told);
        Assert.Equal(1, notAgain); // Normal emails once
        Assert.Equal(["ESXi 3 is down", "ESXi 3 is back up"], back);
        Assert.Equal(2, blip);

        // newest first: the blip, then back up and its email, then down and its email
        Assert.Equal(["up", "down", "email", "up", "email", "down"], history);
        Assert.Equal(["Gateway is down"], critical);
        Assert.Equal(["Gateway is down", "Gateway is still down"], again);
        Assert.Equal("down", quiet);
    }

    [Fact]
    public async Task A_paused_sensor_is_not_checked_and_a_certificate_about_to_expire_is_a_warning()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/alerts/rules/sensor.cert", new
        {
            on = true,
            to = new[] { await admin.AddMail() },
        }).Ok();
        var view = await admin.PostAsJsonAsync("/api/sensors", new { kind = "cert", target = "rabbidlab.contoso.com" }).Json();
        var id = Named(view, "rabbidlab.contoso.com").Text("id");
        App.Probe.Finds["rabbidlab.contoso.com"] = new Probe(true, 30, "Expires in 12 days", Warn: true);

        await App.Minutes();
        var warned = Named(await (await App.SignedIn()).GetJson("/api/sensors"), "rabbidlab.contoso.com");
        var mails = App.Mail.Sent.Select(m => m.Subject).ToList();
        var paused = Named(
            await (await App.SignedIn()).PostAsJsonAsync($"/api/sensors/{id}/pause", new { paused = true }).Json(),
            "rabbidlab.contoso.com");
        App.Probe.Finds["rabbidlab.contoso.com"] = new Probe(false, Note: "No reply");
        await App.Minutes(180);
        var still = (await (await App.SignedIn()).GetJson($"/api/sensors/{id}")).GetProperty("sensor");

        Assert.Equal(3600, warned.Number("every")); // hourly unless asked otherwise
        Assert.Equal(443, warned.Number("port"));
        Assert.Equal("warn", warned.Text("status"));
        Assert.Equal(["rabbidlab.contoso.com: Expires in 12 days"], mails);
        Assert.Equal("paused", paused.Text("status"));
        Assert.Equal("Expires in 12 days", still.Text("note")); // as it was when it was paused
        Assert.Single(App.Mail.Sent);
    }

    [Fact]
    public async Task Sensors_groups_and_rules_are_only_changed_by_people_allowed_to_and_bad_ones_are_refused()
    {
        var admin = await App.SignedIn();
        static string[] Names(JsonElement answer, string list, string field) =>
            [.. answer.Items(list).Select(e => e.GetProperty(field).GetString() ?? "")];
        static string[] Texts(JsonElement answer) => [.. answer.Items("groups").Select(g => g.GetString() ?? "")];
        var noAddress = await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = " " });
        var notAName = await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "https://nas/" });
        var noPort = await admin.PostAsJsonAsync("/api/sensors", new { kind = "port", target = "nas" });
        var notAPage = await admin.PostAsJsonAsync("/api/sensors", new { kind = "web", target = "ftp://nas" });
        var web = await admin.PostAsJsonAsync("/api/sensors", new { kind = "web", target = "192.0.2.23", group = "Storage" }).Json();
        await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "port",
            target = "nas",
            port = 445,
            name = "Shares",
            group = "storage",
        }).Ok();
        var tried = await admin.PostAsJsonAsync("/api/sensors/try", new { kind = "ping", target = "192.0.2.23" }).Json();

        var made = await admin.PostAsJsonAsync("/api/sensors/groups", new { name = "Network" }).Json();
        var ordered = await admin.PostAsJsonAsync("/api/sensors/groups/order", new { names = new[] { "Network" } }).Json();
        var renamed = await admin.PostAsJsonAsync("/api/sensors/groups/rename", new { name = "Storage", to = "NAS" }).Json();
        var deleted = await admin.PostAsJsonAsync("/api/sensors/groups/delete", new { name = "NAS" }).Json();

        await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer", password = "viewer password" }).Ok();
        var viewer = App.Page();
        await viewer.PostAsJsonAsync("/api/signin", new { username = "viewer", password = "viewer password" }).Ok();
        var unseen = await viewer.GetAsync("/api/sensors");
        var refused = await viewer.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "10.0.0.1" });
        var groupRefused = await viewer.PostAsJsonAsync("/api/sensors/groups", new { name = "Mine" });
        var mailRefused = await viewer.GetAsync("/api/alerts");
        var alertRefused = await viewer.PostAsJsonAsync("/api/alerts/rules/sensor.down", new { after = 0 });
        var after = await (await App.SignedIn()).GetJson("/api/sensors");

        Assert.All([noAddress, notAName, noPort, notAPage], r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        Assert.Equal("http://192.0.2.23/", Named(web, "192.0.2.23").Text("target"));
        Assert.True(tried.Is("ok"));
        Assert.Equal(["Storage", "Network"], Texts(made));
        Assert.Equal(["Network", "Storage"], Texts(ordered));
        Assert.Equal(["NAS", "NAS"], Names(renamed, "sensors", "group"));
        Assert.Equal(["Network"], Texts(deleted));
        Assert.Equal(2, deleted.Items("sensors").Count); // kept, with no group
        Assert.All([unseen, refused, groupRefused, mailRefused, alertRefused], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        Assert.Equal(["Network"], Texts(after)); // the viewer could not make one
    }
}
