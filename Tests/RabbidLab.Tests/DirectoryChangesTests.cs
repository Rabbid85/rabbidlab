using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>what is changed in Active Directory</summary>
public sealed class DirectoryChangesTests : DirectoryToolsTestsBase
{
    [Fact]
    public void Security_template_keys_change_where_they_are_or_join_their_section_and_the_policy_version_goes_up()
    {
        var inf = "[Unicode]\r\nUnicode=yes\r\n"
            + "[System Access]\r\nMinimumPasswordLength = 7\r\nPasswordComplexity = 1\r\n\r\n"
            + "[Version]\r\nsignature=\"$CHICAGO$\"\r\n";
        var after = GpoText.SetInf(inf, "System Access", new Dictionary<string, string>
        {
            ["MinimumPasswordLength"] = "14",
            ["LockoutBadCount"] = "5",
        });
        Assert.Contains("MinimumPasswordLength = 14\r\n", after);
        Assert.Contains("PasswordComplexity = 1", after);
        Assert.DoesNotContain("= 7", after);
        Assert.True(after.IndexOf("LockoutBadCount = 5", StringComparison.Ordinal) < after.IndexOf("[Version]", StringComparison.Ordinal));

        var none = GpoText.SetInf("[Unicode]\r\nUnicode=yes\r\n[Version]\r\nRevision=1\r\n", "System Access", new Dictionary<string, string>
        {
            ["PasswordHistorySize"] = "24",
        });
        Assert.Contains("[System Access]\r\nPasswordHistorySize = 24\r\n[Version]", none);

        var (ini, version) = GpoText.BumpGpt("[General]\r\nVersion=7\r\ndisplayName=New Group Policy Object\r\n", 9);
        Assert.Equal(10, version);
        Assert.Contains("Version=10\r\n", ini);

        var (text, encoding) = GpoText.Decode(GpoText.Encode("[Unicode]\r\n", Encoding.Unicode));
        Assert.Equal("[Unicode]\r\n", text);
        Assert.Equal(Encoding.Unicode, encoding);
    }

    [Fact]
    public async Task Domain_settings_change_as_the_admin_typed_and_the_password_policy_goes_through_the_default_domain_policy()
    {
        await Connect();
        const string gpo = "CN={31B2F340-016D-11D2-945F-00C04FB984F9},CN=Policies,CN=System,DC=contoso,DC=com";
        const string path = @"\\contoso.com\SysVol\contoso.com\Policies\{31B2F340-016D-11D2-945F-00C04FB984F9}";
        const string template = path + @"\MACHINE\Microsoft\Windows NT\SecEdit\GptTmpl.inf";
        ad.Add(gpo, ("gPCFileSysPath", path), ("versionNumber", "3"));
        var files = new FakeSysvol();
        files.Files[template] = GpoText.Encode(
            "[Unicode]\r\nUnicode=yes\r\n[System Access]\r\nMinimumPasswordLength = 7\r\n[Version]\r\nRevision=1\r\n",
            Encoding.Unicode);
        files.Files[path + @"\GPT.INI"] = Encoding.Latin1.GetBytes("[General]\r\nVersion=3\r\n");
        tools.Sysvol = files;
        var none = CancellationToken.None;

        await Refused(() => tools.SetDomainSetting("length", "14", "admin", "wrong", none));
        await Refused(() => tools.SetDomainSetting("length", "99", "admin", "right", none));
        await Refused(() => tools.SetDomainSetting("length", "14", "", "", none));
        await Refused(() => tools.SetDomainSetting("dfl", "7", "admin", "right", none));
        Assert.DoesNotContain(ad.Log, l => l.Contains("minPwdLength", StringComparison.Ordinal));

        var settings = await tools.SetDomainSetting("length", "14", "admin", "right", none);
        Assert.Contains("MinimumPasswordLength = 14", GpoText.Decode(files.Files[template]).Text);

        // still UTF-16 with its mark, as Group Policy writes it
        Assert.StartsWith("\uFEFF", Encoding.Unicode.GetString(files.Files[template]));
        Assert.Contains("Version=4", GpoText.Decode(files.Files[path + @"\GPT.INI"]).Text);
        Assert.Contains($"modify {gpo} versionNumber", ad.Log);
        Assert.Contains("modify DC=contoso,DC=com minPwdLength", ad.Log);
        Assert.Contains(settings, s => s.Key == "length" && s.Edit == "number" && s.Max == 14);
        Assert.Contains(settings, s => s.Key == "dfl" && s.Edit is null && s.How is not null);

        await tools.SetDomainSetting("quota", "0", "admin", "right", none);
        Assert.Contains("modify DC=contoso,DC=com ms-DS-MachineAccountQuota", ad.Log);
    }

