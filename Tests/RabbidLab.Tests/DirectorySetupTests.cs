using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>connecting the service account, and the places new accounts go to</summary>
public sealed class DirectorySetupTests : DirectoryToolsTestsBase
{
    [Fact]
    public async Task Users_groups_and_computers_keep_their_own_default_OU_and_new_computers_go_in_theirs()
    {
        await Connect();
        var none = CancellationToken.None;

        await tools.SetNewPlace("groups", $"OU=People,{Lab}", none);
        var state = tools.State()!;
        Assert.Equal(Lab, state.NewUsers);
        Assert.Equal($"OU=People,{Lab}", state.NewGroups);
        Assert.Equal(Lab, state.NewComputers);

        var pc = await tools.CreateComputer(new NewAdComputer("ws-042", null, "Front desk"), none);
        Assert.Equal("WS-042", pc.Name);
        Assert.Contains($"add CN=WS-042,{Lab}", ad.Log);
        Assert.Contains(
            "computer named PC1 already exists",
            (await Refused(() => tools.CreateComputer(new NewAdComputer("PC1", null, null), none))).Message);
        Assert.Contains(
            "1 to 15",
            (await Refused(() => tools.CreateComputer(new NewAdComputer("a-name-far-too-long", null, null), none))).Message);
        Assert.Contains(
            "can only create computers",
            (await Refused(() => tools.CreateComputer(new NewAdComputer("WS-043", Other, null), none))).Message);
    }

    [Fact]
    public async Task A_new_OU_goes_in_the_domain_or_in_another_OU_and_shows_up_with_the_rest()
    {
        await Connect();
        var none = CancellationToken.None;

        var berlin = await tools.CreateOu(new NewAdOu(" Berlin, Office ", $"OU=People,{Lab}"), none);

        Assert.Equal(new AdOu($@"OU=Berlin\, Office,OU=People,{Lab}", "Berlin, Office", "Lab / People / Berlin, Office"), berlin);
        Assert.Contains(berlin, await tools.Places(none));
    }

    [Fact]
    public async Task An_OU_is_refused_with_the_reason()
    {
        await Connect();
        ad.Add($"CN=Printers,{Lab}", ("objectClass", "container"), ("cn", "Printers"));

        async Task<string> Why(string name, string place) =>
            (await Refused(() => tools.CreateOu(new NewAdOu(name, place), CancellationToken.None))).Message;

        Assert.Equal("OU names must be 1 to 64 characters.", await Why(" ", Lab));
        Assert.Equal("The service account can only create OUs in Lab.", await Why("Berlin", Other));
        Assert.Contains("Lab / Printers is a container", await Why("Berlin", $"CN=Printers,{Lab}"));

        void RefuseWith(int code) =>
            ad.Fail = operation => operation.StartsWith("add", StringComparison.Ordinal) ? new LdapRefused(code, "") : null;

        RefuseWith(LdapRefused.EntryExists);
        Assert.Equal("An object named People already exists in Lab.", await Why("People", Lab));
        RefuseWith(LdapRefused.InsufficientRights);
        Assert.Contains("does not have permission to create OUs in Lab", await Why("Berlin", Lab));
    }

