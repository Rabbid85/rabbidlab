using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>who may change what, and where</summary>
public sealed class DirectoryScopeTests : DirectoryToolsTestsBase
{
    [Fact]
    public async Task Read_only_is_off_until_an_admin_turns_it_on_and_only_admins_and_allowed_roles_read_and_nothing_is_changed()
    {
        var none = CancellationToken.None;
        var signedIn = await App.SignedIn();
        var boss = await InRole(signedIn, "AD admins", "boss1", ["ad.view", "ad.connect"]);
        var helpdesk = await InRole(signedIn, "Helpdesk", "help1", ["ad.view"]);
        var reader = await InRole(signedIn, "Readers", "read1", ["ad.view", "ad.readonly"]);
        tools.ComputerDomain = () => "contoso.com";
        Assert.False(tools.CanReadHere); // nothing to read as here, as in Docker

        tools.AsComputer = (domain, host, stop) => ad.Open(domain, host, "", "right", stop);
        As(boss, Permissions.AdView);
        var off = await Refused(() => tools.Users(none));
        var notOn = tools.Reading();

        tools.ReadHere(true, "boss1");
        var reading = tools.Reading();
        var (users, _) = await tools.Users(none);
        var change = await Refused(() => tools.Unlock("jreyes", none));
        As(helpdesk, Permissions.AdView);
        var other = await Refused(() => tools.Users(none));
        As(reader, Permissions.AdView);
        var (seen, _) = await tools.Users(none);
        Caller.Set(null);
        var nobody = await Refused(() => tools.Users(none));

        Assert.True(tools.CanReadHere);
        Assert.Equal(StatusCodes.Status409Conflict, off.Status);
        Assert.Null(notOn);
        Assert.Null(tools.State());
        Assert.True(reading?.ReadOnly);
        Assert.Contains(users, u => u.Username == "jreyes");
        Assert.Equal(StatusCodes.Status409Conflict, change.Status);
        Assert.Equal(DirectoryTools.ReadOnlyText, change.Message);
        Assert.Equal(StatusCodes.Status403Forbidden, other.Status);
        Assert.Contains(seen, u => u.Username == "jreyes");
        Assert.Equal(StatusCodes.Status403Forbidden, nobody.Status);
        Assert.DoesNotContain(ad.Log, l => l.StartsWith("modify", StringComparison.Ordinal));

        // set up, so the service account from here on
        await Connect();
        Assert.Null(tools.Reading());
        Assert.False(tools.State()!.ReadOnly);
    }

    [Fact]
    public async Task Changes_stay_inside_the_scope_the_service_account_was_set_up_for()
    {
        await Connect();
        var none = CancellationToken.None;

        await tools.Password("jreyes", "New pass 1", false, none);
        await tools.Enable("jreyes", false, none);
        await tools.EnableComputer("PC1", false, none);
        var problems = new[]
        {
            await Refused(() => tools.Password("outsider", "New pass 1", false, none)),
            await Refused(() => tools.Unlock("outsider", none)),
            await Refused(() => tools.Enable("outsider", false, none)),
            await Refused(() => tools.ChangeGroups("outsider", [$"CN=Lab Staff,{Lab}"], [], none)),
            await Refused(() => tools.Delete("outsider", none)),
            await Refused(() => tools.EnableComputer("PC2", false, none)),
            await Refused(() => tools.DeleteComputer("PC2", none)),
            await Refused(() => tools.ChangeMembers($"CN=Elsewhere,{Other}", [$"CN=Jordan Reyes,{Lab}"], [], none)),
            await Refused(() => tools.DeleteGroup($"CN=Elsewhere,{Other}", none)),
        };
        var outsideGroup = await tools.ChangeGroups("jreyes", [$"CN=Elsewhere,{Other}", $"CN=Lab Staff,{Lab}"], [], none);
        var notListed = await Refused(() => tools.User("outsider", none));

        Assert.All(problems, p => Assert.Contains("outside the service account's scope (Lab)", p.Message));
        Assert.Contains("Elsewhere is outside the service account's scope", outsideGroup);
        Assert.Equal(StatusCodes.Status404NotFound, notListed.Status);
        Assert.DoesNotContain(ad.Log, l => l.Contains("Out Sider") || l.Contains("PC2") || l.Contains("Elsewhere"));
        Assert.Contains($"modify CN=Jordan Reyes,{Lab} unicodePwd", ad.Log);
        Assert.Contains($"modify CN=PC1,{Lab} userAccountControl", ad.Log);
        Assert.Contains($"modify CN=Lab Staff,{Lab} member", ad.Log); // the group in scope still got its member
    }

