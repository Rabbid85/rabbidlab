using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>The console banner: a notification that is always there, and an alert sent to it stays until someone acknowledges it.</summary>
public sealed class BannersTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-banners-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public BannersTests()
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
            // Left for the temp folder's own cleanup.
        }
    }

    [Fact]
    public async Task The_console_banner_is_always_a_notification_and_is_not_one_to_change_or_delete()
    {
        var admin = await app.SignedIn();

        var listed = await admin.GetStringAsync("/api/channels");
        var changed = await admin.PostAsJsonAsync("/api/channels/console", new { name = "Mine" });
        var deleted = await admin.PostAsJsonAsync("/api/channels/console/delete", new { });
        var added = await admin.PostAsJsonAsync("/api/channels", new { kind = "console", name = "Another banner" });
        var after = await admin.GetFromJsonAsync<JsonElement>("/api/channels");

        Assert.Contains("\"id\":\"console\"", listed);
        Assert.Contains("Every page, until acknowledged", listed);
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, deleted.StatusCode);
        Assert.Contains("cannot be deleted", await deleted.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, added.StatusCode);
        Assert.Single(after.GetProperty("channels").EnumerateArray(), c => c.GetProperty("kind").GetString() == "console");
    }

    [Fact]
    public async Task An_alert_sent_to_the_console_banner_stays_until_it_is_acknowledged()
    {
        var admin = await app.SignedIn();

        var before = await admin.GetFromJsonAsync<JsonElement>("/api/banners");
        var sent = await admin.PostAsJsonAsync("/api/channels/test", new { id = "console" });
        var after = await admin.GetFromJsonAsync<JsonElement>("/api/banners");
        var again = await admin.GetFromJsonAsync<JsonElement>("/api/banners");
        var id = after.GetProperty("items")[0].GetProperty("id").GetString();
        var acknowledged = await (await admin.PostAsJsonAsync("/api/banners/acknowledge", new { id })).Content.ReadFromJsonAsync<JsonElement>();
        var twice = await (await admin.PostAsJsonAsync("/api/banners/acknowledge", new { id })).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(0, before.GetProperty("items").GetArrayLength());
        Assert.True(sent.IsSuccessStatusCode);
        Assert.Equal(1, after.GetProperty("items").GetArrayLength());
        Assert.Equal("This notification is working", after.GetProperty("items")[0].GetProperty("title").GetString());
        Assert.Equal("test", after.GetProperty("items")[0].GetProperty("tone").GetString());
        Assert.True(after.GetProperty("version").GetInt64() > before.GetProperty("version").GetInt64());
        Assert.Equal(1, again.GetProperty("items").GetArrayLength());
        Assert.Equal(0, acknowledged.GetProperty("items").GetArrayLength());
        Assert.Equal(acknowledged.GetProperty("version").GetInt64(), twice.GetProperty("version").GetInt64());
        Assert.Contains("\"ackBy\": \"", File.ReadAllText(Path.Combine(data, "banners.json")));
    }

    [Fact]
    public async Task A_page_waiting_hears_as_soon_as_one_is_raised_and_an_all_clear_raises_nothing()
    {
        var banners = app.Services.GetRequiredService<Banners>();
        var waiting = banners.Wait(banners.Version, TimeSpan.FromSeconds(30), CancellationToken.None);
        var early = waiting.IsCompleted;

        banners.Raise(new MailNote("esxi02 is down", "down", [("Sensor", "esxi02"), ("Since", "9:41 PM")]));
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        banners.Raise(new MailNote("esxi02 is back up", "up", [("Sensor", "esxi02")]));
        var open = banners.Open();
        var passed = banners.Wait(0, TimeSpan.FromSeconds(30), CancellationToken.None);
        var done = banners.Acknowledge(null, "Anthony");

        Assert.False(early);
        Assert.Single(open);
        Assert.Equal("esxi02 is down", open[0].Title);
        Assert.Equal("Sensor: esxi02 · Since: 9:41 PM", open[0].Text);
        Assert.True(passed.IsCompleted);
        Assert.Equal(["esxi02 is down"], done);
        Assert.Empty(banners.Open());
        Assert.Empty(banners.Acknowledge(null, "Anthony"));
    }

    [Fact]
    public async Task A_sensor_that_goes_down_raises_the_banner_when_its_alert_type_sends_to_it_and_coming_back_leaves_it_up()
    {
        var admin = await app.SignedIn();
        await TestApp.Alerting(admin, 0, Channels.Console);
        (await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.168.2.1", name = "Gateway" })).EnsureSuccessStatusCode();
        var sensors = app.Services.GetRequiredService<Sensors>();
        var banners = app.Services.GetRequiredService<Banners>();
        async Task Minutes(int n)
        {
            for (var i = 0; i < n; i++)
            {
                app.Clock.Advance(TimeSpan.FromMinutes(1));
                await sensors.Tick(CancellationToken.None);
            }
        }

        app.Probe.Finds["192.168.2.1"] = new Probe(false, Note: "No reply");
        await Minutes(3);
        var down = banners.Open();
        var history = await admin.GetStringAsync("/api/alerts/history");
        app.Probe.Finds["192.168.2.1"] = new Probe(true);
        await Minutes(3);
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
        var admin = await app.SignedIn();
        var role = (await (await admin.PostAsJsonAsync("/api/roles", new { name = "HR", color = "#5FD4A0" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "HR", color = "#5FD4A0", permissions = new[] { "ad.view" } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "hr1", password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();
        var hr = await app.SignedIn("hr1", "user password");
        app.Services.GetRequiredService<Banners>().Raise(new MailNote("Mimikatz was started on PC-SHOP", "down", [("Computer", "PC-SHOP")]));

        var seen = await hr.GetAsync("/api/banners");
        var acknowledged = await hr.PostAsJsonAsync("/api/banners/acknowledge", new { id = "" });
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "HR", color = "#5FD4A0", permissions = new[] { "ad.view", "alerts.banner" } })).EnsureSuccessStatusCode();
        var allowed = await hr.GetFromJsonAsync<JsonElement>("/api/banners");

        Assert.Equal(HttpStatusCode.Forbidden, seen.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, acknowledged.StatusCode);
        Assert.Single(app.Services.GetRequiredService<Banners>().Open());
        Assert.Equal(1, allowed.GetProperty("items").GetArrayLength());
    }
}
