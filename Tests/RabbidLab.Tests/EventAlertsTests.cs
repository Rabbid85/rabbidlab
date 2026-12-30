using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class EventAlertsTests : AppTests
{
    private static ActivityEntry Act(string action, string title, string by = "admin", string result = "ok") =>
        new(DateTime.UtcNow, by, "10.0.0.5", "users", action, title, result, null);

    private static AuditEntry Audit(
        string what,
        string dn,
        string kind,
        string attribute,
        List<string> old,
        List<string> now,
        string account = "CONTOSO\\priya",
        string correlation = "op1") =>
        new($"DC01:{correlation}", DateTime.UtcNow, "DC01", 5136, correlation, what, dn, null, kind, attribute, old, now, account, "Priya Nair");

    [Fact]
    public void The_activity_log_becomes_what_alerts_are_about()
    {
        Assert.Equal(("signin.fail", "jsmith"), Pair(AlertFacts.FromActivity(Act("signin.failed", "Sign-in failed", "jsmith", "failed"))));
        Assert.Null(AlertFacts.FromActivity(Act("signin.failed", "Sign-in failed", SignIn.Unknown, "failed")));
        Assert.Equal(
            ("ad.password", "gsutton"),
            Pair(AlertFacts.FromActivity(Act("ad.password", "Reset the password for gsutton (must change at next sign-in)"))));
        Assert.Equal("rl.role", AlertFacts.FromActivity(Act("role.member.add", "Added Owen Park to Administrators"))?.Event);
        Assert.Equal(
            ("rl.flow", "gsutton"),
            Pair(AlertFacts.FromActivity(Act("ad.offboard.stage", "Ran offboarding stage 1 of 3 for gsutton", result: "failed"))));
        Assert.Null(AlertFacts.FromActivity(Act("ad.offboard.stage", "Ran offboarding stage 1 of 3 for gsutton")));
        Assert.Equal("dev.new", AlertFacts.FromActivity(Act("client.join", "GREG-LT connected and is pending approval"))?.Event);

        var back = AlertFacts.FromActivity(Act("client.rollback", "Client on GREG-LT rolled back from 1.1.571 to 1.1.570", result: "warn"));
        Assert.Equal(("dev.rollback", "GREG-LT"), (back?.Event, back?.Computer));
        Assert.Null(AlertFacts.FromActivity(Act("gpo.view", "Opened Default Domain Policy")));
    }

    private static (string, string?) Pair(AlertFact? fact) => (fact?.Event ?? "", fact?.Subject);

    [Fact]
    public void The_ad_audit_becomes_group_changes_deletes_and_changes_made_elsewhere()
    {
        var facts = AlertFacts.FromAudit(
            [
                Audit("changed", "CN=Domain Admins,CN=Users,DC=contoso,DC=com", "group", "member", [],
                [
                    "CN=Owen Park,OU=IT,DC=contoso,DC=com",
                ]),
                Audit("deleted", "CN=Sam Holt,OU=Staff,DC=contoso,DC=com", "user", AuditEntries.Whole, [], [], correlation: "op2"),
                Audit(
                    "changed",
                    "CN=Tom Becker,OU=Staff,DC=contoso,DC=com",
                    "user",
                    "userAccountControl",
                    ["512"],
                    ["514"],
                    "CONTOSO\\svc-rabbidlab",
                    "op3"),
            ],
            "svc-rabbidlab");
        var added = Assert.Single(facts, f => f.Event == "ad.group.add");
        Assert.Equal(("Owen Park was added to Domain Admins", "Domain Admins", "Owen Park"), (added.Title, added.Group, added.SubjectName));
        Assert.Contains(facts, f => f.Event == "ad.delete" && f.What == "user" && f.SubjectName == "Sam Holt");
        Assert.Contains(
            facts,
            f => f.Event == "ad.disable"
                && f.Title == "The user Tom Becker was disabled"
                && f.Text.StartsWith("By Rabbid Lab", StringComparison.Ordinal));

        // Changed elsewhere: once per operation, and never for the service account.
        Assert.Equal(2, facts.Count(f => f.Event == "ad.outside"));
    }

    [Fact]
    public void A_rule_matches_its_event_its_person_and_its_conditions()
    {
        var group = new EventRule { Event = "ad.group.add", Conditions = [new() { Field = "group", Op = "is", Value = "Domain Admins" }] };
        Assert.True(RuleMatch.Matches(group, new("ad.group.add", "t", "x", Group: "domain admins")));
        Assert.False(RuleMatch.Matches(group, new("ad.group.add", "t", "x", Group: "VPN users")));

        var about = new EventRule { Event = "signin.lock", About = "gsutton", AboutName = "Greg Sutton" };
        Assert.True(RuleMatch.Matches(about, new("signin.lock", "t", "x", "GSUTTON")));
        Assert.True(RuleMatch.Matches(about, new("signin.lock", "t", "x", SubjectName: "Greg Sutton")));
        Assert.False(RuleMatch.Matches(about, new("signin.lock", "t", "x", "lortiz")));

        var servers = new EventRule { Event = "dev.updates", Computers = "servers" };
        Assert.True(RuleMatch.Matches(servers, new("dev.updates", "t", "x", Os: "Windows Server 2022")));
        Assert.False(RuleMatch.Matches(servers, new("dev.updates", "t", "x", Os: "Windows 11 Pro")));
        Assert.False(RuleMatch.Matches(new EventRule { Event = "dev.updates", On = false }, new("dev.updates", "t", "x")));
    }

    [Fact]
    public async Task Rules_are_added_in_the_page_and_fire_after_their_count()
    {
        var page = await App.SignedIn(confirmed: false);
        var response = await page.PostAsJsonAsync("/api/event-alerts/rules", new
        {
            @event = "signin.fail",
            times = 3,
            minutes = 10,
            severity = "critical",
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var id = await response.Id();
        var notYet = await page.PostAsJsonAsync("/api/event-alerts/rules", new { @event = "dev.admins" });
        Assert.Equal(HttpStatusCode.BadRequest, notYet.StatusCode);

        var badField = await page.PostAsJsonAsync("/api/event-alerts/rules", new
        {
            @event = "signin.fail",
            conditions = new[] { new { field = "group", op = "is", value = "Sales" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, badField.StatusCode);

        var alerts = App.Services.GetRequiredService<EventAlerts>();
        var fact = new AlertFact("signin.fail", "jsmith failed to sign in", "From 10.0.0.5.", "jsmith");
        Assert.Equal(0, await alerts.Handle(fact, CancellationToken.None));
        Assert.Equal(0, await alerts.Handle(fact, CancellationToken.None));
        Assert.Equal(1, await alerts.Handle(fact, CancellationToken.None)); // 3 times in 10 minutes

        var fired = Assert.Single(alerts.Fired());
        Assert.Equal((id, "critical", "new", "nobody"), (fired.Rule, fired.Severity, fired.State, fired.Sent));
        Assert.StartsWith("3 times in 10 minutes.", fired.Text, StringComparison.Ordinal);

        var ack = await page.PostAsJsonAsync("/api/event-alerts/ack", new { ids = (string[]?) null });
        Assert.Equal(1, (await ack.Json()).Number("acknowledged"));
        Assert.Equal("ack", alerts.Fired()[0].State);

        Assert.Equal(HttpStatusCode.OK, await page.PostAsync($"/api/event-alerts/rules/{id}/delete", null).Status());
        Assert.DoesNotContain(alerts.Rules(), x => x.Id == id);
        Assert.Equal(11, alerts.Rules().Count); // the alerts there to start with: AD security, the service account, and watched programs
        Assert.Contains(alerts.Rules(), x => x.Id == AlertPresets.ServiceAccount && x.Event == "rl.svc" && x.Severity == "critical");
        Assert.Contains(
            alerts.Rules(),
            x => x.Id == AlertPresets.Program && x.Event == Watching.Event && x.Severity == "critical" && x.To.Contains(Channels.Console));
    }

    [Fact]
    public async Task An_alert_goes_to_the_notifications_selected_for_it_and_to_those_that_get_its_severity()
    {
        var page = await App.SignedIn(confirmed: false);
        var chat = await page.AddChannel("Lab alerts", "discord", "https://discord.com/api/webhooks/1/abc");
        var phone = await page.AddChannel("On call", "ntfy", "https://ntfy.sh/lab-on-call");
        var made = await page.PostAsJsonAsync("/api/event-alerts/rules", new
        {
            @event = "signin.fail",
            times = 1,
            severity = "critical",
            to = new[] { chat, "gone" },
        });
        var id = await made.Id();
        var alerts = App.Services.GetRequiredService<EventAlerts>();
        Assert.Equal([chat], alerts.Rule(id)!.To); // only notifications that are there

        var fact = new AlertFact("signin.fail", "jsmith failed to sign in", "From 10.0.0.5.", "jsmith");
        Assert.Equal(1, await alerts.Handle(fact, CancellationToken.None));
        Assert.Equal(["discord"], App.Hooks.Sent.Select(s => s.Kind));

        // On call gets every Critical alert, whatever else it is sent to. A Warning one does not reach it.
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await page.PostAsJsonAsync($"/api/channels/{phone}/level", new { level = "loud" }).Status());

        await page.PostAsJsonAsync($"/api/channels/{phone}/level", new { level = "critical" }).Ok();
        App.Hooks.Sent.Clear();
        Assert.Equal(1, await alerts.Handle(fact with { Subject = "okim" }, CancellationToken.None));
        Assert.Equal(["discord", "ntfy"], App.Hooks.Sent.Select(s => s.Kind).Order());

        await page.PostAsJsonAsync($"/api/event-alerts/rules/{id}", new { severity = "warning" }).Ok();
        App.Hooks.Sent.Clear();
        Assert.Equal(1, await alerts.Handle(fact with { Subject = "lchen" }, CancellationToken.None));
        Assert.Equal(["discord"], App.Hooks.Sent.Select(s => s.Kind));

        // A notification that is deleted comes off the alerts it was selected for.
        await page.PostAsJsonAsync($"/api/channels/{chat}/delete", new { }).Ok();
        Assert.Empty(alerts.Rule(id)!.To);
    }

    [Fact]
    public void An_alert_from_before_keeps_sending_where_its_alert_types_sent()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rabbidlab-alerts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, "alerts.json"),
            """
            { "seeded": true, "typed": true, "startType": "t1", "types": [ { "id": "t1", "name": "Default", "after": 5, "to": ["a"] },
            { "id": "t2", "name": "Critical", "after": 0, "to": ["a", "b"] } ], "rules": {} }
            """);
        File.WriteAllText(
            Path.Combine(folder, "channels.json"),
            """
            { "mailMoved": true, "channels": [ { "id": "a", "kind": "discord", "name": "Lab alerts" },
            { "id": "b", "kind": "ntfy", "name": "On call" } ] }
            """);
        File.WriteAllText(Path.Combine(folder, "alert-rules.json"), """
            { "seeded": true, "serviceAccount": true, "rules": [
              { "id": "one", "event": "signin.fail", "severity": "warning", "types": ["t1", "gone"], "on": true },
              { "id": "two", "event": "signin.lock", "severity": "critical", "types": ["t1", "t2"], "on": true } ] }
            """);
        using (var other = new TestApp(folder))
        {
            var rules = other.Services.GetRequiredService<EventAlerts>().Rules();
            Assert.Equal(["a"], rules.Single(r => r.Id == "one").To);
            Assert.Equal(["a", "b"], rules.Single(r => r.Id == "two").To);
            Assert.All(rules, r => Assert.Null(r.Types));
            Assert.DoesNotContain("\"types\"", File.ReadAllText(Path.Combine(folder, "alert-rules.json")), StringComparison.Ordinal);
        }

        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // Left for the temp folder's own cleanup.
        }
    }

    [Fact]
    public async Task The_ad_security_alerts_are_there_to_start_with_and_change_like_any_other()
    {
        var alerts = App.Services.GetRequiredService<EventAlerts>();
        var admins = Assert.Single(alerts.Rules(), r => r.Id == "p-admins");
        Assert.Equal(("Added to a privileged group", "critical", "builtin"), (admins.Name, admins.Severity, admins.From));

        var added = new AlertFact(
            "ad.group.add",
            "Owen Park was added to Domain Admins",
            "By Priya Nair.",
            SubjectName: "Owen Park",
            Group: "Domain Admins",
            What: "group",
            By: "Priya Nair",
            At: DateTime.UtcNow);
        Assert.Equal(1, await alerts.Handle(added, CancellationToken.None));
        Assert.Equal(0, await alerts.Handle(added with { Group = "VPN users" }, CancellationToken.None));

        // Our own condition on a starting alert: not when Priya Nair makes the change.
        var (saved, problem) = alerts.Save(
            "p-admins",
            new EventRuleForm(Conditions: [.. admins.Conditions, new RuleCondition { Field = "by", Op = "isnot", Value = "Priya Nair" }]),
            "admin",
            [],
            []);
        Assert.Null(problem);
        Assert.Equal(2, saved!.Conditions.Count);
        Assert.Equal(0, await alerts.Handle(added, CancellationToken.None));
        Assert.Equal(1, await alerts.Handle(added with { By = "Tom Becker" }, CancellationToken.None));

        // Anything older than 15 minutes (as a first Security log read returns) feeds learning but never alerts.
        Assert.Equal(0, await alerts.Handle(added with { By = "Tom Becker", At = DateTime.UtcNow.AddHours(-3) }, CancellationToken.None));
    }

    [Fact]
    public async Task Password_spraying_counts_different_accounts_from_one_address()
    {
        var alerts = App.Services.GetRequiredService<EventAlerts>();
        alerts.Save("p-spray", new EventRuleForm(Times: 3), "admin", [], []);
        AlertFact Fail(string user, string ip) => new(
            "ad.signin.fail",
            $"{user} failed to sign in",
            "Wrong password.",
            user,
            Address: ip,
            Reason: "Wrong password",
            At: DateTime.UtcNow);
        foreach (var fact in new[]
        {
            Fail("amy", "10.0.0.9"),
            Fail("amy", "10.0.0.9"),
            Fail("ben", "10.0.0.9"),
            Fail("cal", "10.0.0.7"),
            Fail("dee", "10.0.0.9"),
        })
        {
            await alerts.Handle(fact, CancellationToken.None);
        }

        var spray = Assert.Single(alerts.Fired(), x => x.Rule == "p-spray");
        Assert.StartsWith("3 different accounts in 10 minutes.", spray.Text, StringComparison.Ordinal);
        Assert.Equal("dee", spray.Subject);
    }

    [Fact]
    public void Conditions_compare_text_lists_and_hours()
    {
        var fact = new AlertFact(
            "ad.signin.fail",
            "t",
            "x",
            "svc-backup",
            Address: "10.0.0.5",
            Computer: "FS01",
            At: new DateTime(2026, 11, 22, 3, 0, 0, DateTimeKind.Utc));
        Assert.True(RuleMatch.Test(new() { Field = "account", Op = "starts", Value = "svc-" }, fact));
        Assert.False(RuleMatch.Test(new() { Field = "account", Op = "noneof", Value = "jsmith, svc-backup" }, fact));
        Assert.True(RuleMatch.Test(new() { Field = "computer", Op = "oneof", Value = "fs01, DC01" }, fact));

        var hour = int.Parse(RuleMatch.Value("hour", fact)!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(RuleMatch.Test(new() { Field = "hour", Op = "between", Value = $"{hour}-{(hour + 1) % 24}" }, fact));
        Assert.False(RuleMatch.Test(new() { Field = "hour", Op = "between", Value = $"{(hour + 1) % 24}-{(hour + 2) % 24}" }, fact));
        Assert.Equal((22, 6), RuleMatch.Hours("22-6"));
        Assert.Null(RuleMatch.Hours("late"));
    }

    [Fact]
    public void Domain_sign_ins_come_from_the_security_log_and_teach_what_is_usual()
    {
        SecurityEvent Ev(int id, string user, string status, string ip, DateTime at) => new(
            id,
            1,
            at,
            "DC01",
            new Dictionary<string, string> { ["TargetUserName"] = user, ["Status"] = status, ["IpAddress"] = $"::ffff:{ip}" });
        var now = DateTime.UtcNow;
        var facts = SignInFacts.From(
            [
                Ev(4771, "jsmith", "0x18", "10.0.0.5", now),
                Ev(4768, "jsmith", "0x12", "10.0.0.5", now),
                Ev(4768, "GS-LT$", "0x0", "10.0.0.8", now),
                Ev(4768, "jsmith", "0x0", "10.0.0.5", now),
                Ticket("jsmith", "JS-LT$", "10.0.0.5", now),
                Ticket("JS-LT$", "DC01$", "10.0.0.5", now),
                new(4740, 2, now, "DC01", new Dictionary<string, string>
                {
                    ["TargetUserName"] = "jsmith",
                    ["CallerComputerName"] = "JS-LT",
                }),
            ],
            ip => ip == "10.0.0.5" ? "JS-LT" : null);
        Assert.Equal(["ad.signin.fail", "ad.signin.disabled", "ad.signin", "ad.lockout"], facts.Select(f => f.Event));
        Assert.Equal(("Wrong password", "JS-LT", "10.0.0.5"), (facts[0].Reason, facts[0].Computer, facts[0].Address));

        var learning = App.Services.GetRequiredService<SignInLearning>();
        var start = now.AddDays(-20);
        for (var day = 0; day < 20; day++)
        {
            Assert.Null(learning.See("jsmith", "JS-LT", start.AddDays(day).Date.AddHours(14)));
        }

        Assert.Null(learning.See("jsmith", "JS-LT", now.Date.AddHours(14)));
        Assert.Equal("new", learning.See("jsmith", "FS01", now.Date.AddHours(14)));
        Assert.Contains("hours", learning.See("jsmith", "JS-LT", now.Date.AddHours(14).AddHours(12)) ?? "");
        Assert.Null(learning.See("newbie", "PC9", now)); // not learned yet: nothing is unusual
    }

    // A service ticket (4769) as a DC logs it: who it was given to, for which service, at which address.
    private static SecurityEvent Ticket(string user, string service, string ip, DateTime at, string dc = "DC02") => new(
        4769,
        2,
        at,
        dc,
        new Dictionary<string, string>
        {
            ["TargetUserName"] = $"{user}@CONTOSO.COM",
            ["ServiceName"] = service,
            ["Status"] = "0x0",
            ["IpAddress"] = $"::ffff:{ip}",
        });

    [Fact]
    public void A_ticket_Windows_asks_for_by_itself_is_not_a_sign_in()
    {
        SecurityEvent First(string user, string ip, DateTime at) => new(4768, 1, at, "DC02", new Dictionary<string, string>
        {
            ["TargetUserName"] = user,
            ["Status"] = "0x0",
            ["IpAddress"] = $"::ffff:{ip}",
        });
        var at = new DateTime(2026, 11, 27, 14, 34, 45, DateTimeKind.Utc);
        const string pc = "192.0.2.186";

        // Real events from a DC: a sign-in at 9:34 (three TGTs and a service ticket for the PC itself), and at 10:51 a TGT Windows requested itself, with tickets only for the DCs.
        var facts = SignInFacts.From(
            [
                First("mcole", pc, at),
                First("mcole", pc, at),
                First("mcole", pc, at.AddSeconds(1)),
                Ticket("mcole", "MAYA-PC$", pc, at.AddSeconds(1)),
                Ticket("mcole", "DC02$", pc, at.AddSeconds(2)),
                Ticket("MAYA-PC$", "DC02$", pc, at.AddSeconds(3)),
                First("mcole", pc, at.AddMinutes(77)),
                Ticket("mcole", "DC01$", pc, at.AddMinutes(77), "DC01"),
                Ticket("mcole", "DC02$", pc, at.AddMinutes(77)),
                Ticket("mcole", "krbtgt", pc, at.AddMinutes(77)),
            ],
            _ => null);
        var one = Assert.Single(facts);
        Assert.Equal(
            ("ad.signin", "mcole signed in from MAYA-PC", "MAYA-PC", pc, (DateTime?) at),
            (one.Event, one.Title, one.Computer, one.Address, one.At));

        // A service ticket for a file server is not one for the computer being signed in on, whether the address is known from the computer's own tickets or has to be resolved by name.
        Assert.Empty(
            SignInFacts.From([First("mcole", pc, at), Ticket("mcole", "FS01$", pc, at), Ticket("MAYA-PC$", "DC02$", pc, at)], _ => null));
        Assert.Empty(SignInFacts.From(
            [First("mcole", pc, at), Ticket("mcole", "FS01$", pc, at)],
            _ => null,
            (name, ip) => name == "MAYA-PC" && ip == pc));
        Assert.Single(SignInFacts.From(
            [First("mcole", pc, at), Ticket("mcole", "MAYA-PC$", pc, at)],
            _ => null,
            (name, ip) => name == "MAYA-PC" && ip == pc));

        // With nothing to say which computer the address is, it is not told as a sign-in.
        Assert.Empty(SignInFacts.From([First("mcole", pc, at), Ticket("mcole", "MAYA-PC$", pc, at)], _ => null));

        // Another sign-in a while later is another.
        Assert.Equal(
            2,
            SignInFacts.From(
                [
                    First("mcole", pc, at),
                    Ticket("mcole", "MAYA-PC$", pc, at),
                    First("mcole", pc, at.AddMinutes(30)),
                    Ticket("mcole", "MAYA-PC$", pc, at.AddMinutes(30)),
                    Ticket("MAYA-PC$", "DC02$", pc, at),
                ],
                _ => null).Count);
    }

    [Fact]
    public async Task Alert_me_is_about_one_user_and_a_workflow_waits_for_approval()
    {
        var page = await App.SignedIn(confirmed: false);
        var alerts = App.Services.GetRequiredService<EventAlerts>();
        var flows = App.Services.GetRequiredService<PersonJobs>();
        var job = flows.SaveJob(new PersonJobForm(null, "Close account", null, [], [new PersonStep { Kind = "disable" }]), "admin").Job!;
        var flow = flows.SaveFlow(
            new PersonFlowForm(null, "Close account", null, true, PersonJobs.Hand, [new PersonFlowJob { Job = job.Id }]),
            "admin").Flow!;
        var response = await page.PostAsJsonAsync("/api/event-alerts/rules", new
        {
            @event = "signin.lock",
            about = "gsutton",
            aboutName = "Greg Sutton",
            from = "user",
            workflow = flow.Id,
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await alerts.Handle(new("signin.lock", "lortiz is locked out", "x", "lortiz"), CancellationToken.None));
        Assert.Equal(1, await alerts.Handle(new("signin.lock", "gsutton is locked out", "x", "gsutton"), CancellationToken.None));

        var fired = Assert.Single(alerts.Fired());
        Assert.Equal("waiting", fired.Approval);

        var approve = await page.PostAsJsonAsync($"/api/event-alerts/fired/{fired.Id}/approval", new { state = "approved", run = "run1" });
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.Equal(("approved", "run1", "ack"), (alerts.Fired()[0].Approval, alerts.Fired()[0].Run, alerts.Fired()[0].State));
    }

    [Fact]
    public async Task A_computer_that_stops_checking_in_alerts_once_and_not_after_a_restart()
    {
        var alerts = App.Services.GetRequiredService<EventAlerts>();
        var (rule, _) = alerts.Save(null, new EventRuleForm(Event: "dev.offline", After: 15, From: "list"), "admin", [], []);
        Assert.NotNull(rule);

        var quiet = new RabbidLab.Server.Client
        {
            Id = "c1",
            Computer = "FS01",
            Os = "Windows Server 2022",
            Approved = DateTime.UtcNow.AddDays(-9),
            LastSeen = DateTime.UtcNow.AddHours(-2),
        };
        await alerts.Poll([quiet], _ => null, CancellationToken.None); // already so when the server started: noted, not alerted
        Assert.Empty(alerts.Fired());

        var later = new RabbidLab.Server.Client
        {
            Id = "c2",
            Computer = "PRINT01",
            Approved = DateTime.UtcNow.AddDays(-9),
            LastSeen = DateTime.UtcNow,
        };
        await alerts.Poll([quiet, later], _ => null, CancellationToken.None);
        later.LastSeen = DateTime.UtcNow.AddMinutes(-20);
        await alerts.Poll([quiet, later], _ => null, CancellationToken.None);
        await alerts.Poll([quiet, later], _ => null, CancellationToken.None);
        Assert.Equal("PRINT01 stopped checking in", Assert.Single(alerts.Fired()).Title);
    }

}