    [Fact]
    public async Task A_role_s_scope_keeps_its_people_to_its_OUs()
    {
        await Connect();
        var none = CancellationToken.None;
        var people = $"OU=People,{Lab}";
        Hire("nhire", "New Hire", people);
        ad.Add($"CN=People Team,{people}",
            ("objectClass", "group"),
            ("objectCategory", "group"),
            ("cn", "People Team"),
            ("sAMAccountName", "People Team"),
            ("groupType", "-2147483646"));
        var admin = await App.SignedIn();
        var hr = await InRole(admin, "HR", "hr1", ["ad.view", "ad.create", "ad.password", "ad.groups", "ad.change"], people);

        As(hr, Permissions.AdView);
        var (users, _) = await tools.Users(none);
        var (groups, _) = await tools.Groups(null, none);
        var places = await tools.Places(none);
        var hidden = await Refused(() => tools.User("jreyes", none));
        var above = await Refused(() => tools.Browse(Lab, none));
        await tools.Browse(people, none);

        As(hr, Permissions.AdPassword);
        await tools.Password("nhire", "New pass 1", false, none);
        var reset = await Refused(() => tools.Password("jreyes", "New pass 1", false, none));

        As(hr, Permissions.AdGroups);
        var joined = await tools.ChangeGroups("nhire", [$"CN=Lab Staff,{Lab}", $"CN=People Team,{people}"], [], none);

        As(hr, Permissions.AdChange);
        var moved = await Refused(() => tools.Move("nhire", Lab, none));

        As(hr, Permissions.AdCreate);
        var made = await Refused(
            () =>
                tools.Create(
                    new NewAdUser("A", "B", null, "ab", Lab, null, false, true, false, null, null, null, null),
                    "New pass 1",
                    none));
        await tools.Create(
            new NewAdUser("C", "D", null, "cd", people, null, false, true, false, null, null, null, null),
            "New pass 1",
            none);

        var madeOu = await Refused(() => tools.CreateOu(new NewAdOu("Berlin", Lab), none));

        // no caller means Rabbid Lab itself, only the service account's scope counts
        Caller.Set(null);
        await tools.Password("jreyes", "New pass 1", false, none);

        Assert.Equal(["nhire"], users.Select(u => u.Username));
        Assert.Equal(["People Team"], groups.Select(g => g.Name));
        Assert.Equal(["Lab / People"], places.Select(p => p.Path));
        Assert.All(new[] { hidden, above, reset, moved, made, madeOu }, problem =>
        {
            Assert.Contains("outside the scope of your roles", problem.Message);
            Assert.Equal(StatusCodes.Status403Forbidden, problem.Status);
        });
        Assert.Contains("Lab Staff is outside the scope of your roles", joined);
        Assert.Contains($"modify CN=People Team,{people} member", ad.Log);
        Assert.DoesNotContain($"modify CN=Lab Staff,{Lab} member", ad.Log);
        Assert.Contains($"add CN=C D,{people}", ad.Log);
        Assert.DoesNotContain($"add CN=A B,{Lab}", ad.Log);
    }