    [Fact]
    public async Task Groups_for_new_users_the_OU_for_offboarded_users_and_the_archive_share_are_checked_kept_and_cleared()
    {
        await Connect();
        var none = CancellationToken.None;
        var staff = $"CN=Lab Staff,{Lab}";

        await tools.SetNewUserGroups([staff, staff.ToUpperInvariant()], none);
        await tools.SetNewPlace("leavers", $"OU=People,{Lab}", none);
        tools.SetArchiveShare(@"\\FS01\Archive$\");
        var state = tools.State()!;
        Assert.Equal([new AdGroupRef(staff, "Lab Staff")], state.NewUserGroups!);
        Assert.Equal(($"OU=People,{Lab}", @"\\FS01\Archive$", Lab), (state.LeaverOu, state.ArchiveShare, state.NewUsers));

        Assert.Contains("no longer exists", (await Refused(() => tools.SetNewUserGroups([staff, $"CN=Gone,{Lab}"], none))).Message);
        Assert.Contains("only move users within Lab", (await Refused(() => tools.SetNewPlace("leavers", Other, none))).Message);
        Assert.Contains("is not a share", Assert.Throws<ToolProblem>(() => tools.SetArchiveShare("Archive")).Message);
        Assert.Contains("is not a share", Assert.Throws<ToolProblem>(() => tools.SetArchiveShare(@"\\FS01")).Message);

        await tools.SetNewUserGroups([], none);
        await tools.SetNewPlace("leavers", "", none);
        tools.SetArchiveShare("");
        state = tools.State()!;
        Assert.Equal((0, "", ""), (state.NewUserGroups!.Count, state.LeaverOu, state.ArchiveShare));
    }

    [Fact]
    public async Task One_sign_in_serves_many_requests_until_the_account_changes()
    {
        await Connect();
        var none = CancellationToken.None;
        var before = ad.Opens;

        await tools.Users(none);
        await tools.Computers(none);
        await tools.User("jreyes", none);
        var reused = ad.Opens - before;
        tools.Disconnect();
        var gone = await Refused(() => tools.Users(none));
        await Connect();
        await tools.Users(none);

        Assert.Equal(1, reused);
        Assert.Equal(StatusCodes.Status409Conflict, gone.Status);
        Assert.Equal(before + 3, ad.Opens); // the setup's own sign-in, then one for the new account
    }

    [Fact]
    public async Task A_connection_that_failed_is_not_used_again()
    {
        await Connect();
        var none = CancellationToken.None;
        await tools.Users(none);
        var before = ad.Opens;

        ad.Fail = operation =>
            operation.StartsWith("find", StringComparison.Ordinal)
                ? new DirectoryProblem("Active Directory couldn't be searched: the server is down.")
                : null;
        await Assert.ThrowsAsync<DirectoryProblem>(() => tools.Users(none));

        ad.Fail = null;
        await tools.Users(none);

        Assert.Equal(before + 1, ad.Opens);
    }

    [Fact]
    public async Task Who_signed_in_is_who_Active_Directory_says_not_who_was_typed()
    {
        var none = CancellationToken.None;
        string[] attributes = ["sAMAccountName"];

        // CONTOSO\ is the NetBIOS name of contoso.com, people type that one
        ad.Who = @"u:CONTOSO\acole";
        var typedNetBios = await Ldap.Bound(ad, @"CONTOSO\acole", attributes, none);

        // a UPN that starts like someone else's username, it's still the one who signed in
        ad.Who = @"u:CONTOSO\john.smith";
        var typedUpn = await Ldap.Bound(ad, "jsmith@contoso.com", attributes, none);

        // a trusted domain has an acole too
        ad.Who = @"u:OTHER\acole";
        var otherDomain = await Assert.ThrowsAsync<DirectoryProblem>(() => Ldap.Bound(ad, @"OTHER\acole", attributes, none));

        // no WhoAmI, so the UPN is looked up before the username in it
        ad.Who = null;
        var noWhoAmI = await Ldap.Bound(ad, "jsmith@contoso.com", attributes, none);
        var plain = await Ldap.Bound(ad, "acole", attributes, none);

        Assert.Equal("acole", typedNetBios?.Text("sAMAccountName"));
        Assert.Equal("john.smith", typedUpn?.Text("sAMAccountName"));
        Assert.Contains(@"OTHER\acole is an account in another domain", otherDomain.Message);
        Assert.Equal("john.smith", noWhoAmI?.Text("sAMAccountName"));
        Assert.Equal("acole", plain?.Text("sAMAccountName"));
    }

    [Fact]
    public async Task Setup_keeps_the_account_that_signed_in_and_reads_files_from_before()
    {
        ad.Who = @"u:CONTOSO\svc-existing";
        await tools.Connect(
            new SetupForm("contoso.com", "svc-existing@contoso.com", "right", Existing: true, null, null, Lab),
            "admin",
            CancellationToken.None);
        var state = tools.State()!;
        var file = Path.Combine(Data, "directory-tools.json");
        var saved = File.ReadAllText(file);

        // an older file has properties nobody knows any more
        File.WriteAllText(
            file,
            saved.Replace(
                "{",
                "{ \"server\": \"dc01.contoso.com\", \"accountDn\": \"CN=svc-existing,OU=Lab,DC=contoso,DC=com\",",
                StringComparison.Ordinal));
        using var again = App.Services.ToolsOn(ad.Open);

        Assert.Equal("svc-existing", state.Account);
        Assert.Equal("Lab", state.ScopeName);
        Assert.Equal("admin", state.By);
        Assert.Equal("svc-existing", again.State()!.Account);
        Assert.Equal(2, (await again.Users(CancellationToken.None)).Users.Count(u => u.Username is "jreyes" or "boss"));
    }

    [Fact]
    public async Task New_users_can_only_be_pointed_at_a_place_in_scope_and_a_disconnect_in_between_is_not_undone()
    {
        await Connect();
        var none = CancellationToken.None;

        await tools.SetNewPlace("users", $"OU=People,{Lab}", none);
        var outside = await Refused(() => tools.SetNewPlace("users", Other, none));
        ad.Fail = operation =>
        {
            if (operation.StartsWith($"find OU=People,{Lab}", StringComparison.Ordinal))
            {
                tools.Disconnect(); // someone disconnects while the OU is being checked
            }

            return null;
        };
        var raced = await Refused(() => tools.SetNewPlace("users", $"OU=People,{Lab}", none));

        Assert.Contains("can only create users in Lab", outside.Message);
        Assert.Equal(StatusCodes.Status409Conflict, raced.Status);
        Assert.Null(tools.State());
        Assert.False(File.Exists(Path.Combine(Data, "directory-tools.json")));
    }

    [Fact]
    public async Task A_blanked_setup_file_comes_back_from_its_backup_and_a_disconnect_removes_both()
    {
        var none = CancellationToken.None;
        var file = Path.Combine(Data, "directory-tools.json");
        await Connect();
        await tools.SetNewPlace("users", $"OU=People,{Lab}", none);
        File.WriteAllText(file, "");

        var services = App.Services;
        using var again = App.Services.ToolsOn(ad.Open);

        Assert.Equal("svc-existing", again.State()?.Account);

        again.Disconnect();
        Assert.Null(again.State());
        Assert.False(File.Exists(file));
        Assert.False(File.Exists(file + ".bak"));
    }

    [Fact]
    public async Task The_host_for_a_domain_is_the_one_chosen_else_the_quickest_that_answers_else_the_domain()
    {
        IDomainFinder finder = App.Finder;

        Assert.Equal("dc02.contoso.com", await finder.Host("contoso.com", " DC02.contoso.com ", CancellationToken.None));
        Assert.Equal("dc01.contoso.com", await finder.Host("contoso.com", null, CancellationToken.None));
        Assert.Equal("nowhere.example", await finder.Host("nowhere.example", "", CancellationToken.None));
    }
}
