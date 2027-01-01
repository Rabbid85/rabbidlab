using System.Net;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ChannelsTests : AppTests
{
    [Fact]
    public async Task A_notification_needs_a_name_of_its_own_takes_only_its_kind_of_address_and_never_shows_or_stores_it_whole()
    {
        var admin = await App.SignedIn();

        var wrong = await admin.PostAsJsonAsync("/api/channels", new { kind = "discord", name = "Lab", url = "https://example.com/hook" });
        var nameless = await admin.PostAsJsonAsync("/api/channels", new
        {
            kind = "discord",
            url = "https://discord.com/api/webhooks/1302/secrettoken",
        });
        await admin.AddChannel("Lab alerts", "discord", "https://discord.com/api/webhooks/1302/secrettoken");
        var twice = await admin.PostAsJsonAsync("/api/channels", new { kind = "ntfy", name = "lab ALERTS", url = "https://ntfy.sh/lab" });
        var listed = await admin.GetStringAsync("/api/channels");

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Contains("Discord webhook", await wrong.Content.ReadAsStringAsync());
        Assert.Contains("Enter a name", await nameless.Content.ReadAsStringAsync());
        Assert.Contains("named lab ALERTS already exists", await twice.Content.ReadAsStringAsync());
        Assert.Contains("Lab alerts", listed);
        Assert.Contains("…oken", listed);
        Assert.DoesNotContain("secrettoken", listed);
        Assert.DoesNotContain("secrettoken", await File.ReadAllTextAsync(Path.Combine(Data, "channels.json")));
    }

    [Fact]
    public async Task An_email_notification_keeps_its_password_encrypted_and_refuses_what_cannot_work()
    {
        var admin = await App.SignedIn();
        object Smtp(object mail) => new { kind = "email", name = "Ops team", mail };

        var noPassword = await admin.PostAsJsonAsync("/api/channels", new
        {
            kind = "email",
            name = "Me",
            mail = new { provider = "gmail", username = "lab@example.com", to = new[] { "me@example.com" } },
        });
        var nobody = await admin.PostAsJsonAsync("/api/channels", Smtp(new
        {
            provider = "smtp",
            host = "smtp.contoso.com",
            port = 465,
            security = "ssl",
            from = "lab@contoso.com",
        }));
        var badFrom = await admin.PostAsJsonAsync("/api/channels", Smtp(new
        {
            provider = "smtp",
            host = "smtp.contoso.com",
            port = 587,
            from = "nobody",
            to = new[] { "ops@contoso.com" },
        }));
        var noSecret = await admin.PostAsJsonAsync("/api/channels", Smtp(new
        {
            provider = "m365",
            tenant = "contoso.onmicrosoft.com",
            clientId = Guid.NewGuid().ToString(),
            from = "lab@contoso.com",
            to = new[] { "ops@contoso.com" },
        }));
        var ssl = await admin.PostAsJsonAsync("/api/channels", Smtp(new
        {
            provider = "smtp",
            host = "smtp.contoso.com",
            port = 465,
            security = "ssl",
            username = "lab@contoso.com",
            password = "s3cret-pass",
            from = "lab@contoso.com",
            to = new[] { "ops@contoso.com" },
        }));
        var id = await ssl.Id();

        // without the password, so the stored one stays
        await admin.PostAsJsonAsync($"/api/channels/{id}", Smtp(new
        {
            provider = "smtp",
            host = "smtp.contoso.com",
            port = 465,
            security = "ssl",
            username = "lab@contoso.com",
            from = "lab@contoso.com",
            to = new[] { "ops@contoso.com", "me@contoso.com" },
        })).Ok();
        await admin.PostAsJsonAsync("/api/channels/test", new { id }).Ok();
        var listed = await admin.GetStringAsync("/api/channels");

        Assert.Contains("app password", await noPassword.Content.ReadAsStringAsync());
        Assert.Contains("at least one recipient", await nobody.Content.ReadAsStringAsync());
        Assert.Contains("From must be", await badFrom.Content.ReadAsStringAsync());
        Assert.Contains("client secret", await noSecret.Content.ReadAsStringAsync());
        Assert.Equal("ssl", App.Mail.With.Single().Security);
        Assert.Equal(465, App.Mail.With.Single().Port);
        Assert.Equal(2, App.Mail.With.Single().To.Count);
        Assert.Contains("\"hasPassword\":true", listed);
        Assert.Contains("SSL/TLS", listed);
        Assert.DoesNotContain("s3cret-pass", listed);
        Assert.DoesNotContain("s3cret-pass", await File.ReadAllTextAsync(Path.Combine(Data, "channels.json")));
    }

    [Fact]
    public async Task The_one_mail_server_from_before_becomes_the_notification_called_email()
    {
        await File.WriteAllTextAsync(
            Path.Combine(Data, "mail.json"),
            """
                {"provider":"smtp","host":"smtp.gmail.com","port":587,"security":"starttls","username":"lab@example.com",
                "from":"lab@example.com","to":["me@example.com"]}
                """);
        var admin = await App.SignedIn();

        var listed = await admin.GetStringAsync("/api/channels");

        Assert.Contains("\"id\":\"email\"", listed);
        Assert.Contains("\"name\":\"Email\"", listed);
        Assert.Contains("\"provider\":\"gmail\"", listed);
    }

    [Fact]
    public async Task A_new_sensor_starts_with_the_usual_alert_type_and_alerts_reach_each_notification_on_it()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        var phone = await admin.AddChannel("Phone", "ntfy", "https://ntfy.sh/lab-alerts");
        await admin.SetAlerts(0, me, phone);
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.1", name = "Gateway" }).Ok();

        App.Probe.Finds["192.0.2.1"] = new Probe(false, Note: "No reply");
        await App.Minutes(3);
        var sensor = App.Services.GetRequiredService<Sensors>().All().Single();
        var history = await admin.GetStringAsync("/api/alerts/history");

        Assert.Equal(App.Services.GetRequiredService<Alerts>().StartType().Id, sensor.Rule);
        Assert.Null(sensor.Channels);
        Assert.Contains(App.Mail.Sent, m => m.Subject == "Gateway is down");
        Assert.Equal("gmail", App.Mail.With[0].Provider);
        Assert.Contains(
            App.Hooks.Sent,
            h => h.Kind == "ntfy" && h.Url == "https://ntfy.sh/lab-alerts" && h.Note.Subject == "Gateway is down");
        Assert.Contains("Gateway is down", history);
        Assert.Contains("\"outcome\":\"sent\"", history);
    }

    [Fact]
    public async Task A_channel_says_everything_that_sends_to_it()
    {
        var admin = await App.SignedIn();
        var desk = await admin.AddChannel("Help desk", "ntfy", "https://ntfy.sh/help-desk");
        var spare = await admin.AddChannel("Spare", "ntfy", "https://ntfy.sh/spare");
        await admin.SetAlerts(0, desk);
        await admin.PostAsJsonAsync("/api/event-alerts/rules", new
        {
            @event = "signin.lock",
            name = "Lockouts",
            to = new[] { desk },
        }).Ok();
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.1", name = "Gateway" }).Ok();

        var uses = App.Services.GetRequiredService<ChannelUses>();
        var used = uses.Of(desk);

        Assert.Equal((1, 1), (used.Types, used.Alerts));
        Assert.Contains("Lockouts", used.Names);
        Assert.Empty(uses.Of(spare).Names);
    }

    [Fact]
    public async Task An_alert_is_laid_out_as_a_card_with_its_banner_for_each_service()
    {
        var admin = await App.SignedIn();
        await admin.SetAlerts(0, await admin.AddChannel("Lab", "discord", "https://discord.com/api/webhooks/1302/secrettoken"));
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.1", name = "Gate_way" }).Ok();
        App.Probe.Finds["192.0.2.1"] = new Probe(false, Note: "No reply");
        await App.Minutes(3);
        var note = App.Hooks.Sent.Single(h => h.Kind == "discord").Note;

        var discord = JsonSerializer.Serialize(ChannelCards.Discord(note.Card!, null));
        var embed = JsonSerializer.Serialize(ChannelCards.Body("discord", note));
        var slack = JsonSerializer.Serialize(ChannelCards.Body("slack", note));
        var teams = JsonSerializer.Serialize(ChannelCards.Body("teams", note));
        var hook = JsonSerializer.Serialize(ChannelCards.Body("webhook", note));

        Assert.Equal("down", note.Card!.Banner);
        Assert.Contains("\"flags\":32768", discord);
        Assert.Contains("\"type\":17", discord);
        Assert.Contains("Assets/alerts/icons/down.png", discord);
        // a _ in a name is not formatting, and Discord shows t:...:t in each reader's own time zone
        Assert.Contains("## Gate\\\\_way is down", discord);
        Assert.Matches("t:[0-9]+:t", discord);
        Assert.Contains("\"image\":{\"url\":\"https://raw.githubusercontent.com/", embed);
        Assert.Contains("\"type\":\"image\"", slack);
        Assert.Contains("\"width\":\"Full\"", teams);
        Assert.Contains("\"card\":{\"state\":\"down\"", hook);
    }

    [Theory]
    [InlineData("critical", "down")]
    [InlineData("warning", "warn")]
    [InlineData("info", "note")]
    public async Task An_alert_that_is_not_about_a_sensor_has_the_picture_of_its_severity(string severity, string state)
    {
        var admin = await App.SignedIn();
        var chat = await admin.AddChannel("Lab alerts", "discord", "https://discord.com/api/webhooks/1/abc");
        await admin.PostAsJsonAsync("/api/event-alerts/rules", new { @event = "signin.fail", times = 1, severity, to = new[] { chat } }).Ok();
        var fact = new AlertFact("signin.fail", "jsmith failed to sign in", "From 10.0.0.5.", "jsmith");

        await App.Services.GetRequiredService<EventAlerts>().Handle(fact, CancellationToken.None);
        var note = App.Hooks.Sent.Single(h => h.Kind == "discord").Note;

        Assert.Contains($"Assets/alerts/icons/{severity}.png", JsonSerializer.Serialize(ChannelCards.Discord(note.Card!, null)));
        Assert.Contains($"\"card\":{{\"state\":\"{state}\"", JsonSerializer.Serialize(ChannelCards.Body("webhook", note)));
        Assert.Equal("alerts", note.Card!.Page);
    }

    [Fact]
    public void Every_alert_picture_is_there_wide_and_as_a_square_icon()
    {
        string[] pictures = ["down", "up", "warn", "test", "many", "critical", "warning", "info", "offline", "online"];

        Assert.All(pictures, picture => Assert.True(File.Exists(Path.Combine(Repo.Assets, "alerts", $"{picture}.png")), picture));
        Assert.All(pictures, picture => Assert.True(File.Exists(Path.Combine(Repo.Assets, "alerts", "icons", $"{picture}.png")), picture));
    }

    [Fact]
    public async Task In_Discord_an_alert_is_a_sentence_with_its_icon_beside_it_and_a_button_to_its_page()
    {
        var admin = await App.SignedIn();
        await admin.SetAlerts(0, await admin.AddChannel("Lab", "discord", "https://discord.com/api/webhooks/1302/secrettoken"));
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.1", name = "Gateway" }).Ok();
        App.Probe.Finds["192.0.2.1"] = new Probe(false, Note: "No reply");
        await App.Minutes(3);
        var card = App.Hooks.Sent.Single(h => h.Kind == "discord").Note.Card!;

        var linked = JsonSerializer.SerializeToElement(ChannelCards.Discord(card, "https://lab.contoso.com/#sensors"));
        var bare = JsonSerializer.Serialize(ChannelCards.Discord(card, null));
        var parts = linked.GetProperty("components")[0].GetProperty("components");
        var words = parts[0].GetProperty("components")[0].GetProperty("content").GetString()!.Split('\n');
        var button = parts[1].GetProperty("components")[0];

        Assert.Equal("sensors", card.Page);
        Assert.Equal("## Gateway is down", words[0]);

        // how long it has been down is in the sentence, so the small print leaves it out
        Assert.Matches(@"^Stopped responding at <t:[0-9]+:t>\. \*\*Down for [0-9]+ \w+\*\* so far\.$", words[1]);
        Assert.StartsWith("-# No reply · ", words[2]);
        Assert.EndsWith("checked every minute", words[2]);
        Assert.DoesNotContain("Down for", words[2]);
        Assert.Equal(3, words.Length);

        Assert.Equal(11, parts[0].GetProperty("accessory").GetProperty("type").GetInt32());
        Assert.Equal("Open in Rabbid Lab", button.GetProperty("label").GetString());
        Assert.Equal("https://lab.contoso.com/#sensors", button.GetProperty("url").GetString());
        Assert.DoesNotContain("accent_color", bare);
        Assert.DoesNotContain("\"style\":5", bare);
    }

    [Fact]
    public void What_the_client_did_about_a_watched_program_is_in_bold()
    {
        Assert.Equal("Run by CONTOSO\\kim. The client **ended it**.", Watching.Marked("Run by CONTOSO\\kim. The client ended it."));
        Assert.Equal("The client **could not end it**: Access is denied.", Watching.Marked("The client could not end it: Access is denied."));
        Assert.Equal("Nothing was done on the computer.", Watching.Marked("Nothing was done on the computer."));
    }

    [Fact]
    public void A_link_to_the_console_is_https_when_there_is_one_and_has_no_port_when_443_answers()
    {
        Assert.Equal("https://lab.contoso.com", ConsoleLinks.Address(["https://*:8420", "https://*:443", "http://*:80"], "lab.contoso.com"));
        Assert.Equal("https://lab.contoso.com:8420", ConsoleLinks.Address(["http://*:80", "https://*:8420"], "lab.contoso.com"));
        Assert.Equal("http://lab01:8421", ConsoleLinks.Address(["http://+:8421"], "lab01"));
        Assert.Null(ConsoleLinks.Address([], "lab01"));

        // an alert with no page gets no button
        Assert.Null(App.Services.GetRequiredService<ConsoleLinks>().To(null));
    }

    [Fact]
    public async Task A_sensor_that_alerts_when_it_answers_is_down_after_one_miss_when_asked()
    {
        var admin = await App.SignedIn();
        await admin.SetAlerts(0, await admin.AddMail());
        await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "ping",
            target = "192.0.2.50",
            name = "Test server",
            invert = true,
            downAfter = 1,
        }).Ok();

        // the fake answers every ping
        await App.Minutes();

        Assert.Contains(App.Mail.Sent, m => m.Subject == "Test server is down");
    }

    [Fact]
    public async Task Quiet_hours_hold_a_warning_until_they_are_over_but_a_down_alert_still_goes()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        await admin.SetAlerts(0, me);
        await admin.PostAsJsonAsync("/api/alerts/rules/sensor.cert", new { on = true, limit = 21, again = 0, to = new[] { me } }).Ok();

        var now = TimeZoneInfo.ConvertTimeFromUtc(App.Clock.GetUtcNow().UtcDateTime, TimeZoneInfo.Local);
        var halfHour = now.AddMinutes(-now.Minute % 30);
        var from = halfHour.AddHours(-1).ToString("HH:mm");
        var to = halfHour.AddHours(1).ToString("HH:mm");
        await admin.PostAsJsonAsync("/api/alerts/quiet", new { on = true, from, to, downStillGoes = true }).Ok();
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "cert", target = "nas.contoso.com", name = "NAS certificate" }).Ok();
        await admin.PostAsJsonAsync("/api/sensors", new { kind = "ping", target = "192.0.2.9", name = "Switch" }).Ok();

        App.Probe.Finds["nas.contoso.com"] = new Probe(true, 10, "Expires in 5 days", Warn: true);
        App.Probe.Finds["192.0.2.9"] = new Probe(false, Note: "No reply");
        await App.Minutes(3);
        var during = App.Mail.Sent.Select(m => m.Subject).ToList();
        var history = await admin.GetStringAsync("/api/alerts/history");
        await App.Minutes(90);

        Assert.Contains("Switch is down", during);
        Assert.DoesNotContain(during, subject => subject.StartsWith("NAS certificate", StringComparison.Ordinal));
        Assert.Contains("\"outcome\":\"held\"", history);
        Assert.Contains(App.Mail.Sent, m => m.Subject == "NAS certificate: Expires in 5 days");
    }

    [Fact]
    public async Task Sign_ins_that_keep_failing_and_a_seat_gone_quiet_alert_by_their_rules()
    {
        var admin = await App.SignedIn();
        var me = await admin.AddMail();
        await admin.PostAsJsonAsync("/api/alerts/rules/signin.failing", new { on = true, limit = 3, to = new[] { me } }).Ok();
        await admin.PostAsJsonAsync("/api/alerts/rules/seat.offline", new { on = true, limit = 15, back = true, to = new[] { me } }).Ok();
        var clients = App.Services.GetRequiredService<Clients>();
        var (client, _, _, _) = clients.Join(new JoiningComputer("PC1", "Windows 11", "1.1.5", "192.0.2.5"));
        clients.Approve(client!.Id, "test");
        var watch = App.StartAlertWatch();

        for (var i = 0; i < 3; i++)
        {
            await App.Page().PostAsJsonAsync("/api/signin", new { username = "admin", password = "not it" });

            // past the wait each wrong password sets
            App.Clock.Advance(TimeSpan.FromSeconds(10));
        }

        await watch.Round(CancellationToken.None);
        var signIns = App.Mail.Sent.Select(m => m.Subject).ToList();
        App.Clock.Advance(TimeSpan.FromMinutes(16));
        await watch.Round(CancellationToken.None);

        Assert.Equal(["3 failed sign-ins for admin"], signIns);
        Assert.Contains(App.Mail.Sent, m => m.Subject == "PC1 stopped checking in");
    }

    [Fact]
    public async Task Pausing_a_sensor_keeps_everything_it_was_set_up_with()
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/sensors", new
        {
            kind = "web",
            target = "https://192.0.2.1",
            name = "UniFi",
            expect = "text",
            text = "UniFi OS",
            tags = new[] { "network", " Core " },
            certDays = 14,
            timeout = 30,
        }).Ok();
        var sensors = App.Services.GetRequiredService<Sensors>();

        await admin.PostAsJsonAsync($"/api/sensors/{sensors.All().Single().Id}/pause", new { paused = true }).Ok();
        var paused = sensors.All().Single();

        Assert.True(paused.Paused);
        Assert.Equal("UniFi OS", paused.Text);
        Assert.Equal(["network", "core"], paused.Tags);
        Assert.Equal(14, paused.CertDays);
        Assert.Equal(30, paused.Timeout);
    }
}
