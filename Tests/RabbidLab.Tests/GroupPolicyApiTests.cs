using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>the Group Policy endpoints: who may, when a domain admin is asked for, and what the activity log says</summary>
public sealed class GroupPolicyApiTests : IDisposable
{
    private const string Domain = "DC=amw,DC=com";
    private const string Lab = "OU=Lab," + Domain;
    private const string Policies = "CN=Policies,CN=System," + Domain;
    private const string Firewall = "{AAAAAAAA-0000-0000-0000-000000000001}";
    private const string Drives = "{AAAAAAAA-0000-0000-0000-000000000002}";

    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-gpoapi-" + Guid.NewGuid().ToString("N"));
    private readonly FakeLdap ad = new();
    private readonly FakeGpmc gpmc = new();
    private readonly TestApp app;
    private readonly DirectoryTools tools;

    public GroupPolicyApiTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data) { Ldap = ad };
        tools = app.Services.GetRequiredService<DirectoryTools>();
        tools.Gpmc = gpmc;
        AddGpo(Firewall, "C-Firewall");
        AddGpo(Drives, "U-Drives/Maps");
    }

    public void Dispose()
    {
        app.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // still open somewhere, the temp folder gets cleaned anyway
        }
    }

    private void AddGpo(string id, string name) =>
        ad.Add($"CN={id},{Policies}", ("objectClass", "groupPolicyContainer"), ("cn", id), ("displayName", name), ("flags", "0"), ("versionNumber", "1"));

    private Task Connect() =>
        tools.Connect(new SetupForm("amw.com", "svc-existing", "right", Existing: true, null, null, Domain), "admin", CancellationToken.None);

    private ActivityEntry LastEntry() => app.Services.GetRequiredService<ActivityLog>().Recent(1).Single();

    private static async Task<JsonElement> Post(HttpClient page, string path, object form)
    {
        var answer = await page.PostAsJsonAsync(path, form);
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        var text = await answer.Content.ReadAsStringAsync();
        return text.Length > 0 ? JsonSerializer.Deserialize<JsonElement>(text) : default;
    }

    private async Task<HttpClient> SignInWith(HttpClient admin, string name, params string[] permissions)
    {
        var look = new { name = $"{name}s", color = "#5FD4A0" };
        var role = (await Post(admin, "/api/roles", look)).GetProperty("id").GetString()!;
        await Post(admin, $"/api/roles/{role}", new { look.name, look.color, tier = 1, permissions, levels = TestApp.Everywhere });
        app.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        await Post(admin, $"/api/roles/{role}/members", new { kind = "local", name });

        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(page, $"{name} password");
        return page;
    }

    [Fact]
    public async Task Each_change_needs_its_own_permission()
    {
        await Connect();
        var admin = await app.SignedIn();
        var viewer = await SignInWith(admin, "viewer", Permissions.GpoView);
        var linker = await SignInWith(admin, "linker", Permissions.GpoView, Permissions.GpoLink);
        var link = new { gpo = Firewall, target = Lab, add = true };

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/gpo")).StatusCode);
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
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/gpo{change}", link)).StatusCode);
        }

        Assert.Empty(ad.Mods);
        Assert.Empty(gpmc.Calls);

        Assert.Equal(HttpStatusCode.OK, (await linker.PostAsJsonAsync("/api/gpo/link", link)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await linker.PostAsJsonAsync($"/api/gpo/{Firewall}/delete", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await linker.GetAsync("/api/gpo/client/computers")).StatusCode);
    }

    [Fact]
    public async Task A_change_needs_a_confirmed_session()
    {
        await Connect();
        var page = await app.SignedIn(confirmed: false);

        var refused = await page.PostAsJsonAsync("/api/gpo/block", new { target = Lab, blocked = true });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True((await refused.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("confirm", out _));
        Assert.Empty(ad.Mods);
    }

    [Fact]
    public async Task The_page_is_told_to_ask_for_a_domain_admin()
    {
        await Connect();
        var page = await app.SignedIn();
        gpmc.Deny = true;

        var refused = await page.PostAsJsonAsync("/api/gpo", new { name = "C-New" });
        var answer = await refused.Content.ReadFromJsonAsync<JsonElement>();
        var tried = await page.PostAsJsonAsync("/api/gpo", new { name = "C-New", username = "awiles", password = "right" });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True(answer.GetProperty("login").GetBoolean());
        Assert.Contains("svc-existing does not have permission", answer.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, tried.StatusCode);
        Assert.False((await tried.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("login", out _));
    }

    [Fact]
    public async Task The_activity_log_says_what_changed()
    {
        await Connect();
        var page = await app.SignedIn();

        async Task<string> TitleAfter(string path, object form)
        {
            await Post(page, $"/api/gpo{path}", form);
            return LastEntry().Title;
        }

        var link = new { gpo = Firewall, target = Lab };
        Assert.Equal("Linked C-Firewall to amw.com/Lab (enforced)", await TitleAfter("/link", new { link.gpo, link.target, add = true, enforced = true }));

        // the fake only writes changes down
        ad.Rows.Find(row => row.Dn == Lab)!.Values["gPLink"] = [$"[{GpoLinks.PathOf(Firewall, Domain)};0]"];
        Assert.Equal("Changed the link order of C-Firewall on amw.com/Lab to 1", await TitleAfter("/link", new { link.gpo, link.target, order = 1 }));
        Assert.Equal("Disabled the link of C-Firewall on amw.com/Lab", await TitleAfter("/link", new { link.gpo, link.target, enabled = false }));
        Assert.Equal("Set the link of C-Firewall on amw.com/Lab to not enforced", await TitleAfter("/link", new { link.gpo, link.target, enforced = false }));
        Assert.Equal("Unlinked C-Firewall from amw.com/Lab", await TitleAfter("/link", new { link.gpo, link.target, remove = true }));

        Assert.Equal("Blocked inheritance on amw.com/Lab", await TitleAfter("/block", new { link.target, blocked = true }));
        Assert.Equal("Removed the inheritance block on amw.com/Lab", await TitleAfter("/block", new { link.target, blocked = false }));

        const string Status = "Set the GPO status of C-Firewall to ";
        Assert.Equal(Status + "Enabled", await TitleAfter($"/{Firewall}/status", new { computer = true, user = true }));
        Assert.Equal(Status + "User configuration settings disabled", await TitleAfter($"/{Firewall}/status", new { computer = true, user = false }));
        Assert.Equal(Status + "Computer configuration settings disabled", await TitleAfter($"/{Firewall}/status", new { computer = false, user = true }));
        Assert.Equal(Status + "All settings disabled", await TitleAfter($"/{Firewall}/status", new { computer = false, user = false }));

        Assert.Equal("Renamed the GPO C-Firewall to C-Edge", await TitleAfter($"/{Firewall}/rename", new { name = " C-Edge " }));
        Assert.Equal("Created the GPO C-Copy as a copy of C-Firewall", await TitleAfter("", new { name = "C-Copy", from = Firewall }));
        Assert.Equal(@"Removed AMW\Staff from security filtering on C-Firewall", await TitleAfter($"/{Firewall}/apply", new { trustee = @"AMW\Staff", apply = false }));
        Assert.Equal("Backed up 2 GPOs", await TitleAfter("/backup-all", new { }));
        Assert.Equal("Deleted the GPO C-Firewall and its links. A backup was created first", await TitleAfter($"/{Firewall}/delete", new { }));
        Assert.Equal("Created the WMI filter Laptops", await TitleAfter("/wmi-filters", new { name = "Laptops", query = "SELECT * FROM Win32_Battery" }));
    }

    [Fact]
    public async Task Without_a_service_account_the_activity_log_still_names_the_OU()
    {
        var page = await app.SignedIn();
        tools.AsComputer = (_, _, _) => Task.FromResult<ILdap?>(ad);
        tools.ComputerDomain = () => "amw.com";
        tools.ReadHere(true, "admin");

        var asked = await page.PostAsJsonAsync("/api/gpo/block", new { target = Lab, blocked = true });
        await Post(page, "/api/gpo/block", new { target = Lab, blocked = true, username = "awiles", password = "right" });

        Assert.True((await asked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("login").GetBoolean());
        Assert.Equal("Blocked inheritance on amw.com/Lab", LastEntry().Title);
    }

    [Fact]
    public async Task The_report_is_a_file_named_after_the_GPO()
    {
        await Connect();
        gpmc.Xml = "<html></html>";
        var page = await app.SignedIn();

        var report = await page.GetAsync($"/api/gpo/{Drives}/report");

        Assert.Equal("U-Drives-Maps.html", report.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal("<html></html>", await report.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await page.GetAsync("/api/gpo/not-an-id/report")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await page.GetAsync($"/api/gpo/{Drives.Replace('2', '9')}")).StatusCode);
    }
}