    [Fact]
    public async Task The_attribute_browser_edits_as_ADSI_Edit_does_inside_the_scope_only()
    {
        const string schema = "CN=Schema,CN=Configuration,DC=contoso,DC=com";
        ad.Rows.Single(r => r.Dn == "").Values["schemaNamingContext"] = [schema];
        ad.Add($"CN=Description,{schema}",
            ("objectClass", "attributeSchema"),
            ("lDAPDisplayName", "description"),
            ("attributeSyntax", "2.5.5.12"),
            ("isSingleValued", "FALSE"));
        ad.Add($"CN=Employee-Number,{schema}",
            ("objectClass", "attributeSchema"),
            ("lDAPDisplayName", "employeeNumber"),
            ("attributeSyntax", "2.5.5.12"),
            ("isSingleValued", "TRUE"));
        ad.Add($"CN=Object-Sid,{schema}",
            ("objectClass", "attributeSchema"),
            ("lDAPDisplayName", "objectSid"),
            ("attributeSyntax", "2.5.5.17"),
            ("isSingleValued", "TRUE"));
        var casey = $"CN=Casey Holt,{Lab}";
        ad.Add(casey,
            ("objectClass", "user"),
            ("description", "Old"),
            ("allowedAttributes", "description"),
            ("allowedAttributes", "employeeNumber"),
            ("allowedAttributes", "objectSid"),
            ("allowedAttributesEffective", "description"),
            ("allowedAttributesEffective", "employeeNumber"));
        ad.Add($"CN=Far Away,{Other}", ("objectClass", "user"), ("allowedAttributesEffective", "description"));
        await Connect();
        var none = CancellationToken.None;

        // every allowed attribute is listed, only the ones a person can type are editable
        var entry = await tools.Attributes(casey, none);
        var description = entry.Attributes.Single(a => a.Name == "description");
        Assert.Equal("String", description.Type);
        Assert.True(description.Set);
        Assert.True(description.Editable);
        Assert.Equal(["Old"], description.Raw);
        Assert.True(entry.Attributes.Single(a => a.Name == "employeeNumber") is { Set: false, Editable: true, Single: true });
        Assert.False(entry.Attributes.Single(a => a.Name == "objectSid").Editable);

        await tools.SetAttribute(casey, "employeeNumber", ["1042"], none);
        Assert.Contains($"modify {casey} employeeNumber", ad.Log);
        Assert.Contains("single-valued", (await Refused(() => tools.SetAttribute(casey, "employeeNumber", ["1", "2"], none))).Message);
        Assert.Contains("Binary", (await Refused(() => tools.SetAttribute(casey, "objectSid", ["S-1-5-21-1"], none))).Message);
        Assert.Contains("outside", (await Refused(() => tools.SetAttribute($"CN=Far Away,{Other}", "description", ["x"], none))).Message);

        // already empty, so AD isn't asked for anything
        ad.Log.Clear();
        await tools.SetAttribute(casey, "employeeNumber", [], none);
        Assert.DoesNotContain($"modify {casey} employeeNumber", ad.Log);
    }

