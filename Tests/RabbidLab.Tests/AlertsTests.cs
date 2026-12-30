using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class AlertsTests : AppTests
{
    private Sensors Sensors => App.Services.GetRequiredService<Sensors>();

    private Sensor Named(string name) => Sensors.All().Single(s => s.Name == name);

    private static async Task Add(HttpClient admin, object sensor) =>
        await admin.PostAsJsonAsync("/api/sensors", sensor).Ok();

    [Fact]
    public async Task The_activity_log_names_a_built_in_alert_the_way_the_page_does()
    {
        var admin = await App.SignedIn();
        var assets = Repo.Assets;
        var page = await File.ReadAllTextAsync(Path.Combine(assets, "built-in-alerts.js"));

        await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true }).Ok();
        var log = await admin.GetStringAsync("/api/activity/find");

        Assert.Contains("Changed the alert rule Computer stopped checking in", log);
        Assert.All(Alerts.Keys, key => Assert.Contains($"name: '{Alerts.NameOf(key)}'", page));
    }

    [Fact]
    public async Task A_sensor_behind_one_thats_down_waits_and_alerts_only_if_its_still_down_once_that_one_is_back()
    {
        var admin = await App.SignedIn();
        await admin.SetAlerts(0, await admin.AddMail());
        await Add(admin, new { kind = "ping", target = "192.0.2.1", name = "Gateway" });
        var gateway = Named("Gateway").Id;
        await Add(admin, new { kind = "ping", target = "192.0.2.21", name = "esxi01", dependsOn = gateway });
        await Add(admin, new { kind = "ping", target = "192.0.2.18", name = "esxi02", dependsOn = gateway });
        foreach (var down in new[] { "192.0.2.1", "192.0.2.21", "192.0.2.18" })
        {
            App.Probe.Finds[down] = new Probe(false, Note: "No reply");
        }

        await App.Minutes(3);
        var view = await admin.GetJson("/api/sensors");
        var esxi = view.Items("sensors").Single(s => s.Text("name") == "esxi01");
        var gatewayAlert = Assert.Single(App.Mail.Sent);

        Assert.Equal("Gateway is down", gatewayAlert.Subject);
        Assert.Contains(gatewayAlert.Facts, f => f.Label == "Dependent sensors" && f.Value == "esxi01 and esxi02");
        Assert.Equal("wait", esxi.Text("status"));
        Assert.Equal("Gateway", esxi.Text("waits"));

        App.Probe.Finds.Remove("192.0.2.1");
        App.Probe.Finds.Remove("192.0.2.18");
        await App.Minutes(2);

        Assert.Contains(App.Mail.Sent, m => m.Subject == "esxi01 is down");
        Assert.DoesNotContain(App.Mail.Sent, m => m.Subject == "esxi02 is down");
    }

    [Fact]
    public async Task A_sensor_cant_depend_on_one_that_depends_on_it()
    {
        var admin = await App.SignedIn();
        await Add(admin, new { kind = "ping", target = "192.0.2.1", name = "Gateway" });
        await Add(admin, new { kind = "ping", target = "192.0.2.2", name = "Switch", dependsOn = Named("Gateway").Id });

        var loop = await admin.PostAsJsonAsync($"/api/sensors/{Named("Gateway").Id}", new
        {
            kind = "ping",
            target = "192.0.2.1",
            name = "Gateway",
            dependsOn = Named("Switch").Id,
        });

        Assert.Equal(HttpStatusCode.BadRequest, loop.StatusCode);
        Assert.Contains("circular dependency", await loop.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_timed_pause_ends_by_itself_and_takes_what_depends_on_it_along()
    {
        var admin = await App.SignedIn();
        await Add(admin, new { kind = "ping", target = "192.0.2.1", name = "Gateway" });
        var gateway = Named("Gateway").Id;
        await Add(admin, new { kind = "ping", target = "192.0.2.21", name = "esxi01", dependsOn = gateway });

        await admin.PostAsJsonAsync($"/api/sensors/{gateway}/pause", new { paused = true, minutes = 15, dependents = true }).Ok();
        Assert.True(Named("esxi01").Paused);
        Assert.Equal(gateway, Named("esxi01").PausedWith);

        await App.Minutes(16);

        Assert.False(Named("Gateway").Paused);
        Assert.False(Named("esxi01").Paused);

        // the session ran out while the clock moved on
        admin = await App.SignedIn();
        await admin.PostAsJsonAsync($"/api/sensors/{gateway}/pause", new { paused = true, dependents = true }).Ok();
        await App.Minutes(60);
        Assert.True(Named("esxi01").Paused);

        admin = await App.SignedIn();
        await admin.PostAsJsonAsync($"/api/sensors/{gateway}/pause", new { paused = false }).Ok();
        Assert.False(Named("esxi01").Paused);
    }

    [Fact]
    public async Task A_test_alert_goes_to_the_sensors_channels_marked_as_a_test()
    {
        var admin = await App.SignedIn();
        await admin.SetAlerts(5,
            await admin.AddMail(),
            await admin.AddChannel("Phone", "ntfy", "https://ntfy.sh/lab-alerts"));
        await Add(admin, new { kind = "ping", target = "192.0.2.1", name = "Gateway" });
        var id = Named("Gateway").Id;

        var sent = await admin.PostAsJsonAsync($"/api/sensors/{id}/test", new { });
        var again = await admin.PostAsJsonAsync($"/api/sensors/{id}/test", new { });

        await sent.Ok();
        Assert.Contains(App.Mail.Sent, m => m.Subject == "Test: Gateway is down");
        Assert.Contains(App.Hooks.Sent, h => h.Kind == "ntfy" && h.Note.Subject == "Test: Gateway is down");
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Single(App.Mail.Sent);
    }

    [Fact]
    public async Task Down_alerts_close_together_go_out_as_one_when_gathered()
    {
        var admin = await App.SignedIn();
        await admin.SetAlerts(0, await admin.AddMail());
        await admin.PostAsJsonAsync("/api/sensors/gather", new { on = true, secs = 60 }).Ok();
        await Add(admin, new { kind = "ping", target = "192.0.2.2", name = "Switch" });
        foreach (var (name, target) in new[] { ("TrueNAS", "192.0.2.23"), ("Plex", "192.0.2.24"), ("pihole", "192.0.2.25") })
        {
            await Add(admin, new { kind = "ping", target, name });
            App.Probe.Finds[target] = new Probe(false, Note: "No reply");
        }

        // down, and the first alert waits for others
        await App.Minutes(2);
        Assert.Empty(App.Mail.Sent);

        await App.Minutes();

        var one = Assert.Single(App.Mail.Sent);
        Assert.Equal("3 sensors are down", one.Subject);
        Assert.Contains(one.Facts, f => f.Label == "Still up" && f.Value == "Switch");
        Assert.Contains("grouped with 2 other sensors", await admin.GetStringAsync($"/api/sensors/{Named("Plex").Id}"));
    }

    [Fact]
    public async Task A_watched_link_gets_a_sensor_that_gives_it_its_dot_and_goes_with_it()
    {
        var admin = await App.SignedIn();
        await admin.SetAlerts(0, await admin.AddMail());
        var watch = new { on = true, after = 0, again = 0, back = true };
        var made = await admin.PostAsJsonAsync("/api/links", new
        {
            name = "Grafana",
            url = "https://grafana.contoso.com",
            group = "Monitoring",
            watch,
        }).Json();
        var id = made.Text("id");
        var sensor = Named("Grafana");
        App.Probe.Finds[sensor.Target] = new Probe(false, Note: "No reply");
        await App.Minutes(3);
        var states = await admin.GetJson("/api/links/states");
        var refused = await admin.PostAsJsonAsync("/api/links", new { name = "NAS shell", url = "ssh://192.0.2.23", watch });

        Assert.Equal(sensor.Id, made.Text("sensor"));
        Assert.Equal(("web", "Monitoring", true), (sensor.Kind, sensor.Group, sensor.Link));
        Assert.Equal(App.Services.GetRequiredService<Alerts>().StartType().Id, sensor.Rule);
        Assert.True(states.GetProperty("states").GetProperty(id!).Is("down"));
        Assert.Equal(
            App.Services.GetRequiredService<Alerts>().StartType().Name,
            states.GetProperty("states").GetProperty(id!).Text("alert"));
        Assert.Contains(App.Mail.Sent, m => m.Subject == "Grafana is down");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        admin = await App.SignedIn();
        var off = await admin.PostAsJsonAsync($"/api/links/{id}", new
        {
            name = "Grafana",
            url = "https://grafana.contoso.com",
            watch = new { on = false },
        }).Json();
        Assert.Equal(JsonValueKind.Null, off.GetProperty("sensor").ValueKind);
        Assert.Empty(Sensors.All());

        var critical = await admin.AddAlertType("Critical", 0, 60);
        await admin.PostAsJsonAsync($"/api/links/{id}", new
        {
            name = "Grafana",
            url = "https://grafana.contoso.com",
            watch = new { on = true, type = critical },
        }).Ok();
        Assert.Equal((critical, true), (Named("Grafana").Rule, Named("Grafana").Link));

        await admin.PostAsJsonAsync($"/api/links/{id}/delete", new { }).Ok();
        Assert.Empty(Sensors.All());
    }

    [Fact]
    public async Task Links_ticked_together_are_watched_together_and_unticked_ones_stop()
    {
        var admin = await App.SignedIn();
        async Task<string> Link(string name, string url) =>
            await admin.PostAsJsonAsync("/api/links", new { name, url, group = "Network" }).Id();
        var gateway = await Link("Gateway", "https://192.0.2.1");
        var nas = await Link("TrueNAS", "https://192.0.2.23");
        var shell = await Link("NAS shell", "ssh://192.0.2.23");

        var first = await admin.PostAsJsonAsync("/api/links/watch", new { watch = new[] { gateway, nas, shell }, after = 10 }).Json();
        var second = await admin.PostAsJsonAsync("/api/links/watch", new { unwatch = new[] { nas } }).Json();

        Assert.Equal(2, first.Number("watched"));
        Assert.Contains("NAS shell", first.GetProperty("skipped")[0].GetString());
        Assert.Equal(1, second.Number("stopped"));
        Assert.Equal("Gateway", Assert.Single(Sensors.All()).Name);
        Assert.Equal((App.Services.GetRequiredService<Alerts>().StartType().Id, true), (Sensors.All()[0].Rule, Sensors.All()[0].Link));
    }

    [Fact]
    public async Task Dragging_a_sensor_to_another_group_changes_only_its_group()
    {
        var admin = await App.SignedIn();
        var slow = await admin.AddAlertType("Slow", 10);
        await Add(admin, new
        {
            kind = "web",
            target = "https://192.0.2.1",
            name = "UniFi",
            expect = "text",
            text = "UniFi OS",
            tags = new[] { "network" },
            rule = slow,
        });

        await admin.PostAsJsonAsync($"/api/sensors/{Named("UniFi").Id}/move", new { group = "Network" }).Ok();
        var moved = Named("UniFi");

        Assert.Equal("Network", moved.Group);
        Assert.Equal("UniFi OS", moved.Text);
        Assert.Equal(["network"], moved.Tags);
        Assert.Equal(slow, moved.Rule);
    }

    [Fact]
    public async Task A_rule_with_an_alert_type_sends_where_that_type_sends_and_follows_it_when_it_changes()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        var team = await admin.AddChannel("Team", "ntfy", "https://ntfy.sh/rabbidlab-test");
        var critical = await admin.AddAlertType("Critical", 0, to: me);
        var alerts = App.Services.GetRequiredService<Alerts>();

        await admin.PostAsJsonAsync("/api/alerts/rules/update.failed", new { on = true, type = critical }).Ok();
        var before = alerts.Rule("update.failed");
        await admin.PostAsJsonAsync($"/api/alerts/types/{critical}", new
        {
            name = "Critical",
            after = 0,
            again = 0,
            back = true,
            to = new[] { me, team },
        }).Ok();

        Assert.Equal(critical, before.Type);
        Assert.Equal([me], before.To);
        Assert.Equal([me, team], alerts.Rule("update.failed").To);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync("/api/alerts/rules/update.failed", new { type = "gone" }).Status());
    }

    [Fact]
    public async Task Deleting_an_alert_type_moves_its_rules_to_the_one_new_sensors_start_with()
    {
        var admin = await App.SignedIn();
        var odd = await admin.AddAlertType("Odd hours", 5);
        var alerts = App.Services.GetRequiredService<Alerts>();
        await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true, type = odd }).Ok();

        await admin.PostAsJsonAsync($"/api/alerts/types/{odd}/delete", new { }).Ok();

        Assert.Equal(alerts.StartType().Id, alerts.Rule("seat.offline").Type);
    }

    [Fact]
    public void A_rule_that_already_sent_somewhere_gets_the_alert_type_sending_there_or_a_new_one()
    {
        File.WriteAllText(
            Path.Combine(Data, "alerts.json"),
            """
            { "seeded": true, "startType": "t1", "types": [ { "id": "t1", "name": "Default", "after": 5, "to": ["a"] } ],
              "rules": { "update.failed": { "on": true, "to": ["a"] }, "seat.offline": { "on": true, "to": ["b"] },
              "update.ready": { "on": false } } }
            """);
        var alerts = App.Services.GetRequiredService<Alerts>();

        var made = alerts.Types().Single(type => type.Id != "t1");
        Assert.Equal("t1", alerts.Rule("update.failed").Type);
        Assert.Equal(("Other alerts", made.Id), (made.Name, alerts.Rule("seat.offline").Type));
        Assert.Null(alerts.Rule("update.ready").Type);
    }
}
