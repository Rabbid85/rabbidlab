using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>what the Active Directory pages read and show</summary>
public sealed class DirectoryListsTests : DirectoryToolsTestsBase
{
    [Fact]
    public async Task Overview_lists_who_is_locked_out_first_and_then_whose_password_runs_out_about_now()
    {
        await Connect();
        string At(double days) => DateTime.UtcNow.AddDays(days).ToFileTimeUtc().ToString();
        void Person(string sam, string ou, string flags, params (string, object)[] more) => ad.Add($"CN={sam},{ou}",
        [
            ("objectClass", "user"),
            ("objectCategory", "person"),
            ("sAMAccountName", sam),
            ("displayName", sam),
            ("userAccountControl", flags),
            .. more,
        ]);
        Person("klee", Lab, "512",
            ("lockoutTime", At(-0.1)),
            ("badPwdCount", "5"),
            ("pwdLastSet", At(-10)),
            ("msDS-UserPasswordExpiryTimeComputed", At(3)));
        Person("gnolan", Lab, "512", ("pwdLastSet", At(-91)), ("msDS-UserPasswordExpiryTimeComputed", At(-1)));
        Person("mcosta", Lab, "512", ("pwdLastSet", At(-88)), ("msDS-UserPasswordExpiryTimeComputed", At(2)));
        Person("later", Lab, "512", ("pwdLastSet", At(-10)), ("msDS-UserPasswordExpiryTimeComputed", At(80)));
        Person("disabled", Lab, "514", ("lockoutTime", At(-0.1)), ("pwdLastSet", At(-91)), ("msDS-UserPasswordExpiryTimeComputed", At(1)));
        Person("elsewhere", Other, "512", ("lockoutTime", At(-0.1)));

        var found = await tools.ToHelp(7, CancellationToken.None);

        Assert.Equal(["klee", "gnolan", "mcosta"], found.Select(a => a.Username));
        Assert.Equal([true, false, false], found.Select(a => a.Locked));
        Assert.Equal(5, found[0].Wrong);
    }

    [Fact]
    public async Task Computers_come_with_the_rest_of_their_account_SPNs_LAPS_and_Kerberos_encryption()
    {
        await Connect();
        byte[] sid = [1, 5, 0, 0, 0, 0, 0, 5, 21, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 0xE8, 3, 0, 0]; // S-1-5-21-1-2-3-1000
        ad.Add("CN=PC01,OU=Lab,DC=contoso,DC=com",
            ("objectClass", "computer"),
            ("objectCategory", "computer"),
            ("cn", "PC01"),
            ("sAMAccountName", "PC01$"),
            ("userAccountControl", "528384"),
            ("servicePrincipalName", "HOST/PC01"),
            ("servicePrincipalName", "HOST/pc01.contoso.com"),
            ("msDS-SupportedEncryptionTypes", "28"),
            ("msLAPS-PasswordExpirationTime", "134100000000000000"),
            ("objectSid", sid),
            ("managedBy", "CN=Jo Reyes,OU=Lab,DC=contoso,DC=com"));

        var (computers, _) = await tools.Computers(CancellationToken.None);

        var pc = Assert.Single(computers, c => c.Name == "PC01");
        Assert.Equal("PC01$", pc.Username);
        Assert.Equal(2, pc.Spns);
        Assert.Equal("AES256, AES128, RC4", pc.Encryption);
        Assert.True(pc.Delegation); // trusted for delegation (0x80000) on a workstation account (0x1000)
        Assert.NotNull(pc.LapsExpires);
        Assert.Equal("S-1-5-21-1-2-3-1000", pc.Sid);
        Assert.Equal("Jo Reyes", pc.ManagedBy);
    }

    [Fact]
    public async Task Printers_published_in_Active_Directory_are_listed_with_their_share_and_location()
    {
        await Connect();
        ad.Add("CN=PRINT01-COV01-PR-SHP-01,CN=PRINT01,OU=Lab,DC=contoso,DC=com",
            ("objectClass", "printQueue"),
            ("objectCategory", "printQueue"),
            ("printerName", "COV01-PR-SHP-01"),
            ("shortServerName", "PRINT01"),
            ("uNCName", @"\\print01.contoso.com\COV01-PR-SHP-01"),
            ("driverName", "HP Universal Printing PCL 6"),
            ("location", "Shipping"));

        var (printers, more) = await tools.Printers(CancellationToken.None);

        var printer = Assert.Single(printers);
        Assert.False(more);
        Assert.Equal("COV01-PR-SHP-01", printer.Name);
        Assert.Equal("PRINT01", printer.Server);
        Assert.Equal(@"\\print01.contoso.com\COV01-PR-SHP-01", printer.Share);
        Assert.Equal("Shipping", printer.Location);
    }

