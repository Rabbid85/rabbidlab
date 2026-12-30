using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class BannersTests : AppTests
{
    [Fact]
    public async Task The_console_banner_is_always_a_notification_and_is_not_one_to_change_or_delete()
    {
        var admin = await App.SignedIn();

        var listed = await admin.GetStringAsync("/api/channels");
        var changed = await admin.PostAsJsonAsync("/api/channels/console", new { name = "Mine" });
        var deleted = await admin.PostAsJsonAsync("/api/channels/console/delete", new { });
        var added = await admin.PostAsJsonAsync("/api/channels", new { kind = "console", name = "Another banner" });
        var after = await admin.GetJson("/api/channels");

        Assert.Contains("\"id\":\"console\"", listed);
        Assert.Contains("Every page, until acknowledged", listed);
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, deleted.StatusCode);
        Assert.Contains("cannot be deleted", await deleted.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, added.StatusCode);
        Assert.Single(after.Items("channels"), c => c.Text("kind") == "console");
    }

    [Fact]
    public async Task An_alert_sent_to_the_console_banner_stays_until_it_is_acknowledged()
    {
        var admin = await App.SignedIn();

        var before = await admin.GetJson("/api/banners");
        var sent = await admin.PostAsJsonAsync("/api/channels/test", new { id = "console" });
        var after = await admin.GetJson("/api/banners");
        var again = await admin.GetJson("/api/banners");
        var id = after.GetProperty("items")[0].Text("id");
        var acknowledged = await admin.PostAsJsonAsync("/api/banners/acknowledge", new { id }).Json();
        var twice = await admin.PostAsJsonAsync("/api/banners/acknowledge", new { id }).Json();

        Assert.Empty(before.Items("items"));
        Assert.True(sent.IsSuccessStatusCode);
        Assert.Single(after.Items("items"));
        Assert.Equal("This notification is working", after.GetProperty("items")[0].Text("title"));
        Assert.Equal("test", after.GetProperty("items")[0].Text("tone"));
        Assert.True(after.GetProperty("version").GetInt64() > before.GetProperty("version").GetInt64());
        Assert.Single(again.Items("items"));
        Assert.Empty(acknowledged.Items("items"));
        Assert.Equal(acknowledged.GetProperty("version").GetInt64(), twice.GetProperty("version").GetInt64());
        Assert.Contains("\"ackBy\": \"", File.ReadAllText(Path.Combine(Data, "banners.json")));
    }

    [Fact]
    public async Task A_page_waiting_hears_as_soon_as_one_is_raised_and_an_all_clear_raises_nothing()
    {
        var banners = App.Services.GetRequiredService<Banners>();
        var waiting = banners.Wait(banners.Version, TimeSpan.FromSeconds(30), CancellationToken.None);
        var early = waiting.IsCompleted;

        banners.Raise(new MailNote("esxi02 is down", "down", [("Sensor", "esxi02"), ("Since", "9:41 PM")]));
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        banners.Raise(new MailNote("esxi02 is back up", "up", [("Sensor", "esxi02")]));
        var open = banners.Open();
        var passed = banners.Wait(0, TimeSpan.FromSeconds(30), CancellationToken.None);
        var done = banners.Acknowledge(null, "Avery");

        Assert.False(early);
        Assert.Single(open);
        Assert.Equal("esxi02 is down", open[0].Title);
        Assert.Equal("Sensor: esxi02 · Since: 9:41 PM", open[0].Text);
        Assert.True(passed.IsCompleted);
        Assert.Equal(["esxi02 is down"], done);
        Assert.Empty(banners.Open());
        Assert.Empty(banners.Acknowledge(null, "Avery"));
    }

    [Fact]
    public async Task A_sensor_that_goes_down_raises_the_banner_when_its_alert_type_sends_to_it_and_coming_back_leaves_it_up()
    {
        var admin = await App.SignedIn();
        await admin.SetAlerts(0, Channels.Console);
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.1", name = "Gateway" }).Ok();
        var banners = App.Services.GetRequiredService<Banners>();
        App.Probe.Finds["192.0.2.1"] = new Probe(false, Note: "No reply");
        await App.Minutes(3);
        var down = banners.Open();
        var history = await admin.GetStringAsync("/api/alerts/history");
        App.Probe.Finds["192.0.2.1"] = new Probe(true);
        await App.Minutes(3);
        var back = banners.Open();

        Assert.Single(down);
        Assert.Contains("Gateway", down[0].Title);
        Assert.Single(back);
        Assert.Equal(down[0].Id, back[0].Id);
        Assert.Contains("Console banner", history);
    }

    [Fact]
    public async Task Only_a_role_that_may_see_alert_banners_gets_them_or_acknowledges_them()
    {
        var admin = await App.SignedIn();
        var role = await admin.AddRole("Help desk", "ad.view");
        var pat = await admin.AddPerson("pat", role);
        App.Services.GetRequiredService<Banners>().Raise(
            new MailNote("A watched program was started on PC-SHOP", "down", [("Computer", "PC-SHOP")]));

        var seen = await pat.GetAsync("/api/banners");
        var acknowledged = await pat.PostAsJsonAsync("/api/banners/acknowledge", new { id = "" });
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Help desk",
            color = "#5FD4A0",
            permissions = new[] { "ad.view", "alerts.banner" },
        }).Ok();
        var allowed = await pat.GetJson("/api/banners");

        Assert.Equal(HttpStatusCode.Forbidden, seen.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, acknowledged.StatusCode);
        Assert.Single(App.Services.GetRequiredService<Banners>().Open());
        Assert.Single(allowed.Items("items"));
    }
}
