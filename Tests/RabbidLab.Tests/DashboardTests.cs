using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

/// <summary>Overview as each person arranged it (Dashboard.cs), and what its parts read: the servers, the certificates, the next jobs and the accounts.</summary>
public sealed class DashboardTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-dashboard-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public DashboardTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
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
            // Left for the temp folder's own cleanup.
        }
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static JsonElement Board(JsonElement all, string id = "me") => all.GetProperty("boards").EnumerateArray().Single(b => b.GetProperty("id").GetString() == id);

    private static string Names(JsonElement all, string column, string id = "me") => string.Join(" ", Board(all, id).GetProperty("layout").GetProperty(column).EnumerateArray().Select(x => x.GetString()));

    private static async Task<JsonElement> Overview(HttpClient who) => await who.GetFromJsonAsync<JsonElement>("/api/me/dashboard");

    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        return admin;
    }

    private async Task<HttpClient> With(HttpClient admin, string name, params string[] permissions)
    {
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = $"{name}s", color = "#5FD4A0", permissions })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = name, password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();
        return await app.SignedIn(name, "user password");
    }

    [Fact]
    public async Task Each_person_has_their_own_overview_and_it_is_kept()
    {
        var admin = await Admin();
        var other = await With(admin, "helpdesk", "ad.view");
        Assert.Equal(JsonValueKind.Null, Board(await Overview(admin)).GetProperty("layout").ValueKind);

        await Json(await admin.PostAsJsonAsync("/api/me/dashboard", new { left = new[] { "links", "run" }, mid = new[] { "pcs" }, right = Array.Empty<string>() }));
        await Json(await admin.PostAsJsonAsync("/api/me/dashboard/note", new { text = "Call the ISP" }));
        var kept = await admin.GetFromJsonAsync<JsonElement>("/api/me/dashboard");
        var theirs = await other.GetFromJsonAsync<JsonElement>("/api/me/dashboard");

        Assert.Equal(("links run", "pcs", ""), (Names(kept, "left"), Names(kept, "mid"), Names(kept, "right")));
        Assert.Equal("Call the ISP", kept.GetProperty("note").GetString());
        Assert.Equal(JsonValueKind.Null, Board(theirs).GetProperty("layout").ValueKind);
        Assert.Equal("", theirs.GetProperty("note").GetString());

        // Moving parts leaves the note alone, and everything can be taken off.
        await Json(await admin.PostAsJsonAsync("/api/me/dashboard", new { left = Array.Empty<string>(), mid = Array.Empty<string>(), right = Array.Empty<string>() }));
        var empty = await Overview(admin);
        Assert.Equal(("", "Call the ISP"), (Names(empty, "mid"), empty.GetProperty("note").GetString()));
    }

    [Fact]
    public async Task A_part_that_is_not_one_or_is_in_two_places_is_refused_and_so_is_a_long_note()
    {
        var admin = await Admin();
        var unknown = await admin.PostAsJsonAsync("/api/me/dashboard", new { mid = new[] { "pcs", "<b>" } });
        var twice = await admin.PostAsJsonAsync("/api/me/dashboard", new { left = new[] { "pcs" }, mid = new[] { "pcs" } });
        var nothing = await admin.PostAsJsonAsync("/api/me/dashboard", new { mid = new string?[] { null } });
        var note = await admin.PostAsJsonAsync("/api/me/dashboard/note", new { text = new string('x', Dashboards.LongestNote + 1) });

        Assert.All([unknown, twice, nothing, note], r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));
        Assert.Contains("5000 characters", await note.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, Board(await Overview(admin)).GetProperty("layout").ValueKind);
    }

    [Fact]
    public async Task A_named_dashboard_can_be_shared_and_only_the_person_who_made_it_changes_it()
    {
        var admin = await Admin();
        var maker = await With(admin, "maker", "ad.view");
        var other = await With(admin, "other", "ad.view");
        string[] none = [];
        var id = (await Json(await maker.PostAsJsonAsync("/api/me/dashboard", new { id = "new", name = "Servers", left = none, mid = new[] { "links" }, right = none }))).GetProperty("id").GetString()!;
        Assert.DoesNotContain(id, (await Overview(other)).ToString()); // not shared yet

        await Json(await maker.PostAsJsonAsync("/api/me/dashboard", new { id, name = "Servers", open = true, mid = new[] { "links", "note" } }));
        await Json(await other.PostAsJsonAsync("/api/me/dashboard/shown", new { id }));
        var seen = await Overview(other);
        Assert.Equal(("links note", "maker", false, id), (Names(seen, "mid", id), Board(seen, id).GetProperty("by").GetString(), Board(seen, id).GetProperty("edit").GetBoolean(), seen.GetProperty("shown").GetString()));

        // Not by someone else, an administrator included, and not twice under one name.
        foreach (var who in new[] { other, admin })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await who.PostAsJsonAsync("/api/me/dashboard", new { id, name = "Mine now", mid = none })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await who.PostAsJsonAsync($"/api/me/dashboard/{id}/delete", new { })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await maker.PostAsJsonAsync("/api/me/dashboard", new { id = "new", name = "servers", mid = none })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await maker.PostAsJsonAsync("/api/me/dashboard", new { id = "new", name = " ", mid = none })).StatusCode);

        // Deleted: whoever used it is back on their own.
        await Json(await maker.PostAsJsonAsync($"/api/me/dashboard/{id}/delete", new { }));
        Assert.Equal("me", (await Overview(other)).GetProperty("shown").GetString());
    }

    [Fact]
    public async Task Changing_it_needs_the_page_header_and_a_sign_in()
    {
        var admin = await Admin();
        admin.DefaultRequestHeaders.Remove("X-Rabbid-Lab");
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/me/dashboard", new { mid = new[] { "pcs" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/me/dashboard/note", new { text = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/api/me/dashboard")).StatusCode);
    }

    [Fact]
    public async Task Each_part_reads_only_what_the_person_may_see()
    {
        var admin = await Admin();
        var ad = await With(admin, "accounts", "ad.view");
        var seats = await With(admin, "desk", "seats.view");
        string[] all = ["/api/dashboard/servers", "/api/dashboard/certificates", "/api/queue/next", "/api/ad/help", "/api/dashboard/requests", "/api/ad/audit/newest"];

        async Task<string> Allowed(HttpClient who) => string.Join(" ", (await Task.WhenAll(all.Select(async a => (a, (await who.GetAsync(a)).StatusCode)))).Where(x => x.StatusCode != HttpStatusCode.Forbidden).Select(x => x.a.Split('/')[^1]));

        Assert.DoesNotContain("servers", await Allowed(ad));
        Assert.Contains("help", await Allowed(ad));
        Assert.DoesNotContain("help", await Allowed(seats));
        Assert.Contains("servers", await Allowed(seats));
        Assert.Contains("newest", await Allowed(ad));
        Assert.DoesNotContain("requests", await Allowed(ad));
        Assert.Contains("requests", await Allowed(seats));
        Assert.DoesNotContain("newest", await Allowed(seats));
    }

    [Fact]
    public void Every_page_of_the_sidebar_has_a_part_and_every_part_is_drawn()
    {
        var web = Path.Combine(ReleaseKeyTests.Root(), "Src", "RabbidLab.Server", "wwwroot");
        var pages = Regex.Matches(File.ReadAllText(Path.Combine(web, "index.html")), "<a href=\"#[^\"]*\" data-page=\"([\\w-]+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.True(pages.Count > 20);
        // A new page: give it a part (R.homePart at the end of its script) and name it in Dashboards.Pages.
        Assert.All(pages, p => Assert.NotEmpty(Dashboards.Pages.GetValueOrDefault(p, [])));
        Assert.Empty(Dashboards.Pages.Keys.Except(pages));

        var scripts = Directory.GetFiles(Path.Combine(web, "Assets"), "*.js").ToDictionary(f => Path.GetFileName(f), File.ReadAllText);
        var drawn = scripts.Values.SelectMany(s => Regex.Matches(s, @"\bhomePart\('(\w+)'").Select(m => m.Groups[1].Value))
            .Concat(Regex.Matches(scripts["home.js"] + scripts["home-parts.js"], @"(?m)^ +(?:parts\.)?(\w+)(?:: | = )\{\s*title: ").Select(m => m.Groups[1].Value)).ToList();
        Assert.Equal(Dashboards.Parts.Order(), drawn.Order());
    }

    [Fact]
    public async Task A_help_request_shows_with_what_was_asked_and_only_for_the_computers_a_person_sees()
    {
        var admin = await Admin();
        var (id, shop) = await Computer("SHOP-1", "Windows 11 Pro");
        await Computer("SHOP-2", "Windows 11 Pro");
        await shop.PostAsJsonAsync("/api/clients/help", new { title = "The printer is stuck" }); // there is no mail server here, so it is kept as not sent

        var asked = Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/dashboard/requests")).EnumerateArray());
        Assert.Equal((id, "SHOP-1", false), (asked.GetProperty("client").GetString(), asked.GetProperty("computer").GetString(), asked.GetProperty("sent").GetBoolean()));
        Assert.StartsWith("The printer is stuck. ", asked.GetProperty("text").GetString());

        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Servers only", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Servers only", color = "#5FD4A0", permissions = new[] { "seats.view" }, levels = new Dictionary<string, int> { ["workstations"] = 0 }, newGroups = 0 })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "servers", password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();
        Assert.Empty((await (await app.SignedIn("servers", "user password")).GetFromJsonAsync<JsonElement>("/api/dashboard/requests")).EnumerateArray());
    }

    [Fact]
    public void How_busy_a_processor_is_goes_by_how_long_it_sat_idle()
    {
        var second = Stopwatch.Frequency;
        Assert.Equal(75, ServerLoads.Busy((second, 0), (second * 11, 1e7 * 10), 4)); // 10 s on 4 cores is 40 s, idle for 10 of them
        Assert.Equal(0, ServerLoads.Busy((second, 0), (second * 2, 5e7), 4)); // a clock a little off never reads below 0
        Assert.Null(ServerLoads.Busy(null, (second, 0), 4));
        Assert.Null(ServerLoads.Busy((second, 0), (second * 2, 0), 0));
    }

    [Fact]
    public async Task Servers_say_how_busy_they_are_and_workstations_are_not_asked()
    {
        var admin = await Admin();
        var (server, serverClient) = await Computer("FS01", "Windows Server 2022 Standard");
        var (desk, _) = await Computer("ACCT-01", "Windows 11 Pro");
        using var stop = new CancellationTokenSource();
        var answering = Answer(serverClient, stop.Token);
        var commands = app.Services.GetRequiredService<ClientCommands>();
        for (var i = 0; i < 300 && !commands.Listening(server); i++)
        {
            await Task.Delay(10);
        }

        JsonElement loads = default;
        for (var i = 0; i < 5 && (loads.ValueKind == JsonValueKind.Undefined || !loads.TryGetProperty(server, out _)); i++)
        {
            loads = await admin.GetFromJsonAsync<JsonElement>("/api/dashboard/servers");
        }
        stop.Cancel();
        await answering;

        Assert.Equal(75, loads.GetProperty(server).GetProperty("memory").GetInt32());
        Assert.InRange(loads.GetProperty(server).GetProperty("cpu").GetInt32(), 90, 100); // the idle process never got any time
        Assert.False(loads.TryGetProperty(desk, out _));
    }

    private async Task<(string Id, HttpClient Client)> Computer(string computer, string os)
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.597" }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{j.GetProperty("id").GetString()}:{j.GetProperty("secret").GetString()}");
        return (j.GetProperty("id").GetString()!, client);
    }

    // Answers each reading as a server's client would, until the test is done.
    private static async Task Answer(HttpClient client, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var r = await client.PostAsync("/api/clients/next", null, stop);
                if (r.StatusCode != HttpStatusCode.OK)
                {
                    continue;
                }
                var order = await r.Content.ReadFromJsonAsync<JsonElement>(stop);
                var query = order.GetProperty("query").GetString()!;
                var (columns, row) = query.Contains("NumberOfLogicalProcessors") ? (new[] { "NumberOfLogicalProcessors" }, new[] { "4" })
                    : query.Contains("KernelModeTime") ? (new[] { "KernelModeTime" }, new[] { "5000000" })
                    : (new[] { "TotalVisibleMemorySize", "FreePhysicalMemory" }, new[] { "16000", "4000" });
                (await client.PostAsJsonAsync("/api/clients/done", new { id = order.GetProperty("id").GetString(), ok = true, columns, kinds = columns.Select(_ => "number"), rows = new[] { row }, more = false }, stop)).EnsureSuccessStatusCode();
            }
        }
        catch (OperationCanceledException)
        {
            // The test is done.
        }
    }

    [Fact]
    public async Task The_next_jobs_come_soonest_first_and_only_the_ones_that_run_by_themselves()
    {
        var admin = await Admin();
        await Computer("SHOP-1", "Windows 11 Pro");
        object[] steps = [new { kind = "gpupdate" }];
        var now = app.Clock.GetLocalNow();
        foreach (var (name, days) in new[] { ("In five days", 5), ("In two days", 2) })
        {
            await Json(await admin.PostAsJsonAsync("/api/jobs", new { name, steps, all = true, when = "once", at = "02:00", date = now.AddDays(days).ToString("yyyy-MM-dd") }));
        }
        await Json(await admin.PostAsJsonAsync("/api/jobs", new { name = "By hand", steps, all = true, when = "hand" }));

        var rows = (await admin.GetFromJsonAsync<JsonElement>("/api/queue/next")).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(["In two days", "In five days"], rows.Select(r => r.GetProperty("name").GetString()));
    }

    [Fact]
    public void A_certificate_a_sensor_read_is_kept_with_who_issued_it()
    {
        using var key = RSA.Create(2048);
        var now = DateTime.UtcNow;
        using var cert = new CertificateRequest("CN=vpn.contoso.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(now.AddDays(-1), now.AddDays(9.5));
        SiteCerts.Keep("dashboard-test.contoso.com", 8443, cert);

        Assert.Equal(new LinkCert(9, true, "vpn.contoso.com"), SiteCerts.Of("dashboard-test.contoso.com", 8443, now));
        Assert.Null(SiteCerts.Of("dashboard-test.contoso.com", 443, now));
    }
}
