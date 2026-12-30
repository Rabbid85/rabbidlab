using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class SyncTests
{
    private const string BaseDn = "DC=contoso,DC=com";
    private static readonly DateTime Since = new(2026, 11, 21, 14, 0, 0, DateTimeKind.Utc);

    private static string Attr(string name, int version, string at, string dc) =>
        $"<DS_REPL_ATTR_META_DATA><pszAttributeName>{name}</pszAttributeName>"
        + $"<dwVersion>{version}</dwVersion>"
        + $"<ftimeLastOriginatingChange>{at}</ftimeLastOriginatingChange>"
        + "<uuidLastOriginatingDsaInvocationID>x</uuidLastOriginatingDsaInvocationID>"
        + $"<pszLastOriginatingDsaDN>{Settings(dc)}</pszLastOriginatingDsaDN></DS_REPL_ATTR_META_DATA>";

    private static string Settings(string dc) =>
        $"CN=NTDS Settings,CN={dc},CN=Servers,CN=Lab-Site,CN=Sites,CN=Configuration,{BaseDn}";

    private static string Member(string who, int version, string at, bool gone = false) =>
        $"<DS_REPL_VALUE_META_DATA><pszAttributeName>member</pszAttributeName><pszObjectDn>CN={who},OU=Staff,{BaseDn}</pszObjectDn>"
        + "<cbData>0</cbData>"
        + $"<ftimeDeleted>{(gone ? at : "1601-01-01T00:00:00Z")}</ftimeDeleted><dwVersion>{version}</dwVersion>"
        + $"<ftimeLastOriginatingChange>{at}</ftimeLastOriginatingChange>"
        + $"<pszLastOriginatingDsaDN>{Settings("DC01")}</pszLastOriginatingDsaDN></DS_REPL_VALUE_META_DATA>";

    private static LdapRow Row(
        string kind,
        string[] attrs,
        string[]? values = null,
        string created = "20260101000000.0Z",
        Dictionary<string, string>? more = null)
    {
        string[] classes = kind switch
        {
            "user" => ["top", "person", "organizationalPerson", "user"],
            "computer" => ["top", "user", "computer"],
            _ => ["top", "group"],
        };
        var row = new Dictionary<string, object[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = classes,
            ["cn"] = ["Alex Moreno"],
            ["displayName"] = ["Alex Moreno"],
            ["sAMAccountName"] = ["amoreno"],
            ["whenCreated"] = [created],
            ["msDS-ReplAttributeMetaData"] = attrs,
            ["msDS-ReplValueMetaData"] = values ?? [],
        };
        foreach (var (name, value) in more ?? [])
        {
            row[name] = [value];
        }

        return new LdapRow($"CN=Alex Moreno,OU=Staff,{BaseDn}", row);
    }

    // what changed on the only domain controller there is
    private static SyncChange? ChangeIn(LdapRow row, string dc) =>
        SyncCompare.Compare("id", new Dictionary<string, SyncSeen?> { [dc] = SyncCompare.Seen(row) }, [dc], Since, BaseDn);

    private static SyncChange Change(LdapRow row, string dc) => ChangeIn(row, dc)!;

    [Fact]
    public void Metadata_is_read_with_where_it_was_made()
    {
        var attribute = SyncCompare.Attribute(Attr("title", 3, "2026-11-21T14:31:00Z", "DC02"));
        Assert.Equal(("title", 3), (attribute.Name, attribute.Version));
        Assert.Equal(new DateTime(2026, 11, 21, 14, 31, 0, DateTimeKind.Utc), attribute.At);
        Assert.Equal("DC02", SyncCompare.Server(attribute.Dsa));
        Assert.True(SyncCompare.Value(Member("Kiran Patel", 2, "2026-11-21T14:38:00Z", gone: true)).Deleted);
        Assert.False(SyncCompare.Value(Member("Kiran Patel", 1, "2026-11-21T14:38:00Z")).Deleted);
    }

    [Fact]
    public void A_dc_with_an_older_version_is_missing_the_change()
    {
        var newer = SyncCompare.Seen(Row(
            "user",
            [Attr("title", 3, "2026-11-21T14:31:00Z", "DC02"), Attr("lastLogonTimestamp", 9, "2026-11-21T14:40:00Z", "DC01")],
            more: new() { ["title"] = "Senior analyst" }));
        var older = SyncCompare.Seen(Row("user", [Attr("title", 2, "2026-10-01T10:00:00Z", "DC01")]));
        var byDc = new Dictionary<string, SyncSeen?>(StringComparer.OrdinalIgnoreCase)
        {
            ["DC01"] = older,
            ["DC02"] = newer,
            ["DC03"] = null,
        };
        var change = SyncCompare.Compare("id", byDc, ["DC01", "DC02", "DC03", "DC04"], Since, BaseDn)!;
        Assert.Equal("DC02", change.On);
        Assert.Equal("Title", change.What);
        Assert.Equal(["Title: Senior analyst"], change.Details);
        Assert.Equal(SyncCompare.Pending, change.Places["DC01"]);
        Assert.Equal(SyncCompare.Origin, change.Places["DC02"]);

        // DC03 does not have the object yet, and DC04 could not be read
        Assert.Equal(SyncCompare.Pending, change.Places["DC03"]);
        Assert.Equal(SyncCompare.Unknown, change.Places["DC04"]);
    }

    [Fact]
    public void Sign_ins_and_a_computers_own_password_are_not_changes()
    {
        string[] newPassword = [
            Attr("pwdLastSet", 4, "2026-11-21T14:36:00Z", "DC01"),
            Attr("unicodePwd", 4, "2026-11-21T14:36:00Z", "DC01"),
        ];

        Assert.Null(ChangeIn(Row("user", [Attr("lastLogonTimestamp", 9, "2026-11-21T14:40:00Z", "DC01")]), "DC01"));
        Assert.Null(ChangeIn(Row("computer", newPassword), "DC01"));
        Assert.Equal("Password changed", Change(Row("user", newPassword), "DC01").What);
    }

    [Fact]
    public void A_new_user_is_said_with_where_it_is_and_what_it_has()
    {
        var made = Row(
            "user",
            [Attr("title", 1, "2026-11-21T14:38:00Z", "DC01")],
            created: "20261121143800.0Z",
            more: new() { ["title"] = "Payroll clerk" });

        var change = Change(made, "DC01");

        Assert.Equal("New user", change.What);
        Assert.Contains("Where: Staff", change.Details);
        Assert.Contains("Title: Payroll clerk", change.Details);
    }

    [Fact]
    public void Only_a_member_added_since_then_is_a_change()
    {
        var group = SyncCompare.Seen(Row("group", [],
        [
            Member("Kiran Patel", 1, "2026-11-21T14:38:00Z"),
            Member("Dana Lee", 1, "2026-01-01T00:00:00Z"),
        ]));
        var byDc = new Dictionary<string, SyncSeen?> { ["DC01"] = group, ["DC02"] = SyncCompare.Seen(Row("group", [])) };

        var change = SyncCompare.Compare("id", byDc, ["DC01", "DC02"], Since, BaseDn)!;

        Assert.Equal("Member added", change.What);
        Assert.Equal(["Added Kiran Patel"], change.Details);
        Assert.Equal(SyncCompare.Pending, change.Places["DC02"]);
    }

    [Fact]
    public void An_account_that_was_turned_off_says_Disabled()
    {
        var disabled = Row(
            "user",
            [Attr("userAccountControl", 5, "2026-11-21T14:12:00Z", "DC01")],
            more: new() { ["userAccountControl"] = "514" });

        Assert.Equal("Disabled", Change(disabled, "DC01").What);
    }

    [Fact]
    public void Two_changes_at_once_are_named_together()
    {
        var promoted = Row(
            "user",
            [Attr("title", 3, "2026-11-21T14:31:00Z", "DC02"), Attr("manager", 2, "2026-11-21T14:31:00Z", "DC02")],
            more: new() { ["title"] = "Senior analyst", ["manager"] = "CN=Dana Lee,OU=Staff,DC=contoso,DC=com" });

        var change = Change(promoted, "DC02");

        Assert.Equal("Title and manager", change.What);
        Assert.Contains("Manager: Dana Lee", change.Details);
    }

    [Fact]
    public void A_guid_goes_into_a_filter_byte_by_byte()
    {
        var bytes = Enumerable.Range(1, 16).Select(number => (byte) number).ToArray();
        var id = SyncCompare.Id(bytes);
        Assert.Equal(new Guid(bytes).ToString(), id);
        Assert.Equal(@"\01\02\03\04\05\06\07\08\09\0a\0b\0c\0d\0e\0f\10", SyncCompare.Filter(id));
    }

    [Fact]
    public void Entra_connects_server_comes_from_its_account()
    {
        Assert.Equal(
            "SYNC01",
            SyncEntra.Server(
                "Account created by Microsoft Azure Active Directory Connect with installation identifier 123 running on computer sync01 configured to synchronize to tenant contoso.onmicrosoft.com."));
        Assert.Null(SyncEntra.Server("Built-in account"));
    }

    [Fact]
    public void The_sync_to_entra_is_named_by_its_account()
    {
        var connect = SyncEntra.Connect(
            "Account created by Microsoft Azure Active Directory Connect with installation identifier 123 running on computer sync01 configured to synchronize to tenant contoso.onmicrosoft.com. This account must have directory replication permissions in the local Active Directory.");
        Assert.Equal(new SyncEntra.Found("connect", "SYNC01", "contoso.onmicrosoft.com"), connect);
        Assert.Null(SyncEntra.Connect("Built-in account"));
        Assert.Null(SyncEntra.Tenant("running on computer sync01"));

        // Entra Cloud Sync has no MSOL_ account, its agents run as a group managed service account
        Assert.True(SyncEntra.CloudSyncAccount("provAgentgMSA$"));
        Assert.True(SyncEntra.CloudSyncAccount("pGMSA_1a2b3c4d$"));
        Assert.False(SyncEntra.CloudSyncAccount("svc-backup$"));
        Assert.False(SyncEntra.CloudSyncAccount(null));
    }

    [Fact]
    public void Entra_connects_answer_is_read()
    {
        var ok = SyncEntra.Read(
            "noise\nRESULT {\"ok\":true,\"waited\":false,\"done\":true,\"next\":\"2026-11-21T15:30:00Z\","
                + "\"runs\":[{\"connector\":\"contoso.com\",\"sent\":5},{\"connector\":\"contoso.onmicrosoft.com - AAD\",\"sent\":3}]}");
        Assert.True(ok.Ok);
        Assert.Equal(3, ok.Sent);
        Assert.Equal(new DateTime(2026, 11, 21, 15, 30, 0, DateTimeKind.Utc), ok.Next);

        var missing = SyncEntra.Read(
            "RESULT {\"ok\":false,\"error\":\"The specified module 'ADSync' was not loaded because no valid module file was found.\"}");
        Assert.Equal("Entra Connect is not installed on that server.", missing.Error);
        Assert.False(SyncEntra.Read("nothing useful").Ok);
        Assert.Contains("Start-ADSyncSyncCycle -PolicyType Initial", SyncEntra.Script(full: true));
        Assert.Contains("Start-ADSyncSyncCycle -PolicyType Delta", SyncEntra.Script(full: false));
    }

    private sealed class Coded(int code) : Exception("RPC")
    {
        public int ErrorCode => code;
    }

    [Fact]
    public void Replication_errors_say_what_to_do()
    {
        Assert.Equal("RPC server unavailable", SyncWhy.Explain(new Coded(1722)).Said);
        Assert.Contains("Replication Synchronization", SyncWhy.Explain(new Coded(8453)).Advice);
        Assert.Equal("DC-BRANCH", SyncWhy.Short("dc-branch.contoso.com"));
        Assert.Equal("Schema", SyncWhy.Part("CN=Schema,CN=Configuration,DC=contoso,DC=com"));
        Assert.Equal("Domain", SyncWhy.Part("DC=contoso,DC=com"));
    }
}
