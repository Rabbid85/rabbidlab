using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>alerts get there: retries, quiet hours, restarts</summary>
public sealed class AlertSendingTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-sending-" + Guid.NewGuid().ToString("N"));
    private TestApp app;

    public AlertSendingTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
    }

    private Alerts Alerts => app.Services.GetRequiredService<Alerts>();

    private AlertWatch Watch => app.Services.GetServices<IHostedService>().OfType<AlertWatch>().Single();

    private List<string> Subjects => [.. app.Mail.Sent.Select(note => note.Subject)];

    public void Dispose()
    {
        app.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // windows cleans temp up
        }
    }

    [Fact]
    public async Task An_alert_that_did_not_get_through_is_sent_again_in_order()
    {
        var admin = await app.SignedIn();
        var me = await TestApp.Notification(admin);

        app.Mail.Fails = "The internet is out.";
        var (_, failed) = await Send("DB01 is down", me);
        app.Mail.Fails = null;
        await Send("DB01 is back up", me);
        var before = Subjects;
        await RetryAfter(minutes: 2);

        Assert.Equal(["Me: The internet is out."], failed);
        Assert.Empty(before);
        Assert.Equal(["DB01 is down", "DB01 is back up"], Subjects);
        Assert.All(Alerts.History(1, false, null), entry => Assert.Equal(("sent", null), (entry.Outcome, entry.Why)));

        await RetryAfter(minutes: 60);
        Assert.Equal(2, Subjects.Count);
    }

    [Fact]
    public async Task Retries_slow_down_and_stop_after_a_day()
    {
        var admin = await app.SignedIn();
        var me = await TestApp.Notification(admin);
        app.Mail.Fails = "No.";
        await Send("DB01 is down", me);

        await RetryAfter(minutes: 2);
        app.Mail.Fails = null;
        await RetryAfter(minutes: 1);
        Assert.Empty(Subjects);

        await RetryAfter(minutes: 24 * 60);
        Assert.Empty(Subjects);
        Assert.Equal("failed", Assert.Single(Alerts.History(2, true, null)).Outcome);
    }

    [Fact]
    public async Task Fixing_the_notification_sends_what_was_waiting_at_the_next_try()
    {
        var admin = await app.SignedIn();
        var me = await TestApp.Notification(admin);
        app.Mail.Fails = "Wrong password.";
        await Send("DB01 is down", me);
        await RetryAfter(minutes: 2);

        app.Mail.Fails = null;
        (await admin.PostAsJsonAsync("/api/channels/test", new { id = me })).EnsureSuccessStatusCode();
        await RetryAfter(minutes: 0);

        Assert.Contains("DB01 is down", Subjects);
    }

    [Fact]
    public async Task A_test_and_a_help_request_nobody_got_are_not_sent_again()
    {
        var admin = await app.SignedIn();
        var me = await TestApp.Notification(admin);
        app.Mail.Fails = "No.";
        await Send("Test", me, Alerts.Test);
        await Send("Help", me, Alerts.Help);

        app.Mail.Fails = null;
        await RetryAfter(minutes: 2);

        Assert.Empty(Subjects);
    }

    [Fact]
    public async Task An_event_alert_shows_as_sent_once_it_gets_through()
    {
        var admin = await app.SignedIn();
        var me = await TestApp.Notification(admin);
        var events = app.Services.GetRequiredService<EventAlerts>();
        events.Save(null, new EventRuleForm(Event: "signin.lock", To: [me], Name: "Lockouts"), "admin", [me], []);
        app.Mail.Fails = "No.";
        await events.Handle(new AlertFact("signin.lock", "gsutton is locked out", "Too many tries.", "gsutton"), CancellationToken.None);
        var before = events.Fired()[0].Sent;

        app.Mail.Fails = null;
        await RetryAfter(minutes: 2);

        Assert.Equal("failed", before);
        Assert.Equal(("sent", null), (events.Fired()[0].Sent, events.Fired()[0].Why));
        Assert.Contains(("What happened", "Too many tries."), app.Mail.Sent[0].Facts);
    }

    [Fact]
    public async Task A_lockout_during_quiet_hours_goes_out_once_they_are_over()
    {
        var admin = await app.SignedIn();
        var me = await TestApp.Notification(admin);
        (await admin.PostAsJsonAsync("/api/alerts/rules/signin.failing", new { on = true, limit = 3, to = new[] { me } })).EnsureSuccessStatusCode();
        await QuietForTwoHours(admin);
        var log = app.Services.GetRequiredService<ActivityLog>();
        for (var i = 0; i < 3; i++)
        {
            log.Record("jsmith", "10.0.0.9", "signin", "signin.failed", "Sign-in failed", "failed");
        }
        log.Record("jsmith", "10.0.0.9", "signin", "signin.locked", "Locked", "failed");

        await Watch.Round(CancellationToken.None);
        await Watch.Round(CancellationToken.None);
        var during = Subjects;
        app.Clock.Advance(TimeSpan.FromHours(3));
        await Watch.Round(CancellationToken.None);
        await Watch.Round(CancellationToken.None);

        Assert.Empty(during);
        Assert.Equal(["3 failed sign-ins for jsmith", "jsmith is locked out after too many failed sign-ins"], Subjects.Order());
        Assert.Equal(2, Alerts.History(1, false, null).Count(entry => entry.Outcome == "held"));
    }

    [Fact]
    public async Task An_offline_computer_is_not_alerted_again_after_a_restart_and_our_own_downtime_does_not_count()
    {
        // the app's own rounds would send some of these twice
        await Watch.StopAsync(CancellationToken.None);
        var admin = await app.SignedIn();
        var me = await TestApp.Notification(admin);
        (await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true, back = true, to = new[] { me } })).EnsureSuccessStatusCode();
        var gone = Join("PC1");
        app.Clock.Advance(TimeSpan.FromMinutes(70));
        var fine = Join("PC2");
        await Watch.Round(CancellationToken.None);
        Assert.Equal(["PC1 stopped checking in"], Subjects);

        Restart(downFor: TimeSpan.FromHours(3));
        await Watch.StopAsync(CancellationToken.None);
        await Watch.Round(CancellationToken.None);
        Assert.Empty(Subjects);

        var clients = app.Services.GetRequiredService<Clients>().All();
        clients.Single(client => client.Id == gone).LastSeen = app.Clock.GetUtcNow().UtcDateTime;
        clients.Single(client => client.Id == fine).LastSeen = app.Clock.GetUtcNow().UtcDateTime;
        await Watch.Round(CancellationToken.None);
        Assert.Equal(["PC1 is checking in again"], Subjects);
    }

    [Fact]
    public async Task Renaming_a_notification_keeps_the_severity_it_gets()
    {
        var admin = await app.SignedIn();
        var hook = await TestApp.Notification(admin, "Hook", "webhook", "https://example.com/hook");
        (await admin.PostAsJsonAsync($"/api/channels/{hook}/level", new { level = "warning" })).EnsureSuccessStatusCode();

        (await admin.PostAsJsonAsync($"/api/channels/{hook}", new { name = "Renamed" })).EnsureSuccessStatusCode();

        Assert.Equal([hook], app.Services.GetRequiredService<Channels>().BySeverity("critical"));
    }

    [Fact]
    public async Task A_saved_mail_password_does_not_go_to_another_server()
    {
        var admin = await app.SignedIn();
        object Form(string host, string? password) => new
        {
            kind = "email",
            name = "Ops",
            mail = new { host, username = "lab", password, from = "lab@contoso.com", to = new[] { "ops@contoso.com" } },
        };
        var added = await admin.PostAsJsonAsync("/api/channels", Form("smtp.contoso.com", "secret"));
        var id = (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var same = await admin.PostAsJsonAsync($"/api/channels/{id}", Form("SMTP.contoso.com", null));
        var other = await admin.PostAsJsonAsync($"/api/channels/{id}", Form("smtp.example.com", null));
        var typed = await admin.PostAsJsonAsync($"/api/channels/{id}", Form("smtp.example.com", "secret"));

        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Contains("Enter the password again", await other.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, typed.StatusCode);
    }

    [Theory]
    [InlineData("https://discord.com/api/webhooks/1/a", true)]
    [InlineData("https://canary.discord.com/api/webhooks/1/a", true)]
    [InlineData("https://evildiscord.com/api/webhooks/1/a", false)]
    [InlineData("https://discord.com.example.com/api/webhooks/1/a", false)]
    public void Only_Discords_own_addresses_are_Discord(string url, bool isFine)
    {
        Assert.Equal(isFine, Channels.Check("discord", url) is null);
    }

    [Fact]
    public void The_console_banner_says_when()
    {
        var card = new AlertCard("down", "PC1 stopped checking in", "The client last checked in at {when}.", [], "Lab", DateTime.UtcNow);
        var banners = app.Services.GetRequiredService<Banners>();

        banners.Raise(new MailNote("PC1 stopped checking in", "down", [], card));

        Assert.Matches(@"^The client last checked in at \d+:\d\d (AM|PM)\.$", banners.Open()[0].Text);
    }

    [Fact]
    public async Task A_page_waiting_for_a_banner_lets_go_when_the_server_stops()
    {
        var admin = await app.SignedIn();
        var version = (await admin.GetFromJsonAsync<JsonElement>("/api/banners")).GetProperty("version").GetInt64();

        var waiting = admin.GetAsync($"/api/banners?since={version}");
        await Task.Delay(300);
        var early = waiting.IsCompleted;
        app.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();

        Assert.False(early);
        Assert.Equal(HttpStatusCode.OK, (await waiting.WaitAsync(TimeSpan.FromSeconds(5))).StatusCode);
    }

    private Task<(List<string> Went, List<string> Failed)> Send(string subject, string to, string key = "sensor.down") =>
        Alerts.Send(key, new MailNote(subject, "down", []), [to], CancellationToken.None);

    private async Task RetryAfter(int minutes)
    {
        app.Clock.Advance(TimeSpan.FromMinutes(minutes));
        await Alerts.Retry(CancellationToken.None);
    }

    private async Task QuietForTwoHours(HttpClient admin)
    {
        var local = TimeZoneInfo.Local.ToLocal(app.Clock.GetUtcNow().UtcDateTime);
        var start = local.AddMinutes(-local.Minute % 30);
        var from = start.AddHours(-1).ToString("HH:mm");
        var to = start.AddHours(2).ToString("HH:mm");
        (await admin.PostAsJsonAsync("/api/alerts/quiet", new { on = true, from, to })).EnsureSuccessStatusCode();
    }

    private string Join(string name)
    {
        var clients = app.Services.GetRequiredService<Clients>();
        var client = clients.Join(new JoiningComputer(name, "Windows 11", "1.1.5", "192.0.2.5")).Client!;
        clients.Approve(client.Id, "test");
        return client.Id;
    }

    private void Restart(TimeSpan downFor)
    {
        var now = app.Clock.GetUtcNow();
        app.Services.GetRequiredService<Clients>().Flush();
        app.Dispose();
        app = new TestApp(data);
        app.Clock.Advance(now - app.Clock.GetUtcNow() + downFor);
    }
}