    [Fact]
    public async Task Domain_health_puts_every_check_in_an_area_with_what_it_found()
    {
        await Connect();

        // stores its password with reversible encryption
        ad.Add($"CN=Old App,{Lab}",
            ("objectClass", "user"),
            ("objectCategory", "person"),
            ("sAMAccountName", "oldapp"),
            ("displayName", "Old App"),
            ("userAccountControl", "640"));
        var checks = await tools.DomainSettings(CancellationToken.None);
        Assert.All(checks, c => Assert.False(string.IsNullOrEmpty(c.Area), c.Key));

        var reversible = Assert.Single(checks, c => c.Key == "revaccounts");
        Assert.Equal("Passwords and lockout", reversible.Area);
        Assert.Contains("oldapp", Assert.Single(reversible.Found!).ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("reversible-off", reversible.Act);
        Assert.Contains(checks, c => c.Key == "adcs" && c.Now == "Not installed");
        Assert.Contains(checks, c => c.Key == "backup" && c.Now == "Never" && c.Tone == "bad");
        Assert.Equal("Passwords and lockout", checks[0].Area); // area by area
    }

    [Fact]
    public async Task History_reads_one_object_s_changes_with_their_DC_and_value_now_inside_the_role_s_scope()
    {
        await Connect("DC=contoso,DC=com");
        var none = CancellationToken.None;
        var people = $"OU=People,{Lab}";
        var at = DateTime.UtcNow.AddHours(-1);
        Hire("nhire", "New Hire", people,
            ("title", "Analyst"),
            ("whenCreated", "20200101000000.0Z"),
            ("objectGUID", Guid.Parse("4b7c2f6a-1d2e-4c3b-9a8f-7e6d5c4b3a21").ToByteArray()),
            ("msDS-ReplAttributeMetaData", FakeLdap.Meta("title", at, "DC02")),
            ("msDS-ReplAttributeMetaData", FakeLdap.Meta("unicodePwd", at.AddMinutes(-5), "DC01")),
            ("msDS-ReplAttributeMetaData", FakeLdap.Meta("lastLogonTimestamp", at, "DC01")),
            ("msDS-ReplAttributeMetaData", FakeLdap.Meta("logonHours", at, "DC01")));
        var admin = await App.SignedIn();
        var hr = await InRole(admin, "HR", "hr1", ["ad.view"], people);
        var it = await InRole(admin, "IT", "it1", ["ad.view"], Other);

        As(hr, Permissions.AdView);
        var seen = await tools.ChangesOf($"CN=New Hire,{people}", 90, none);
        As(it, Permissions.AdView);
        var outside = await Refused(() => tools.ChangesOf($"CN=New Hire,{people}", 90, none));
        Caller.Set(null);

        Assert.NotNull(seen);
        Assert.Equal(("changed", "4b7c2f6a-1d2e-4c3b-9a8f-7e6d5c4b3a21"), (seen.What, seen.Guid));

        var title = Assert.Single(seen.Attributes, a => a.Name == "title");
        Assert.Equal(("DC02", "Analyst"), (title.Dc, title.Now![0]));
        Assert.Contains(seen.Attributes, a => a.Name == "pwdLastSet" && a.Dc == "DC01"); // a password change, as when it was last set
        Assert.Null(Assert.Single(seen.Attributes, a => a.Name == "logonHours").Now); // not read
        Assert.DoesNotContain(seen.Attributes, a => a.Name == "lastLogonTimestamp");
        Assert.Equal(StatusCodes.Status403Forbidden, outside.Status);
    }

    [Fact]
    public async Task OU_pickers_list_what_ADUC_shows_and_nothing_new_goes_in_Builtin()
    {
        const string domain = "DC=contoso,DC=com";
        ad.Add($"CN=Builtin,{domain}", ("objectClass", "builtinDomain"), ("cn", "Builtin"));
        ad.Add($"CN=Computers,{domain}", ("objectClass", "container"), ("cn", "Computers"));
        ad.Add($"OU=Domain Controllers,{domain}", ("objectClass", "organizationalUnit"), ("ou", "Domain Controllers"));
        ad.Add($"CN=System,{domain}", ("objectClass", "container"), ("cn", "System"), ("showInAdvancedViewOnly", "TRUE"));
        ad.Add($"CN=PSPs,CN=System,{domain}", ("objectClass", "container"), ("cn", "PSPs"));
        await Connect(domain);

        var places = await tools.Places(CancellationToken.None);
        var dns = places.Select(p => p.Dn).ToList();
        Assert.Contains($"CN=Computers,{domain}", dns);
        Assert.Contains(Lab, dns);
        Assert.DoesNotContain($"CN=System,{domain}", dns);
        Assert.DoesNotContain($"CN=PSPs,CN=System,{domain}", dns);
        Assert.NotNull(places.Single(p => p.Dn == $"CN=Builtin,{domain}").Fixed);
        Assert.NotNull(places.Single(p => p.Dn == $"OU=Domain Controllers,{domain}").Fixed);
        Assert.Null(places.Single(p => p.Dn == $"CN=Computers,{domain}").Fixed);

        var refused = await Refused(
            () => tools.CreateGroup(new NewAdGroup("Lab Admins", "global", true, $"CN=Builtin,{domain}", null), CancellationToken.None));
        Assert.Contains("built-in groups", refused.Message);
    }

    [Fact]
    public async Task Lists_say_when_Active_Directory_had_more_than_it_sent()
    {
        await Connect("DC=contoso,DC=com");
        var none = CancellationToken.None;
        var few = await tools.Groups(null, none);
        for (var i = 0; i < 1000; i++)
        {
            ad.Add($"CN=Bulk {i:0000},OU=Bulk,DC=contoso,DC=com",
                ("objectClass", "group"),
                ("objectCategory", "group"),
                ("cn", $"Bulk {i:0000}"),
                ("member", $"CN=Jordan Reyes,{Lab}"));
            ad.Add($"CN=Temp {i:0000},OU=Bulk,DC=contoso,DC=com",
                ("objectClass", "user"),
                ("objectCategory", "person"),
                ("sAMAccountName", $"temp{i:0000}"),
                ("memberOf", $"CN=Lab Staff,{Lab}"),
                ("whenChanged", DateTime.UtcNow.ToString("yyyyMMddHHmmss'.0Z'")));
            ad.Deleted.Add(
                FakeLdap.Entry($@"CN=Gone {i:0000}\0ADEL:{i},CN=Deleted Objects,DC=contoso,DC=com",
                    ("objectClass", "user"),
                    ("isDeleted", "TRUE"),
                    ("msDS-LastKnownRDN", $"Gone {i:0000}")));
        }

        var groups = await tools.Groups(null, none);
        var users = await tools.Users(none);
        var members = await tools.Members($"CN=Lab Staff,{Lab}", none);
        var changes = await tools.Changes(30, none);
        var bin = await tools.RecycleBin(none);

        Assert.False(few.More);
        Assert.True(groups.More);
        Assert.Equal(1000, groups.Groups.Count);
        Assert.True(users.More);
        Assert.True(members.More);
        Assert.True(changes.More);
        Assert.True(bin.More);
    }

    [Fact]
    public async Task A_group_s_members_include_those_who_have_it_as_primary_group()
    {
        await Connect("DC=contoso,DC=com");
        var none = CancellationToken.None;

        var (members, _) = await tools.Members($"CN=Lab Staff,{Lab}", none);
        var staff = (await tools.Groups(null, none)).Groups.Single(g => g.Name == "Lab Staff");
        var missing = await Refused(() => tools.Members($"CN=Nobody,{Lab}", none));

        Assert.Contains(members, m => m.Username == "pat"); // primary group only: not in the group's member attribute
        Assert.Equal(1, staff.Members);
        Assert.Equal(StatusCodes.Status404NotFound, missing.Status);
    }

    [Fact]
    public async Task The_list_only_says_it_was_cut_when_one_OU_had_too_many()
    {
        await Connect("DC=contoso,DC=com");
        string[] ous = ["OU=North,DC=contoso,DC=com", "OU=South,DC=contoso,DC=com"];
        foreach (var ou in ous)
        {
            for (var i = 0; i < 600; i++)
            {
                Hire($"{ou[3]}{i}", $"{ou[3]} {i}", ou);
            }
        }

        var hr = await InRole(await App.SignedIn(), "HR", "hr1", ["ad.view"], ous);
        As(hr, Permissions.AdView);
        var (all, isCut) = await tools.Users(CancellationToken.None);
        for (var i = 600; i < 1001; i++)
        {
            Hire($"N{i}", $"N {i}", ous[0]);
        }

        var (_, isCutNow) = await tools.Users(CancellationToken.None);
        Caller.Set(null);

        // 1,200 people and every one of them is there
        Assert.Equal(1200, all.Count);
        Assert.False(isCut);
        Assert.True(isCutNow);
    }

    [Fact]
    public void A_parent_is_matched_part_by_part()
    {
        Assert.True(Ldap.Under($"CN=x,{Lab}", Lab));
        Assert.True(Ldap.Under("cn=x,ou=lab,dc=contoso,dc=com", Lab));
        Assert.False(Ldap.Under(@"CN=x\,OU=Lab,DC=contoso,DC=com", Lab)); // one part named "x,OU=Lab", straight under the domain
        Assert.False(Ldap.Under("<GUID=0f3c5a3e-1111-2222-3333-444455556666>", "DC=contoso,DC=com"));
        Assert.Equal(("CONTOSO", "acole"), Ldap.Who(@"u:CONTOSO\acole"));
        Assert.Null(Ldap.Who("u:acole@contoso.com"));
        Assert.Null(Ldap.Who(""));
    }

    [Fact]
    public void The_audit_names_who_only_when_the_log_names_the_object_as_a_whole_word()
    {
        Assert.True(OwnChanges.Mentions("Made the AD group IT", "IT"));
        Assert.True(OwnChanges.Mentions("Changed who's in Lab Staff: added jreyes", "lab staff"));
        Assert.False(OwnChanges.Mentions("Deleted the AD account smith", "IT"));
        Assert.False(OwnChanges.Mentions("Made the AD group ITs", "IT"));
        Assert.False(OwnChanges.Mentions("anything", ""));
    }
}
