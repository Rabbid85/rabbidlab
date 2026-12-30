using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class AuditLogTests : AuditTestsBase
{
    private static readonly CancellationToken None = CancellationToken.None;

    private static AuditStore StoreOn(DataFolder folder, FakeClock clock) => new(folder, clock, NullLogger<AuditStore>.Instance);

    private static List<string> IdsIn(AuditStore store) => [.. store.Since(DateTime.MinValue).Select(entry => entry.Id)];

    private static AuditCollector CollectorOf(
        FakeAuditDirectory directory,
        FakeSecurityLog logs,
        AuditStore store,
        DataFolder folder,
        FakeClock clock) => new(
            directory,
            logs,
            store,
            new SettingsStore(folder, new EphemeralDataProtectionProvider()),
            folder,
            clock,
            NullLogger<AuditCollector>.Instance);

    [Fact]
    public void Changes_are_kept_for_the_days_set_and_survive_a_restart()
    {
        var folder = Folder();
        var clock = new FakeClock();
        var store = StoreOn(folder, clock);
        AuditEntry Entry(string id, int daysAgo) => new(
            id,
            clock.GetUtcNow().UtcDateTime.AddDays(-daysAgo),
            "DC01",
            5136,
            "op" + id,
            "changed",
            Greg,
            GregGuid,
            "user",
            "title",
            ["a"],
            ["b"],
            @"CONTOSO\pnair");

        var added = store.Add([Entry("a", 400), Entry("b", 100), Entry("c", 40), Entry("d", 10)]);
        var again = store.Add([Entry("d", 10), Entry("e", 1)]);
        store.Prune(90, now: true);
        var after90 = IdsIn(store);
        store.Prune(30, now: true);
        var after30 = IdsIn(store);
        var reopened = IdsIn(StoreOn(folder, clock));
        File.AppendAllText(Path.Combine(folder.Path, "ad-audit.jsonl"), "\0\0\0\0\n{ not json\n");
        var mended = IdsIn(StoreOn(folder, clock));

        Assert.Equal(4, added);
        Assert.Equal(1, again);
        Assert.Equal(["c", "d", "e"], after90);
        Assert.Equal(["d", "e"], after30);
        Assert.Equal(["d", "e"], reopened);
        Assert.Equal(["d", "e"], mended);
        Assert.Equal(90, AuditCollector.ToKeepDays(45));
        Assert.Equal(365, AuditCollector.ToKeepDays(365));
    }

    [Fact]
    public void One_object_s_history_follows_it_through_a_move()
    {
        var store = StoreOn(Folder(), new FakeClock());
        var now = DateTime.UtcNow;
        AuditEntry Entry(string id, string dn, string? guid, int hoursAgo) =>
            new(id, now.AddHours(-hoursAgo), "DC01", 5136, id, "changed", dn, guid, "user", "title", [], ["x"], null);
        store.Add(
        [
            Entry("before", "CN=Greg Sutton,OU=Sales,DC=contoso,DC=com", GregGuid, 5),
            Entry("after", Greg, GregGuid, 1),
            Entry("other", "CN=Lena Ortiz,OU=IT,DC=contoso,DC=com", "11111111-1111-1111-1111-111111111111", 2),
            Entry("old", Greg, GregGuid, 24 * 200),
        ]);

        var byDn = store.Of(Greg, null, now.AddDays(-90)).Select(e => e.Id);
        var byGuid = store.Of("CN=Someone,DC=contoso,DC=com", GregGuid, now.AddDays(-90)).Select(e => e.Id);

        Assert.Equal(["before", "after"], byDn);
        Assert.Equal(["before", "after"], byGuid);
    }

    [Fact]
    public async Task The_collector_reads_each_DC_on_from_where_it_got_to_and_waits_longer_for_one_that_fails()
    {
        var folder = Folder();
        var clock = new FakeClock();
        var at = clock.GetUtcNow().UtcDateTime.AddMinutes(-10);
        var store = StoreOn(folder, clock);
        var directory = new FakeAuditDirectory
        {
            Login = new AuditLogin("contoso.com", "svc-rabbidlab", "pass",
            [
                new SyncDc("DC01", "dc01.contoso.com", "HQ", false),
                new SyncDc("DC02", "dc02.contoso.com", "HQ", false),
                new SyncDc("RODC1", "rodc1.contoso.com", "Branch", true),
            ]),
            Names = { ["pnair"] = "Priya Nair" },
        };
        var logs = new FakeSecurityLog();
        logs.Logs["dc01.contoso.com"] =
        [
            Value(1001, at, "title", "Sales associate", isAdded: false),
            Value(1002, at, "title", "Sales lead", isAdded: true),
            Xml(4624, 1003, at, ("TargetUserName", "pnair")),
        ];
        logs.Fails["dc02.contoso.com"] = new SecurityLogProblem(
            "denied", "Access denied. svc-rabbidlab cannot read the Security log on DC02.");
        var collector = CollectorOf(directory, logs, store, folder, clock);
        var heard = new List<SecurityEvent>();
        collector.Seen += heard.AddRange;

        await collector.Round(None);
        var first = logs.Asked.ToList();
        var states = collector.Dcs().ToDictionary(d => d.Name, d => d.State);
        logs.Logs["dc01.contoso.com"].Add(
            Value(1010, at.AddMinutes(5), "department", "Sales", isAdded: true, operation: "{22222222-2222-2222-2222-222222222222}"));
        clock.Advance(TimeSpan.FromMinutes(2));
        logs.Asked.Clear();
        await collector.Round(None);
        var second = logs.Asked.ToList();

        var entry = Assert.Single(store.Since(DateTime.MinValue), e => e.Attribute == "title");
        Assert.Equal(["Sales associate"], entry.Old);
        Assert.Equal(["Sales lead"], entry.New);
        Assert.Equal("Priya Nair", entry.ByName);
        Assert.Contains(store.Since(DateTime.MinValue), e => e.Attribute == "department");

        // never the read-only one, and the first time everything in the days kept
        Assert.Equal(["dc01.contoso.com", "dc02.contoso.com"], first.Select(a => a.Host));
        Assert.Contains("EventID=5136", first[0].Query);
        Assert.Contains("TimeCreated[@SystemTime>=", first[0].Query);

        // the sign-in in between is not a change in the directory
        Assert.Equal("read", states["DC01"].State);
        Assert.Equal(1002, states["DC01"].Last);
        Assert.Equal("denied", states["DC02"].State);
        Assert.NotNull(states["DC02"].NextTry);
        Assert.Equal(["dc01.contoso.com"], second.Select(a => a.Host));
        Assert.Contains("EventRecordID>1002", second[0].Query);
        Assert.Equal([1001L, 1002, 1010], heard.Select(e => e.Record));
    }

    [Fact]
    public async Task Every_DC_is_asked_for_the_tickets_round_a_first_ticket()
    {
        var folder = Folder();
        var clock = new FakeClock();
        var at = clock.GetUtcNow().UtcDateTime.AddMinutes(-5);
        var logs = new FakeSecurityLog();

        // the first ticket came from DC01, the one for the computer signed in to from DC02
        logs.Logs["dc01.contoso.com"] =
        [
            Xml(4768, 1, at, ("TargetUserName", "mcole"), ("Status", "0x0"), ("IpAddress", "::ffff:192.0.2.186")),
            Xml(4768, 2, at, ("TargetUserName", "MAYA-PC$"), ("Status", "0x0"), ("IpAddress", "::ffff:192.0.2.186")),
        ];
        logs.Logs["dc02.contoso.com"] =
        [
            Xml(4769, 7, at.AddSeconds(1),
                ("TargetUserName", "mcole@CONTOSO.COM"),
                ("ServiceName", "MAYA-PC$"),
                ("Status", "0x0"),
                ("IpAddress", "::ffff:192.0.2.186")),
            Xml(4769, 8, at.AddSeconds(2),
                ("TargetUserName", "MAYA-PC$@CONTOSO.COM"),
                ("ServiceName", "DC02$"),
                ("Status", "0x0"),
                ("IpAddress", "::ffff:192.0.2.186")),
        ];
        var directory = new FakeAuditDirectory
        {
            Login = new AuditLogin("contoso.com", "svc", "pass",
            [
                new SyncDc("DC01", "dc01.contoso.com", null, false),
                new SyncDc("DC02", "dc02.contoso.com", null, false),
            ]),
        };
        var collector = CollectorOf(directory, logs, StoreOn(folder, clock), folder, clock);
        var batches = new List<IReadOnlyList<SecurityEvent>>();
        collector.Seen += batches.Add;

        await collector.Round(None);

        // one question about the ticket of the user to each, none about the ticket of the computer
        var asked = logs.Asked.Where(a => a.Query.Contains("EventID=4769", StringComparison.Ordinal)).ToList();
        Assert.Equal(["dc01.contoso.com", "dc02.contoso.com"], asked.Select(a => a.Host));
        Assert.All(asked, a => Assert.Contains("Data[@Name='IpAddress']='::ffff:192.0.2.186'", a.Query));

        var fact = Assert.Single(batches.SelectMany(b => SignInFacts.From(b, _ => null)));
        Assert.Equal("mcole signed in from MAYA-PC", fact.Title);
        Assert.Null(SecurityQueries.Tickets("' or '1'='1", at, at));
    }

    [Fact]
    public async Task An_operation_still_being_written_waits_for_the_next_read()
    {
        var folder = Folder();
        var clock = new FakeClock();
        var now = clock.GetUtcNow().UtcDateTime;
        var store = StoreOn(folder, clock);
        var logs = new FakeSecurityLog();
        logs.Logs["dc01.contoso.com"] =
        [
            Value(1, now.AddMinutes(-1), "title", "Old", isAdded: false, operation: "{33333333-3333-3333-3333-333333333333}"),
            Value(2, now.AddMinutes(-1), "title", "New", isAdded: true, operation: "{33333333-3333-3333-3333-333333333333}"),

            // its added value is not written yet
            Value(3, now.AddSeconds(-1), "department", "Sales", isAdded: false),
        ];
        var directory = new FakeAuditDirectory
        {
            Login = new AuditLogin("contoso.com", "svc", "pass", [new SyncDc("DC01", "dc01.contoso.com", null, false)]),
        };
        var collector = CollectorOf(directory, logs, store, folder, clock);

        await collector.Round(None);
        var early = store.Since(DateTime.MinValue).Select(e => e.Attribute).ToList();
        logs.Logs["dc01.contoso.com"].Add(Value(4, now.AddSeconds(-1), "department", "Sales and marketing", isAdded: true));
        clock.Advance(TimeSpan.FromSeconds(30));
        await collector.Round(None);
        var department = Assert.Single(store.Since(DateTime.MinValue), e => e.Attribute == "department");

        Assert.Equal(["title"], early);
        Assert.Equal(["Sales"], department.Old);
        Assert.Equal(["Sales and marketing"], department.New);
    }

    [Fact]
    public async Task The_audit_and_History_show_events_with_metadata_for_the_rest()
    {
        var ad = new FakeLdap();
        using var app = new TestApp(Data) { Ldap = ad.Open };
        var tools = app.Services.GetRequiredService<DirectoryTools>();
        await tools.Connect(
            new SetupForm("contoso.com", "svc-existing", "right", Existing: true, null, null, "DC=contoso,DC=com"),
            "admin",
            None);
        var at = DateTime.UtcNow.AddMinutes(-1);
        var lab = "CN=Greg Sutton,OU=Lab,DC=contoso,DC=com";
        ad.Add(lab,
            ("objectClass", "user"),
            ("objectCategory", "person"),
            ("sAMAccountName", "gsutton"),
            ("displayName", "Greg Sutton"),
            ("objectGUID", Guid.Parse(GregGuid).ToByteArray()),
            ("whenChanged", at.ToString("yyyyMMddHHmmss'.0Z'")),
            ("title", "Sales lead"),
            ("telephoneNumber", "555-0142"),
            ("msDS-ReplAttributeMetaData", FakeLdap.Meta("title", at, "DC01")),
            ("msDS-ReplAttributeMetaData", FakeLdap.Meta("telephoneNumber", at.AddMinutes(-30), "DC02")),
            ("msDS-ReplAttributeMetaData", FakeLdap.Meta("lastLogonTimestamp", at, "DC01")));
        var store = app.Services.GetRequiredService<AuditStore>();
        var someoneElse = Value(
            4,
            at.AddHours(-2),
            "title",
            "x",
            isAdded: true,
            operation: "{55555555-5555-5555-5555-555555555555}",
            dn: "CN=Lena Ortiz,OU=IT,DC=contoso,DC=com");
        store.Add(AuditEntries.From(Parse(
            ByService("svc-existing", 1, at, lab, "title", "Sales associate", isAdded: false),
            ByService("svc-existing", 2, at, lab, "title", "Sales lead", isAdded: true),

            // before it moved to Lab
            Value(3, at.AddHours(-3), "department", "Sales", isAdded: true, operation: "{44444444-4444-4444-4444-444444444444}"),
            someoneElse.Replace(GregGuid, "66666666-6666-6666-6666-666666666666"))));
        app.Services.GetRequiredService<ActivityLog>().Record("admin", null, "users", "ad.edit", "Edited Greg Sutton", "ok");
        var admin = await app.SignedIn();

        var page = await admin.GetJson("/api/ad/audit");
        var history = await admin.GetJson($"/api/ad/history?dn={Uri.EscapeDataString(lab)}");
        var blank = await admin.GetAsync("/api/ad/history?dn=");

        var rows = page.Items("rows").Where(r => r.Text("dn") == lab).ToList();
        var title = Assert.Single(rows, r => r.Text("attribute") == "title");

        // made in Rabbid Lab by its service account
        Assert.Equal("admin", title.Text("by"));
        Assert.True(title.Is("app"));
        Assert.Equal("Sales associate", title.GetProperty("old")[0].GetString());
        Assert.Equal("Job title", title.Text("label"));

        var phone = Assert.Single(rows, r => r.Text("attribute") == "telephoneNumber");
        Assert.Equal(JsonValueKind.Null, phone.GetProperty("old").ValueKind);
        Assert.Equal("555-0142", phone.GetProperty("new")[0].GetString());
        Assert.Equal("DC02", phone.Text("dc"));
        Assert.DoesNotContain(rows, r => r.Text("attribute") == "lastLogonTimestamp");
        Assert.Equal(90, page.Number("keep"));
        Assert.True(page.Is("account"));

        var told = history.Items("rows").Select(r => (r.Text("attribute"), r.Text("name"))).ToList();
        Assert.Equal([("title", "Greg Sutton"), ("telephoneNumber", "Greg Sutton"), ("department", "Greg Sutton")], told);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
    }

    [Fact]
    public async Task Only_someone_who_sets_up_the_service_account_changes_how_long_changes_are_kept()
    {
        using var app = new TestApp(Data);
        var admin = await app.SignedIn();
        var viewer = await admin.AddPersonWith("viewer1", "ad.view");

        var kept = await admin.PostAsJsonAsync("/api/ad/audit/keep", new { days = 365 });
        var odd = await admin.PostAsJsonAsync("/api/ad/audit/keep", new { days = 45 });
        var refused = await viewer.PostAsJsonAsync("/api/ad/audit/keep", new { days = 30 });

        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(365, app.Services.GetRequiredService<SettingsStore>().Current.AuditDays);
        Assert.Equal(HttpStatusCode.BadRequest, odd.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Contains(
            app.Services.GetRequiredService<ActivityLog>().Recent(),
            e => e.Action == "ad.audit.keep" && e.Title.Contains("1 year"));
    }

    private DataFolder Folder() => DataFolder.Resolve(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DataPath"] = Path.Combine(Data, Guid.NewGuid().ToString("N")),
        }).Build());
}