    [Fact]
    public async Task The_users_grid_menu_changes_options_expiry_properties_name_and_place_inside_the_scope_only()
    {
        await Connect();
        var none = CancellationToken.None;
        var jordan = $"CN=Jordan Reyes,{Lab}";

        await tools.SetFlag("jreyes", "smartcard", true, none);
        await tools.SetFlag("jreyes", "mustchange", true, none);
        await tools.SetExpiry("jreyes", new DateOnly(2026, 12, 31), none);
        var changed = await tools.Edit(
            "jreyes",
            new UserEdit(null, null, null, "Field tech", null, null, null, "Tech", null, null, null),
            none);
        Assert.Equal(["description", "job title"], changed);
        Assert.Contains($"modify {jordan} userAccountControl", ad.Log);
        Assert.Contains($"modify {jordan} pwdLastSet", ad.Log);
        Assert.Contains($"modify {jordan} accountExpires", ad.Log);
        Assert.Contains($"modify {jordan} description", ad.Log);

        // a password that never expires can't have to be changed
        ad.Rows.Single(r => r.Dn == jordan).Values["userAccountControl"] = ["66048"];
        Assert.Contains("never expires", (await Refused(() => tools.SetFlag("jreyes", "mustchange", true, none))).Message);

        Assert.Equal("Lab / People", await tools.Move("jreyes", $"OU=People,{Lab}", none));
        Assert.Contains($"rename {jordan} -> CN=Jordan Reyes,OU=People,{Lab}", ad.Log);

        await tools.Rename("jreyes", "Jordan Reyes-Hall", none);
        Assert.Contains($"rename CN=Jordan Reyes,OU=People,{Lab} -> CN=Jordan Reyes-Hall,OU=People,{Lab}", ad.Log);
        Assert.Contains("outside", (await Refused(() => tools.Move("jreyes", Other, none))).Message);
        Assert.Contains("outside", (await Refused(() => tools.SetFlag("outsider", "sensitive", true, none))).Message);
        Assert.Contains("service account. Its password", (await Refused(() => tools.SetExpiry("svc-existing", null, none))).Message);
    }

    [Fact]
    public async Task Groups_and_computers_move_join_groups_and_take_edits_inside_the_scope_only()
    {
        await Connect();
        var none = CancellationToken.None;
        var staff = $"CN=Lab Staff,{Lab}";
        var pc1 = $"CN=PC1,{Lab}";

        Assert.Equal("Lab / People", await tools.MoveObject(pc1, $"OU=People,{Lab}", none));
        Assert.Contains($"rename {pc1} -> CN=PC1,OU=People,{Lab}", ad.Log);
        Assert.Null(await tools.ChangeMemberOf($"CN=PC1,OU=People,{Lab}", [staff], [], none));
        Assert.Contains($"modify {staff} member", ad.Log);
        Assert.Equal(["description", "notes"], await tools.EditObject(new ObjectEdit(staff, "Lab people", null, "Ask Avery", null), none));
        Assert.Contains($"modify {staff} description", ad.Log);

        ad.Log.Clear();
        Assert.Null(await tools.ChangeMemberOf(staff, [staff], [], none));
        Assert.DoesNotContain(ad.Log, l => l.StartsWith("modify", StringComparison.Ordinal));
        Assert.Equal(
            ["location"],
            await tools.EditObject(new ObjectEdit($"CN=PC1,OU=People,{Lab}", null, "x@contoso.com", null, "Rack 2"), none));

        Assert.Equal("Lab / People", await tools.MoveObject($"CN=Lab Operators,{Lab}", $"OU=People,{Lab}", none));
        Assert.Null(await tools.ChangeMemberOf($"CN=DC9,{Lab}", [staff], [], none));
        Assert.Contains(
            "outside",
            (await Refused(() => tools.EditObject(new ObjectEdit($"CN=Elsewhere,{Other}", "x", null, null, null), none))).Message);
        Assert.Contains("outside", (await Refused(() => tools.MoveObject($"CN=PC1,OU=People,{Lab}", Other, none))).Message);
    }

