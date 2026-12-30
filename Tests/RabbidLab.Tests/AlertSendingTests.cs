using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class AlertSendingTests : AppTests
{
    private Alerts Alerts => App.Services.GetRequiredService<Alerts>();

    private List<string> Subjects => [.. App.Mail.Sent.Select(note => note.Subject)];

    [Fact]
    public async Task An_alert_that_did_not_get_through_is_sent_again_in_order()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();

        App.Mail.Fails = "The internet is out.";
        var (_, failed) = await Send("DB01 is down", me);
        App.Mail.Fails = null;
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
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        App.Mail.Fails = "No.";
        await Send("DB01 is down", me);

        await RetryAfter(minutes: 2);
        App.Mail.Fails = null;
        await RetryAfter(minutes: 1);
        Assert.Empty(Subjects);

        await RetryAfter(minutes: 24 * 60);
        Assert.Empty(Subjects);
        Assert.Equal("failed", Assert.Single(Alerts.History(2, true, null)).Outcome);
    }

    [Fact]
    public async Task Fixing_the_notification_sends_what_was_waiting_at_the_next_try()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        App.Mail.Fails = "Wrong password.";
        await Send("DB01 is down", me);
        await RetryAfter(minutes: 2);

        App.Mail.Fails = null;
        await admin.PostAsJsonAsync("/api/channels/test", new { id = me }).Ok();
        await RetryAfter(minutes: 0);

        Assert.Contains("DB01 is down", Subjects);
    }

    [Fact]
    public async Task A_test_and_a_help_request_nobody_got_are_not_sent_again()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        App.Mail.Fails = "No.";
        await Send("Test", me, Alerts.Test);
        await Send("Help", me, Alerts.Help);

        App.Mail.Fails = null;
        await RetryAfter(minutes: 2);

        Assert.Empty(Subjects);
    }

    [Fact]
    public async Task An_event_alert_shows_as_sent_once_it_gets_through()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        var events = App.Services.GetRequiredService<EventAlerts>();
        events.Save(null, new EventRuleForm(Event: "signin.lock", To: [me], Name: "Lockouts"), "admin", [me], []);
        App.Mail.Fails = "No.";
        await events.Handle(new AlertFact("signin.lock", "gsutton is locked out", "Too many tries.", "gsutton"), CancellationToken.None);
        var before = events.Fired()[0].Sent;

        App.Mail.Fails = null;
        await RetryAfter(minutes: 2);

        Assert.Equal("failed", before);
        Assert.Equal(("sent", null), (events.Fired()[0].Sent, events.Fired()[0].Why));
        Assert.Contains(("What happened", "Too many tries."), App.Mail.Sent[0].Facts);
    }

    [Fact]
    public async Task A_lockout_during_quiet_hours_goes_out_once_they_are_over()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        await admin.PostAsJsonAsync("/api/alerts/rules/signin.failing", new { on = true, limit = 3, to = new[] { me } }).Ok();
        await QuietForTwoHours(admin);
        var watch = App.StartAlertWatch();
        var log = App.Services.GetRequiredService<ActivityLog>();
        for (var i = 0; i < 3; i++)
        {
            log.Record("jsmith", "10.0.0.9", "signin", "signin.failed", "Sign-in failed", "failed");
        }

        log.Record("jsmith", "10.0.0.9", "signin", "signin.locked", "Locked", "failed");

        await watch.Round(CancellationToken.None);
        await watch.Round(CancellationToken.None);
        var during = Subjects;
        App.Clock.Advance(TimeSpan.FromHours(3));
        await watch.Round(CancellationToken.None);
        await watch.Round(CancellationToken.None);

        Assert.Empty(during);
        Assert.Equal(["3 failed sign-ins for jsmith", "jsmith is locked out after too many failed sign-ins"], Subjects.Order());
        Assert.Equal(2, Alerts.History(1, false, null).Count(entry => entry.Outcome == "held"));
    }

    [Fact]
    public async Task An_offline_computer_is_not_alerted_again_after_a_restart_and_our_own_downtime_does_not_count()
    {
        var admin = await App.SignedIn();
        var watch = App.StartAlertWatch();
        var me = await admin.AddMail();
        await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true, back = true, to = new[] { me } }).Ok();
        var gone = Join("PC1");
        App.Clock.Advance(TimeSpan.FromMinutes(70));
        var fine = Join("PC2");
        await watch.Round(CancellationToken.None);
        Assert.Equal(["PC1 stopped checking in"], Subjects);

        RestartAfter(downFor: TimeSpan.FromHours(3));
        watch = App.StartAlertWatch();
        await watch.Round(CancellationToken.None);
        Assert.Empty(Subjects);

        var clients = App.Services.GetRequiredService<Clients>().All();
        clients.Single(client => client.Id == gone).LastSeen = App.Clock.GetUtcNow().UtcDateTime;
        clients.Single(client => client.Id == fine).LastSeen = App.Clock.GetUtcNow().UtcDateTime;
        await watch.Round(CancellationToken.None);
        Assert.Equal(["PC1 is checking in again"], Subjects);
    }

    [Fact]
    public async Task Renaming_a_notification_keeps_the_severity_it_gets()
    {
        var admin = await App.SignedIn();
        var hook = await admin.AddChannel("Hook", "webhook", "https://example.com/hook");
        await admin.PostAsJsonAsync($"/api/channels/{hook}/level", new { level = "warning" }).Ok();

        await admin.PostAsJsonAsync($"/api/channels/{hook}", new { name = "Renamed" }).Ok();

        Assert.Equal([hook], App.Services.GetRequiredService<Channels>().BySeverity("critical"));
    }

    [Fact]
    public async Task A_saved_mail_password_does_not_go_to_another_server()
    {
        var admin = await App.SignedIn();
        object Form(string host, string? password) => new
        {
            kind = "email",
            name = "Ops",
            mail = new { host, username = "lab", password, from = "lab@contoso.com", to = new[] { "ops@contoso.com" } },
        };
        var added = await admin.PostAsJsonAsync("/api/channels", Form("smtp.contoso.com", "secret"));
        var id = await added.Id();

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
        var banners = App.Services.GetRequiredService<Banners>();

        banners.Raise(new MailNote("PC1 stopped checking in", "down", [], card));

        Assert.Matches(@"^The client last checked in at \d+:\d\d (AM|PM)\.$", banners.Open()[0].Text);
    }

    [Fact]
    public async Task A_page_waiting_for_a_banner_lets_go_when_the_server_stops()
    {
        var admin = await App.SignedIn();
        var version = (await admin.GetJson("/api/banners")).GetProperty("version").GetInt64();
        var lifetime = App.Services.GetRequiredService<IHostApplicationLifetime>();

        // the real server lets open requests finish before it's gone, the test server doesn't
        Task<HttpResponseMessage>? waiting = null;
        lifetime.ApplicationStopping.Register(() => Task.WaitAny([waiting!], TimeSpan.FromSeconds(5)));

        waiting = admin.GetAsync($"/api/banners?since={version}");

        // one that is not held would be answered by now too
        await admin.GetJson("/api/banners");
        var early = waiting.IsCompleted;
        lifetime.StopApplication();

        Assert.False(early);
        Assert.Equal(HttpStatusCode.OK, await waiting.WaitAsync(TimeSpan.FromSeconds(5)).Status());
    }

    private Task<(List<string> Went, List<string> Failed)> Send(string subject, string to, string key = "sensor.down") =>
        Alerts.Send(key, new MailNote(subject, "down", []), [to], CancellationToken.None);

    private async Task RetryAfter(int minutes)
    {
        App.Clock.Advance(TimeSpan.FromMinutes(minutes));
        await Alerts.Retry(CancellationToken.None);
    }

    private async Task QuietForTwoHours(HttpClient admin)
    {
        var local = TimeZoneInfo.Local.ToLocal(App.Clock.GetUtcNow().UtcDateTime);
        var start = local.AddMinutes(-local.Minute % 30);
        var from = start.AddHours(-1).ToString("HH:mm");
        var to = start.AddHours(2).ToString("HH:mm");
        await admin.PostAsJsonAsync("/api/alerts/quiet", new { on = true, from, to }).Ok();
    }

    private string Join(string name)
    {
        var clients = App.Services.GetRequiredService<Clients>();
        var client = clients.Join(new JoiningComputer(name, "Windows 11", "1.1.5", "192.0.2.5")).Client!;
        clients.Approve(client.Id, "test");
        return client.Id;
    }

    private void RestartAfter(TimeSpan downFor)
    {
        var now = App.Clock.GetUtcNow();
        App.Services.GetRequiredService<Clients>().Flush();
        Restart();
        App.Clock.Advance(now - App.Clock.GetUtcNow() + downFor);
    }
}