    [Fact]
    public async Task Nobody_changes_an_account_or_group_in_a_role_above_their_own()
    {
        await Connect();
        var none = CancellationToken.None;
        var roles = App.Services.GetRequiredService<Roles>();
        var staff = ad.Rows.First(r => r.Dn == $"CN=Lab Staff,{Lab}").Values["objectSid"][0];

        // in Lab Staff through another group, only tokenGroups shows it
        Hire("nested", "Nested Member", Lab, ("tokenGroups", staff));
        ad.Add($"CN=Inner,{Lab}",
            ("objectClass", "group"),
            ("objectCategory", "group"),
            ("cn", "Inner"),
            ("sAMAccountName", "Inner"),
            ("groupType", "-2147483646"),
            ("tokenGroups", staff));
        var admin = await App.SignedIn();
        var it = await InRole(admin, "IT", "it1", ["ad.view", "ad.password", "ad.groups", "ad.create", "ad.attributes"]);
        var desk = await InRole(admin, "Help desk", "desk1", ["ad.view", "ad.password", "ad.groups", "ad.create", "ad.attributes"]);
        var boss = new Who(SignIn.Local, "admin", null, []);
        var itId = roles.Snapshot().Roles.First(r => r.Name == "IT").Id;
        Assert.Null(roles.AddMember(itId, new(Member.Person, "acole"), boss));
        Assert.Null(roles.AddMember(itId, new(Member.Person, "ghost"), boss));
        Assert.Null(roles.AddMember(itId, new(Member.Group, "Lab Staff"), boss));

        As(desk, Permissions.AdPassword);
        var named = await Refused(() => tools.Password("acole", "New pass 1", false, none));
        var through = await Refused(() => tools.Password("nested", "New pass 1", false, none));
        await tools.Password("jreyes", "New pass 1", false, none);

        As(desk, Permissions.AdGroups);
        var group = await Refused(() => tools.ChangeMembers($"CN=Lab Staff,{Lab}", [$"CN=Jordan Reyes,{Lab}"], [], none));
        var inner = await Refused(() => tools.ChangeMembers($"CN=Inner,{Lab}", [$"CN=Jordan Reyes,{Lab}"], [], none));
        var joined = await tools.ChangeGroups("jreyes", [$"CN=Lab Staff,{Lab}"], [], none);

        As(desk, Permissions.AdCreate);
        var stale = await Refused(
            () =>
                tools.Create(
                    new NewAdUser("G", "H", null, "ghost", Lab, null, false, true, false, null, null, null, null),
                    "New pass 1",
                    none));

        As(desk, Permissions.AdAttributes);
        var attribute = await Refused(() => tools.SetAttribute($"CN=Avery Cole,{Lab}", "description", ["x"], none));
        var renamed = await Refused(() => tools.SetAttribute($"CN=Jordan Reyes,{Lab}", "sAMAccountName", ["ghost"], none));

        // the role itself can't, a higher tier can
        As(it, Permissions.AdPassword);
        var peer = await Refused(() => tools.Password("acole", "New pass 1", false, none));
        Assert.Contains("acole has the IT role", peer.Message);

        As(boss, Permissions.AdPassword);
        await tools.Password("acole", "New pass 1", false, none);
        As(boss, Permissions.AdGroups);
        Assert.Null(await tools.ChangeMembers($"CN=Lab Staff,{Lab}", [$"CN=Jordan Reyes,{Lab}"], [], none));

        Assert.All(
            new[] { named, through, group, inner, stale, attribute, renamed },
            p => Assert.Equal(StatusCodes.Status403Forbidden, p.Status));
        Assert.Equal("acole has the IT role. Only someone in a higher tier than IT can change this account.", named.Message);
        Assert.Contains("nested has the IT role", through.Message);
        Assert.Equal("Lab Staff grants the IT role. Only someone in a higher tier than IT can change this group.", group.Message);
        Assert.Contains("Inner grants the IT role", inner.Message);
        Assert.Contains("Lab Staff grants the IT role", joined);
        Assert.Contains("ghost is a member of the IT role", stale.Message);
        Assert.Contains("acole has the IT role", attribute.Message);
        Assert.Contains("ghost is a member of the IT role", renamed.Message);
        Assert.Contains($"modify CN=Jordan Reyes,{Lab} unicodePwd", ad.Log);
        Assert.Single(ad.Log, l => l == $"modify CN=Avery Cole,{Lab} unicodePwd");
        Assert.Single(ad.Log, l => l == $"modify CN=Lab Staff,{Lab} member");
    }

    [Fact]
    public async Task Protected_and_built_in_ones_go_to_AD_and_its_own_account_keeps_its_sign_in()
    {
        await Connect();
        var none = CancellationToken.None;

        // AD decides about these, so the change is sent
        await tools.Enable("boss", false, none);
        await tools.Password("krbtgt", "New pass 1", false, none);
        Assert.Null(await tools.ChangeMembers($"CN=Lab Operators,{Lab}", [$"CN=Jordan Reyes,{Lab}"], [], none));
        Assert.Null(await tools.ChangeGroups("jreyes", [$"CN=Lab Operators,{Lab}"], [], none));
        Assert.Contains($"modify CN=Boss,{Lab} userAccountControl", ad.Log);
        Assert.Contains($"modify CN=krbtgt,{Lab} unicodePwd", ad.Log);

        // its own groups and unlocking are fine, its password and deleting it aren't
        Assert.Null(await tools.ChangeGroups("svc-existing", [$"CN=Lab Staff,{Lab}"], [], none));

        await tools.Unlock("svc-existing", none);
        var own = new[]
        {
            await Refused(() => tools.Password("svc-existing", "New pass 1", false, none)),
            await Refused(() => tools.Enable("svc-existing", false, none)),
            await Refused(() => tools.Delete("svc-existing", none)),
            await Refused(() => tools.SetFlag("svc-existing", "smartcard", true, none)),
            await Refused(() => tools.SetExpiry("svc-existing", new DateOnly(2030, 1, 1), none)),
        };
        Assert.All(own, p => Assert.Contains("service account. Its password", p.Message));

        // domain controllers and built-in groups are never deleted
        Assert.Contains("domain controller", (await Refused(() => tools.DeleteComputer("DC9", none))).Message);
        Assert.Contains("domain controller", (await Refused(() => tools.MoveObject($"CN=DC9,{Lab}", $"OU=People,{Lab}", none))).Message);
        Assert.Contains("built-in or protected", (await Refused(() => tools.DeleteGroup($"CN=Lab Operators,{Lab}", none))).Message);
    }
}