    [Fact]
    public async Task One_member_AD_refuses_does_not_stop_the_others_but_no_rights_on_the_group_does()
    {
        await Connect();
        var none = CancellationToken.None;
        const string staff = $"CN=Lab Staff,{Lab}";
        string[] people = [$"CN=Avery Cole,{Lab}", $"CN=Jordan Reyes,{Lab}", $"CN=Boss,{Lab}"];
        var tries = 0;
        var code = LdapRefused.Unwilling;
        ad.Fail = operation => operation == $"modify {staff} member" && ++tries == 2 ? new LdapRefused(code, "Not this one") : null;

        var one = await tools.ChangeMembers(staff, people, [], none);
        var added = ad.Mods.Where(change => change.Dn == staff).Select(change => change.Mod.Values.Single()).ToList();

        tries = 0;
        code = LdapRefused.InsufficientRights;
        var noRights = await tools.ChangeMembers(staff, [], people, none);

        ad.Fail = operation => operation == $"modify {staff} member" ? new LdapRefused(LdapRefused.Unwilling, "no") : null;
        string[] many = [.. Enumerable.Range(1, 7).Select(number => $"CN=Person {number},{Lab}")];
        var all = await tools.ChangeMembers(staff, many, [], none);

        Assert.Equal("Jordan Reyes: Not this one.", one);
        Assert.Equal([people[0], people[2]], added);
        Assert.EndsWith("does not have permission to change Lab Staff.", noRights);
        Assert.Equal(2, tries);
        Assert.Equal("Person 1: no; Person 2: no; Person 3: no; Person 4: no; Person 5: no; and 2 more.", all);
    }

    [Fact]
    public async Task An_account_that_was_only_half_made_is_taken_away_again_whatever_stopped_it()
    {
        await Connect();
        ad.Fail = op => op.Contains("unicodePwd") ? new OperationCanceledException() : null;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () =>
                tools.Create(
                    new NewAdUser("New", "Person", null, "nperson", null, null, false, true, false, null, null, null, null),
                    "Pass word 1",
                    CancellationToken.None));

        Assert.Contains($"add CN=New Person,{Lab}", ad.Log);
        Assert.Contains($"delete CN=New Person,{Lab}", ad.Log);
        Assert.DoesNotContain(ad.Rows, r => r.Dn == $"CN=New Person,{Lab}");
    }

    [Fact]
    public async Task Restoring_asks_for_the_object_itself_and_only_puts_it_back_in_scope()
    {
        await Connect();
        var none = CancellationToken.None;
        var mine = $@"CN=Old User\0ADEL:1,CN=Deleted Objects,DC=contoso,DC=com";
        var theirs = $@"CN=Other User\0ADEL:2,CN=Deleted Objects,DC=contoso,DC=com";
        for (var i = 0; i < 1500; i++)
        {
            ad.Deleted.Add(
                FakeLdap.Entry($@"CN=Noise {i}\0ADEL:n{i},CN=Deleted Objects,DC=contoso,DC=com",
                    ("objectClass", "computer"),
                    ("isDeleted", "TRUE")));
        }

        ad.Deleted.Add(
            FakeLdap.Entry(mine,
                ("objectClass", "user"),
                ("isDeleted", "TRUE"),
                ("msDS-LastKnownRDN", "Old User"),
                ("lastKnownParent", Lab)));
        ad.Deleted.Add(
            FakeLdap.Entry(theirs,
                ("objectClass", "user"),
                ("isDeleted", "TRUE"),
                ("msDS-LastKnownRDN", "Other User"),
                ("lastKnownParent", Other)));

        var back = await tools.Restore(mine, none);
        var outside = await Refused(() => tools.Restore(theirs, none));
        var notThere = await Refused(() => tools.Restore("CN=Deleted Objects,DC=contoso,DC=com", none));
        var elsewhere = await Refused(() => tools.Restore($"CN=Jordan Reyes,{Lab}", none));

        Assert.Equal($"CN=Old User,{Lab}", back);
        Assert.Contains($"restore {mine} -> CN=Old User,{Lab}", ad.Log);
        Assert.Contains("outside the service account's scope", outside.Message);
        Assert.Equal(StatusCodes.Status404NotFound, notThere.Status);
        Assert.Equal(StatusCodes.Status404NotFound, elsewhere.Status);
    }
}
