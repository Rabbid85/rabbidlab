using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class AuditEventsTests : AuditTestsBase
{
    // as Event Viewer shows it
    private const string Sample = """
        <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
          <System>
            <Provider Name="Microsoft-Windows-Security-Auditing" Guid="{54849625-5478-4994-A5BA-3E3B0328C30D}" />
            <EventID>5136</EventID>
            <Version>0</Version>
            <Level>0</Level>
            <Task>14081</Task>
            <Opcode>0</Opcode>
            <Keywords>0x8020000000000000</Keywords>
            <TimeCreated SystemTime="2026-11-22T14:02:11.4567890Z" />
            <EventRecordID>1001</EventRecordID>
            <Correlation />
            <Execution ProcessID="696" ThreadID="1840" />
            <Channel>Security</Channel>
            <Computer>DC01.contoso.com</Computer>
            <Security />
          </System>
          <EventData>
            <Data Name="OpCorrelationID">{8F2C1A6E-0D3B-4F6A-9B1E-2C7D5E4A3B21}</Data>
            <Data Name="AppCorrelationID">-</Data>
            <Data Name="SubjectUserSid">S-1-5-21-1-2-3-1104</Data>
            <Data Name="SubjectUserName">pnair</Data>
            <Data Name="SubjectDomainName">CONTOSO</Data>
            <Data Name="SubjectLogonId">0x4a3f2</Data>
            <Data Name="DSName">contoso.com</Data>
            <Data Name="DSType">%%14676</Data>
            <Data Name="ObjectDN">CN=Greg Sutton,OU=Sales,OU=Staff,DC=contoso,DC=com</Data>
            <Data Name="ObjectGUID">{4B7C2F6A-1D2E-4C3B-9A8F-7E6D5C4B3A21}</Data>
            <Data Name="ObjectClass">user</Data>
            <Data Name="AttributeLDAPDisplayName">title</Data>
            <Data Name="AttributeSyntaxOID">2.5.5.12</Data>
            <Data Name="AttributeValue">Sales associate</Data>
            <Data Name="OperationType">%%14675</Data>
          </EventData>
        </Event>
        """;

    [Fact]
    public void A_5136_is_read_from_its_XML()
    {
        var parsed = SecurityEvent.Parse(Sample, "DC01");

        Assert.NotNull(parsed);
        Assert.Equal(5136, parsed.Id);
        Assert.Equal(1001, parsed.Record);
        Assert.Equal("2026-11-22T14:02:11.4567890Z", parsed.At.ToString("O"));
        Assert.Equal("pnair", parsed.Get("SubjectUserName"));
        Assert.Equal(Greg, parsed.Get("ObjectDN"));

        // a dash is nothing
        Assert.Null(parsed.Get("AppCorrelationID"));

        Assert.Null(SecurityEvent.Parse("<Event><System>", "DC01"));
        Assert.Null(
            SecurityEvent.Parse("<Event xmlns=\"http://schemas.microsoft.com/win/2004/08/events/event\"><System /></Event>", "DC01"));
    }

    [Fact]
    public void The_values_taken_away_and_added_in_one_operation_are_the_old_and_new_value()
    {
        var at = DateTime.UtcNow.AddMinutes(-20);
        var events = Parse(Sample.Replace("2026-11-22T14:02:11.4567890Z", $"{at:yyyy-MM-ddTHH:mm:ss.fffffffZ}"),
            Value(1002, at, "title", "Sales lead", isAdded: true),
            Value(1003, at, "department", "Sales", isAdded: false),
            Value(1004, at, "department", "Sales and marketing", isAdded: true),
            Value(1005, at, "telephoneNumber", "555-0199", isAdded: true),
            Value(1006, at.AddMinutes(1), "title", "Sales lead", isAdded: false, operation: "{11111111-2222-3333-4444-555555555555}"),
            Value(1007, at.AddMinutes(1), "title", "Sales manager", isAdded: true, operation: "{11111111-2222-3333-4444-555555555555}"));

        var entries = AuditEntries.From(events);

        Assert.Equal(4, entries.Count);

        var title = Assert.Single(entries, e => e.Attribute == "title" && e.Op == "8f2c1a6e-0d3b-4f6a-9b1e-2c7d5e4a3b21");
        Assert.Equal(["Sales associate"], title.Old);
        Assert.Equal(["Sales lead"], title.New);
        Assert.Equal("DC01", title.Dc);
        Assert.Equal(@"CONTOSO\pnair", title.Account);
        Assert.Equal(GregGuid, title.Guid);
        Assert.Equal("user", title.Kind);
        Assert.Equal("changed", title.What);

        var department = Assert.Single(entries, e => e.Attribute == "department");
        Assert.Equal(["Sales"], department.Old);
        Assert.Equal(["Sales and marketing"], department.New);
        Assert.Empty(Assert.Single(entries, e => e.Attribute == "telephoneNumber").Old);

        var later = Assert.Single(entries, e => e.Op == "11111111-2222-3333-4444-555555555555");
        Assert.Equal(["Sales lead"], later.Old);
        Assert.Equal(["Sales manager"], later.New);
        Assert.Equal(entries.Count, entries.Select(e => e.Id).Distinct().Count());

        var rows = AuditView.Rows(entries, [], [], "svc-rabbidlab");
        var shown = Assert.Single(rows, r => r.Attribute == "title" && r.Old![0] == "Sales associate");
        Assert.Equal("Job title", shown.Label);
        Assert.Equal("Greg Sutton", shown.Name);
        Assert.Equal("Staff / Sales", shown.Where);
        Assert.Equal("pnair", shown.By);
        Assert.Equal(5136, shown.Event);

        // newest first
        Assert.Equal(later.Id, rows[0].Id);
    }

    [Fact]
    public void Members_added_and_removed_in_one_operation_are_listed_apart()
    {
        var at = DateTime.UtcNow.AddMinutes(-5);
        string Member(long record, string who, bool isAdded) => Xml(5136, record, at,
            ("OpCorrelationID", Operation),
            ("SubjectUserName", "tbecker"),
            ("SubjectDomainName", "CONTOSO"),
            ("ObjectDN", "CN=VPN users,OU=Groups,DC=contoso,DC=com"),
            ("ObjectGUID", "{aaaaaaaa-1111-2222-3333-444444444444}"),
            ("ObjectClass", "group"),
            ("AttributeLDAPDisplayName", "member"),
            ("AttributeValue", $"CN={who},OU=Staff,DC=contoso,DC=com"),
            ("OperationType", isAdded ? Added : Removed));

        var entries = AuditEntries.From(Parse(Member(1, "Sam Holt", true), Member(2, "Nina Park", true), Member(3, "Old Kiosk", false)));
        var rows = AuditView.Rows(entries, [], [], null);

        var added = Assert.Single(rows, r => r.Label == "Member added");
        Assert.Equal(["Sam Holt", "Nina Park"], added.New);
        Assert.Empty(added.Old!);

        var removed = Assert.Single(rows, r => r.Label == "Member removed");
        Assert.Equal(["Old Kiosk"], removed.Old);
        Assert.Empty(removed.New!);
        Assert.All(rows, r => Assert.Equal("group", r.Kind));
        Assert.Single(rows.Select(r => r.Op).Distinct());
    }

    [Fact]
    public void Objects_created_moved_deleted_and_restored_are_one_change_each()
    {
        var at = DateTime.UtcNow.AddHours(-1);
        (string, string)[] Who(string operation, string kind = "user") =>
        [
            ("OpCorrelationID", operation),
            ("SubjectUserName", "lortiz"),
            ("SubjectDomainName", "CONTOSO"),
            ("ObjectClass", kind),
        ];
        var create = Xml(5137, 10, at,
        [
            .. Who("{00000000-0000-0000-0000-000000000001}", "computer"),
            ("ObjectDN", "CN=WS-FRONT-02,OU=Workstations,DC=contoso,DC=com"),
            ("ObjectGUID", "{00000000-0000-0000-0000-0000000000aa}"),
        ]);
        var delete = Xml(5141, 11, at,
        [
            .. Who("{00000000-0000-0000-0000-000000000002}"),
            ("ObjectDN", "CN=Old Kiosk,OU=Kiosks,DC=contoso,DC=com"),
            ("ObjectGUID", "{00000000-0000-0000-0000-0000000000bb}"),
            ("TreeDelete", "%%1843"),
        ]);
        var move = Xml(5139, 12, at,
        [
            .. Who("{00000000-0000-0000-0000-000000000003}"),
            ("OldObjectDN", "CN=Lena Ortiz,OU=Sales,OU=Staff,DC=contoso,DC=com"),
            ("NewObjectDN", "CN=Lena Ortiz,OU=IT,OU=Staff,DC=contoso,DC=com"),
            ("ObjectGUID", "{00000000-0000-0000-0000-0000000000cc}"),
        ]);
        var restore = Xml(5138, 13, at,
        [
            .. Who("{00000000-0000-0000-0000-000000000004}"),
            ("OldObjectDN", @"CN=Tom Becker\0ADEL:0000,CN=Deleted Objects,DC=contoso,DC=com"),
            ("NewObjectDN", "CN=Tom Becker,OU=IT,OU=Staff,DC=contoso,DC=com"),
            ("ObjectGUID", "{00000000-0000-0000-0000-0000000000dd}"),
        ]);

        // the move into Deleted Objects is part of the delete, and a GPO is not in the audit
        var binned = Xml(5139, 14, at,
        [
            .. Who("{00000000-0000-0000-0000-000000000002}"),
            ("OldObjectDN", "CN=Old Kiosk,OU=Kiosks,DC=contoso,DC=com"),
            ("NewObjectDN", @"CN=Old Kiosk\0ADEL:bb,CN=Deleted Objects,DC=contoso,DC=com"),
            ("ObjectGUID", "{00000000-0000-0000-0000-0000000000bb}"),
        ]);
        var policy = Xml(5136, 15, at,
        [
            .. Who("{00000000-0000-0000-0000-000000000005}", "groupPolicyContainer"),
            ("ObjectDN", "CN={31B2F340-016D-11D2-945F-00C04FB984F9},CN=Policies,CN=System,DC=contoso,DC=com"),
            ("AttributeLDAPDisplayName", "versionNumber"),
            ("AttributeValue", "7"),
            ("OperationType", "%%14674"),
        ]);

        var rows = AuditView.Rows(AuditEntries.From(Parse(create, delete, move, restore, binned, policy)), [], [], null);

        Assert.Equal(4, rows.Count);

        var made = Assert.Single(rows, r => r.What == "made");
        Assert.Equal(("Object", "computer", "WS-FRONT-02"), (made.Label, made.Kind, made.Name));
        Assert.Equal(["Created in Workstations"], made.New);
        Assert.Equal(5137, made.Event);

        var gone = Assert.Single(rows, r => r.What == "deleted");
        Assert.Equal(["In Kiosks"], gone.Old);
        Assert.Equal(["Deleted"], gone.New);

        var lena = Assert.Single(rows, r => r.What == "moved");
        Assert.Equal("Location", lena.Label);
        Assert.Equal(["Staff / Sales"], lena.Old);
        Assert.Equal(["Staff / IT"], lena.New);
        Assert.Equal("CN=Lena Ortiz,OU=IT,OU=Staff,DC=contoso,DC=com", lena.Dn);

        var back = Assert.Single(rows, r => r.What == "restored");
        Assert.Equal(["Restored to Staff / IT"], back.New);
        Assert.Equal("Tom Becker", back.Name);
    }

    [Fact]
    public void The_value_of_a_secret_is_never_kept()
    {
        var at = DateTime.UtcNow.AddMinutes(-5);
        var entry = Assert.Single(AuditEntries.From(Parse(Value(1, at, "ms-Mcs-AdmPwd", "Hunter2!", isAdded: true))));

        Assert.Equal(["(hidden)"], entry.New);
        Assert.DoesNotContain("Hunter2!", JsonSerializer.Serialize(entry));
    }

    [Fact]
    public void Values_are_shown_in_words()
    {
        Assert.Equal("Disabled", AuditWords.Show("userAccountControl", "514"));
        Assert.Equal("Enabled, password never expires", AuditWords.Show("userAccountControl", "66048"));
        Assert.Equal("Security, Global", AuditWords.Show("groupType", "-2147483646"));
        Assert.Equal("Distribution, Universal", AuditWords.Show("groupType", "8"));
        Assert.Equal("Must change password at next sign-in", AuditWords.Show("pwdLastSet", "0"));
        Assert.Equal("Never", AuditWords.Show("accountExpires", "9223372036854775807"));
        Assert.Equal(
            "2026-11-17 14:03 UTC",
            AuditWords.Show("pwdLastSet", new DateTime(2026, 11, 17, 14, 3, 0, DateTimeKind.Utc).ToFileTimeUtc().ToString()));
        Assert.Equal("Lena Ortiz", AuditWords.Show("manager", "CN=Lena Ortiz,OU=IT,OU=Staff,DC=contoso,DC=com"));
        Assert.Equal("(hidden)", AuditWords.Show("unicodePwd", "secret"));
        Assert.Equal("Job title", AuditWords.Label("title", ["a"], ["b"]));
        Assert.Equal("Custom attribute 7", AuditWords.Label("extensionAttribute7", [], ["x"]));
        Assert.Equal("msDS-cloudExtensionAttribute1", AuditWords.Label("msDS-cloudExtensionAttribute1", [], ["x"]));
    }

    [Fact]
    public void Metadata_fills_in_what_no_event_recorded_and_leaves_out_what_one_did()
    {
        var at = DateTime.UtcNow.AddMinutes(-30);
        var events = AuditEntries.From(
            Parse(Value(1, at, "title", "Sales associate", isAdded: false), Value(2, at, "title", "Sales lead", isAdded: true)));
        var fromMetadata = new AdChange(Greg, "Greg Sutton", "user", "Staff / Sales", at, "changed",
        [
            new("title", at.AddSeconds(1), "DC01", ["Sales lead"]),
            new("telephoneNumber", at.AddHours(-2), "DC02", ["555-0142"]),
            new("logonHours", at.AddHours(-3), "DC02", null),
            new("member", at.AddHours(-4), "DC02", ["CN=Sam Holt,OU=Staff,DC=contoso,DC=com"], Removed: true),
        ], GregGuid);
        var made = new AdChange(
            "CN=Nina Park,OU=Finance,OU=Staff,DC=contoso,DC=com",
            "Nina Park",
            "user",
            "Staff / Finance",
            at.AddDays(-1),
            "made",
            [],
            null);

        var rows = AuditView.Rows(events, [fromMetadata, made], [], null);

        var title = Assert.Single(rows, r => r.Attribute == "title");
        Assert.Equal(5136, title.Event);
        Assert.Equal(["Sales associate"], title.Old);

        var phone = Assert.Single(rows, r => r.Attribute == "telephoneNumber");
        Assert.Null(phone.Event);
        Assert.Null(phone.Old);
        Assert.Equal(["555-0142"], phone.New);
        Assert.Equal(("DC02", "Phone"), (phone.Dc, phone.Label));
        Assert.Null(Assert.Single(rows, r => r.Attribute == "logonHours").New);

        var member = Assert.Single(rows, r => r.Attribute == "member");
        Assert.Equal(("Member removed", "Sam Holt"), (member.Label, member.Old![0]));

        var nina = Assert.Single(rows, r => r.Name == "Nina Park");
        Assert.Equal(["Created in Staff / Finance"], nina.New);
        Assert.Equal(rows.OrderByDescending(r => r.At).Select(r => r.Id), rows.Select(r => r.Id));
    }

    [Fact]
    public void A_change_the_service_account_made_says_who_made_it_in_Rabbid_Lab()
    {
        var at = DateTime.UtcNow.AddMinutes(-2);
        var entries = AuditEntries.From(Parse(
            ByService("svc-rabbidlab", 1, at, Greg, "userAccountControl", "512", isAdded: false),
            ByService("svc-rabbidlab", 2, at, Greg, "userAccountControl", "514", isAdded: true)));
        var ours = new List<ActivityEntry>
        {
            new(at.AddSeconds(2), "acole", "10.0.0.5", "users", "ad.enable", "Disabled Greg Sutton", "ok", null),
        };

        var row = Assert.Single(AuditView.Rows(entries, [], ours, "svc-rabbidlab"));
        var theirs = Assert.Single(AuditView.Rows(entries, [], ours, "someone-else"));

        Assert.Equal(("acole", true, @"CONTOSO\svc-rabbidlab"), (row.By, row.App, row.Account));
        Assert.Equal(("Account", "Enabled", "Disabled"), (row.Label, row.Old![0], row.New![0]));
        Assert.Equal(("svc-rabbidlab", false), (theirs.By, theirs.App));
    }

    [Fact]
    public void A_DC_whose_log_is_read_but_records_nothing_is_silent()
    {
        var read = DateTime.UtcNow.AddHours(-6);
        AuditDcState State(string state = AuditDcState.Read) => new()
        {
            State = state,
            FirstRead = read,
            LastRead = DateTime.UtcNow,
            Problem = state == "denied" ? "Access denied." : null,
        };
        AuditRow Row(string dc, DateTime at, int? recorded) => new()
        {
            Id = $"{dc}{at.Ticks}",
            At = at,
            Dn = Greg,
            Name = "Greg Sutton",
            Kind = "user",
            Where = "",
            Attribute = "title",
            Label = "Job title",
            New = ["x"],
            Dc = dc,
            Op = "op",
            What = "changed",
            Event = recorded,
        };
        var rows = new List<AuditRow>
        {
            Row("DC01", DateTime.UtcNow.AddHours(-1), 5136),

            // from before its log was first read
            Row("DC01", DateTime.UtcNow.AddDays(-3), null),

            // from after that, so the log should have had it
            Row("DC02", DateTime.UtcNow.AddHours(-1), null),
        };

        var dcs = AuditView.Dcs(
            [("DC01", State()), ("DC02", State()), ("DC03", State("denied")), ("DC04", new AuditDcState())],
            rows);

        Assert.Equal(["recording", "silent", "denied", "waiting"], dcs.Select(d => d.State));
        Assert.Equal("Access denied.", dcs[2].Problem);
    }
}
