using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class GroupPolicyApiTests : AppTests
{
    private const string Domain = "DC=contoso,DC=com";
    private const string Lab = "OU=Lab," + Domain;
    private const string Policies = "CN=Policies,CN=System," + Domain;
    private const string Firewall = "{AAAAAAAA-0000-0000-0000-000000000001}";
    private const string Drives = "{AAAAAAAA-0000-0000-0000-000000000002}";
    private readonly FakeLdap ad = new();
    private readonly FakeGpmc gpmc = new();
    private readonly DirectoryTools tools;

    public GroupPolicyApiTests()
    {
        App.Ldap = ad.Open;
        tools = App.Services.GetRequiredService<DirectoryTools>();
        tools.Gpmc = gpmc;
        AddGpo(Firewall, "C-Firewall");
        AddGpo(Drives, "U-Drives/Maps");
    }

    private void AddGpo(string id, string name) => ad.Add($"CN={id},{Policies}",
        ("objectClass", "groupPolicyContainer"),
        ("cn", id),
        ("displayName", name),
        ("flags", "0"),
        ("versionNumber", "1"));

    private Task Connect() => tools.Connect(
        new SetupForm("contoso.com", "svc-existing", "right", Existing: true, null, null, Domain),
        "admin",
        CancellationToken.None);

    private ActivityEntry LastEntry() => App.Services.GetRequiredService<ActivityLog>().Recent(1).Single();

    private static async Task<JsonElement> Post(HttpClient page, string path, object form)
    {
        var answer = await page.PostAsJsonAsync(path, form);
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());

        var text = await answer.Content.ReadAsStringAsync();
        return text.Length > 0 ? JsonSerializer.Deserialize<JsonElement>(text) : default;
    }

    [Fact]
    public async Task Each_change_needs_its_own_permission()
    {
        await Connect();
        var admin = await App.SignedIn();
        var viewer = await admin.AddPersonWith("viewer", Permissions.GpoView);
        var linker = await admin.AddPersonWith("linker", Permissions.GpoView, Permissions.GpoLink);
        var link = new { gpo = Firewall, target = Lab, add = true };

        Assert.Equal(HttpStatusCode.OK, await viewer.GetAsync("/api/gpo").Status());

        string[] changes =
        [
            "",
            $"/{Firewall}/rename",
            $"/{Firewall}/status",
            $"/{Firewall}/wmi",
            $"/{Firewall}/apply",
            $"/{Firewall}/delete",
            $"/{Firewall}/backup",
            "/backup-all",
            "/restore",
            "/link",
            "/block",
            "/wmi-filters",
            $"/wmi-filters/{Firewall}/delete",
            "/client/stop",
        ];
        foreach (var change in changes)
        {
            Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsJsonAsync($"/api/gpo{change}", link).Status());
        }

        Assert.Empty(ad.Mods);
        Assert.Empty(gpmc.Calls);

        Assert.Equal(HttpStatusCode.OK, await linker.PostAsJsonAsync("/api/gpo/link", link).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await linker.PostAsJsonAsync($"/api/gpo/{Firewall}/delete", new { }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await linker.GetAsync("/api/gpo/client/computers").Status());
    }

    [Fact]
    public async Task A_change_needs_a_confirmed_session()
    {
        await Connect();
        var page = await App.SignedIn(confirmed: false);

        var refused = await page.PostAsJsonAsync("/api/gpo/block", new { target = Lab, blocked = true });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True((await refused.Refusal()).TryGetProperty("confirm", out _));
        Assert.Empty(ad.Mods);
    }

    [Fact]
    public async Task The_page_is_told_to_ask_for_a_domain_admin()
    {
        await Connect();
        var page = await App.SignedIn();
        gpmc.Deny = true;

        var refused = await page.PostAsJsonAsync("/api/gpo", new { name = "C-New" });
        var answer = await refused.Refusal();
        var tried = await page.PostAsJsonAsync("/api/gpo", new { name = "C-New", username = "acole", password = "right" });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True(answer.Is("login"));
        Assert.Contains("svc-existing does not have permission", answer.Text("error"));
        Assert.Equal(HttpStatusCode.BadRequest, tried.StatusCode);
        Assert.False((await tried.Refusal()).TryGetProperty("login", out _));
    }

    [Fact]
    public async Task The_activity_log_says_what_changed()
    {
        await Connect();
        var page = await App.SignedIn();

        async Task<string> TitleAfter(string path, object form)
        {
            await Post(page, $"/api/gpo{path}", form);
            return LastEntry().Title;
        }

        var link = new { gpo = Firewall, target = Lab };
        Assert.Equal("Linked C-Firewall to contoso.com/Lab (enforced)", await TitleAfter("/link", new
        {
            link.gpo,
            link.target,
            add = true,
            enforced = true,
        }));

        // the fake only writes changes down
        ad.Rows.Find(row => row.Dn == Lab)!.Values["gPLink"] = [$"[{GpoLinks.PathOf(Firewall, Domain)};0]"];
        Assert.Equal("Changed the link order of C-Firewall on contoso.com/Lab to 1", await TitleAfter("/link", new
        {
            link.gpo,
            link.target,
            order = 1,
        }));
        Assert.Equal("Disabled the link of C-Firewall on contoso.com/Lab", await TitleAfter("/link", new
        {
            link.gpo,
            link.target,
            enabled = false,
        }));
        Assert.Equal("Set the link of C-Firewall on contoso.com/Lab to not enforced", await TitleAfter("/link", new
        {
            link.gpo,
            link.target,
            enforced = false,
        }));
        Assert.Equal("Unlinked C-Firewall from contoso.com/Lab", await TitleAfter("/link", new { link.gpo, link.target, remove = true }));

        Assert.Equal("Blocked inheritance on contoso.com/Lab", await TitleAfter("/block", new { link.target, blocked = true }));
        Assert.Equal("Removed the inheritance block on contoso.com/Lab", await TitleAfter("/block", new { link.target, blocked = false }));

        const string Status = "Set the GPO status of C-Firewall to ";
        Assert.Equal(Status + "Enabled", await TitleAfter($"/{Firewall}/status", new { computer = true, user = true }));
        Assert.Equal(Status + "User configuration settings disabled", await TitleAfter($"/{Firewall}/status", new
        {
            computer = true,
            user = false,
        }));
        Assert.Equal(Status + "Computer configuration settings disabled", await TitleAfter($"/{Firewall}/status", new
        {
            computer = false,
            user = true,
        }));
        Assert.Equal(Status + "All settings disabled", await TitleAfter($"/{Firewall}/status", new { computer = false, user = false }));

        Assert.Equal("Renamed the GPO C-Firewall to C-Edge", await TitleAfter($"/{Firewall}/rename", new { name = " C-Edge " }));
        Assert.Equal("Created the GPO C-Copy as a copy of C-Firewall", await TitleAfter("", new { name = "C-Copy", from = Firewall }));
        Assert.Equal(@"Removed CONTOSO\Staff from security filtering on C-Firewall", await TitleAfter($"/{Firewall}/apply", new
        {
            trustee = @"CONTOSO\Staff",
            apply = false,
        }));
        Assert.Equal("Backed up 2 GPOs", await TitleAfter("/backup-all", new { }));
        Assert.Equal("Deleted the GPO C-Firewall and its links. A backup was created first", await TitleAfter($"/{Firewall}/delete", new
        {
        }));
        Assert.Equal("Created the WMI filter Laptops", await TitleAfter("/wmi-filters", new
        {
            name = "Laptops",
            query = "SELECT * FROM Win32_Battery",
        }));
    }

    [Fact]
    public async Task Without_a_service_account_the_activity_log_still_names_the_OU()
    {
        var page = await App.SignedIn();
        tools.AsComputer = (_, _, _) => Task.FromResult<ILdap?>(ad);
        tools.ComputerDomain = () => "contoso.com";
        tools.ReadHere(true, "admin");

        var asked = await page.PostAsJsonAsync("/api/gpo/block", new { target = Lab, blocked = true });
        await Post(page, "/api/gpo/block", new { target = Lab, blocked = true, username = "acole", password = "right" });

        Assert.True((await asked.Refusal()).Is("login"));
        Assert.Equal("Blocked inheritance on contoso.com/Lab", LastEntry().Title);
    }

    [Fact]
    public async Task The_report_is_a_file_named_after_the_GPO()
    {
        await Connect();
        gpmc.Xml = "<html></html>";
        var page = await App.SignedIn();

        var report = await page.GetAsync($"/api/gpo/{Drives}/report");

        Assert.Equal("U-Drives-Maps.html", report.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("<html></html>", await report.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, await page.GetAsync("/api/gpo/not-an-id/report").Status());
        Assert.Equal(HttpStatusCode.NotFound, await page.GetAsync($"/api/gpo/{Drives.Replace('2', '9')}").Status());
    }
}
