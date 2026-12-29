using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>sensors when things go wrong: slow devices, edits halfway, alerts that got lost</summary>
public sealed class SensorChecksTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-checks-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public SensorChecksTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
    }

    public void Dispose()
    {
        app.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // still in use, the temp folder gets cleaned anyway
        }
    }

    private Sensors Sensors => app.Services.GetRequiredService<Sensors>();

    private Alerts Alerts => app.Services.GetRequiredService<Alerts>();

    private static Probe Dead => Probe.Down("No reply");

    private async Task Minutes(int count)
    {
        for (var minute = 0; minute < count; minute++)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(1));
            await Sensors.Tick(CancellationToken.None);
        }
    }

    private static async Task<JsonElement> Add(HttpClient admin, object sensor)
    {
        var answer = await admin.PostAsJsonAsync("/api/sensors", sensor);
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadFromJsonAsync<JsonElement>();
    }

    private string Status(string name) => JsonSerializer.SerializeToElement(Sensors.View(), JsonSerializerOptions.Web)
        .GetProperty("sensors")
        .EnumerateArray()
        .Single(sensor => sensor.GetProperty("name").GetString() == name)
        .GetProperty("status")
        .GetString()!;

    [Fact]
    public async Task Back_with_a_warning_is_back_and_the_next_outage_alerts_again()
    {
        var admin = await app.SignedIn();
        await TestApp.Alerting(admin, 0, await TestApp.Notification(admin));
        await Add(admin, new { kind = "ping", target = "192.168.2.9", name = "NAS" });

        app.Probe.Finds["192.168.2.9"] = Dead;
        await Minutes(2);
        app.Probe.Finds["192.168.2.9"] = new Probe(true, 5, "Free space: 4 % free", Warn: true);
        await Minutes(2);
        app.Probe.Finds["192.168.2.9"] = Dead;
        await Minutes(2);

        Assert.Equal(["NAS is down", "NAS is back up", "NAS is down"], app.Mail.Sent.Select(mail => mail.Subject));
    }

    [Fact]
    public async Task An_alert_held_for_quiet_hours_is_written_down_once()
    {
        var admin = await app.SignedIn();
        await TestApp.Alerting(admin, 0, await TestApp.Notification(admin));
        await Add(admin, new { kind = "ping", target = "192.168.2.9", name = "NAS" });
        app.Probe.Finds["192.168.2.9"] = Dead;
        await Minutes(2);

        var local = TimeOnly.FromDateTime(TimeZoneInfo.Local.ToLocal(app.Clock.GetUtcNow().UtcDateTime));
        var from = new TimeOnly(local.Hour, 0);
        Assert.Null(Alerts.SetQuiet(new QuietForm(true, $"{from:HH:mm}", $"{from.AddHours(3):HH:mm}", DownStillGoes: false)));
        app.Probe.Finds.Remove("192.168.2.9");
        await Minutes(10);
        var held = Alerts.History(1, false, null).Count(entry => entry.Outcome == "held");
        await Minutes(180);

        Assert.Equal(1, held);
        Assert.Equal(["NAS is down", "NAS is back up"], app.Mail.Sent.Select(mail => mail.Subject));
    }

    [Fact]
    public async Task A_new_outage_after_a_held_message_still_alerts()
    {
        var admin = await app.SignedIn();
        await TestApp.Alerting(admin, 0, await TestApp.Notification(admin));
        await Add(admin, new { kind = "ping", target = "192.168.2.9", name = "NAS" });
        app.Probe.Finds["192.168.2.9"] = Dead;
        await Minutes(2);

        var local = TimeOnly.FromDateTime(TimeZoneInfo.Local.ToLocal(app.Clock.GetUtcNow().UtcDateTime));
        var from = new TimeOnly(local.Hour, 0);
        Assert.Null(Alerts.SetQuiet(new QuietForm(true, $"{from:HH:mm}", $"{from.AddHours(3):HH:mm}", DownStillGoes: false)));
        app.Probe.Finds.Remove("192.168.2.9");
        await Minutes(2);
        app.Probe.Finds["192.168.2.9"] = Dead;
        await Minutes(180);

        Assert.Equal(["NAS is down", "NAS is down"], app.Mail.Sent.Select(mail => mail.Subject));
    }

    [Fact]
    public async Task A_device_that_hangs_doesnt_hold_up_the_rest()
    {
        var admin = await app.SignedIn();
        await Add(admin, new { kind = "ping", target = "192.168.2.8", name = "Old NAS" });
        await Add(admin, new { kind = "ping", target = "192.168.2.9", name = "Switch" });
        var hanging = app.Probe.Hanging["192.168.2.8"] = new TaskCompletionSource<Probe>();

        await Minutes(1);
        app.Probe.Finds["192.168.2.9"] = Dead;
        await Minutes(2);
        var whileHanging = (Status("Old NAS"), Status("Switch"));
        hanging.SetResult(new Probe(true, 40_000));
        await Task.Delay(100);

        Assert.Equal(("new", "down"), whileHanging);
        Assert.Equal("up", Status("Old NAS"));
    }

    [Fact]
    public async Task An_answer_from_before_an_edit_is_dropped()
    {
        var admin = await app.SignedIn();
        var view = await Add(admin, new { kind = "ping", target = "192.168.2.8", name = "NAS" });
        var id = view.GetProperty("sensors")[0].GetProperty("id").GetString();
        var hanging = app.Probe.Hanging["192.168.2.8"] = new TaskCompletionSource<Probe>();

        await Minutes(1);
        var edited = new { kind = "ping", target = "192.168.2.9", name = "NAS" };
        (await admin.PostAsJsonAsync($"/api/sensors/{id}", edited)).EnsureSuccessStatusCode();
        hanging.SetResult(Dead);
        await Task.Delay(100);
        var after = Status("NAS");
        await Minutes(1);

        Assert.Equal("new", after);
        Assert.Equal("up", Status("NAS"));
    }

    [Fact]
    public async Task A_refused_form_leaves_no_password_behind()
    {
        var admin = await app.SignedIn();
        var login = new { name = "iDRAC", username = "monitor", password = "hunter2" };

        var form = new { kind = "hw", target = "192.168.2.12", newLogin = login, dependsOn = "gone" };
        var refused = await admin.PostAsJsonAsync("/api/sensors", form);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Empty((await admin.GetFromJsonAsync<JsonElement>("/api/sensors/logins")).EnumerateArray());
    }

    [Theory]
    [InlineData("hw")]
    [InlineData("vmware")]
    public async Task A_web_page_instead_of_a_device_says_so(string kind)
    {
        var page = ("text/html", "<html><body>Welcome<br></body></html>"u8.ToArray());
        using var site = new LinksTests.TinySite(new() { ["/redfish/v1/Systems"] = page, ["/sdk"] = page });
        var sensor = new Sensor { Kind = kind, Target = $"http://127.0.0.1:{site.Port}", Typed = new Login("monitor", "secret") };

        var found = await new NetworkProbe(TimeProvider.System).Check(sensor, CancellationToken.None);

        Assert.False(found.Ok);
        Assert.Equal("The address responds, but not as this type of device", found.Note);
    }

    [Fact]
    public void A_synology_is_asked_on_its_own_port()
    {
        string AddressOf(string product, string target) =>
            SensorKinds.AddressOf(new Sensor { Kind = "nas", Product = product, Target = target });

        Assert.Equal("https://nas:5001", AddressOf("synology", "nas"));
        Assert.Equal("https://nas:443", AddressOf("synology", "nas:443"));
        Assert.Equal("https://nas", AddressOf("truenas", "nas"));
    }

    [Fact]
    public async Task Check_now_cant_reach_a_computer_your_roles_hide()
    {
        var admin = await app.SignedIn();
        var clients = app.Services.GetRequiredService<Clients>();
        var (server, _, _, _) = clients.Join(new JoiningComputer("SRV-01", "Windows Server 2022 Standard", "1.1.539", "192.0.2.5"));
        clients.Approve(server!.Id, "test");
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = "Helpers", color = "#5FD4A0" });
        var roleId = (await role.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var rights = new
        {
            name = "Helpers",
            color = "#5FD4A0",
            permissions = new[] { "sensors.view", "sensors.edit", "seats.view" },
            levels = new { workstations = 4, servers = 0 },
        };
        (await admin.PostAsJsonAsync($"/api/roles/{roleId}", rights)).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add("helper", "helper password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{roleId}/members", new { kind = "local", name = "helper" })).EnsureSuccessStatusCode();
        var helper = app.Page();
        (await helper.PostAsJsonAsync("/api/signin", new { username = "helper", password = "helper password" })).EnsureSuccessStatusCode();

        var form = new { kind = "svc", seat = server.Id, service = "Spooler", target = "SRV-01" };
        var refused = await helper.PostAsJsonAsync("/api/sensors/try", form);
        var allowed = await admin.PostAsJsonAsync("/api/sensors/try", form);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public void Old_sensors_get_the_alert_type_with_their_own_times()
    {
        var folder = Path.Combine(data, "old");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "sensors.json"), """
            { "sensors": [
                { "id": "a", "name": "Gateway", "target": "192.168.2.1", "rule": "critical" },
                { "id": "b", "name": "Printer", "target": "192.168.2.2", "rule": "quiet" },
                { "id": "c", "name": "NAS", "target": "192.168.2.3", "rule": "custom",
                  "custom": { "after": 10, "again": 1440, "back": false } },
                { "id": "d", "name": "Switch", "target": "192.168.2.4", "rule": "normal" } ],
              "rules": [ { "id": "critical", "after": 1, "again": 60, "back": true } ] }
            """);
        using var old = new TestApp(folder);
        var sensors = old.Services.GetRequiredService<Sensors>().All().ToDictionary(sensor => sensor.Name);
        var alerts = old.Services.GetRequiredService<Alerts>();
        (string, int, int, bool) TypeOf(string name)
        {
            var type = alerts.Type(sensors[name].Rule)!;
            return (type.Name, type.After, type.Again, type.Back);
        }

        Assert.Equal(("Critical", 1, 60, true), TypeOf("Gateway"));
        Assert.Equal("none", sensors["Printer"].Rule);
        Assert.Equal(("After 10 minutes, repeat daily, no recovery alert", 10, 1440, false), TypeOf("NAS"));
        Assert.Equal(5, TypeOf("Switch").Item2);
        Assert.Null(sensors["NAS"].Custom);
    }
}
