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

/// <summary>Overview as each person arranged it, and what its parts read: servers, certificates, help requests and the next jobs</summary>
public sealed class DashboardTests : IDisposable
{
    private const string Boards = "/api/me/dashboard";
    private static readonly string[] None = [];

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
            // the temp folder is cleaned up anyway
        }
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Post(HttpClient person, string url, object body)
    {
        var response = await person.PostAsJsonAsync(url, body);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<HttpStatusCode> StatusOf(Task<HttpResponseMessage> request) => (await request).StatusCode;

    private static Task<JsonElement> Overview(HttpClient person) => person.GetFromJsonAsync<JsonElement>(Boards);

    private static async Task<List<JsonElement>> List(HttpClient person, string url) =>
        [.. (await person.GetFromJsonAsync<JsonElement>(url)).EnumerateArray()];

    private static JsonElement Board(JsonElement overview, string id = "me") =>
        overview.GetProperty("boards").EnumerateArray().Single(board => board.GetProperty("id").GetString() == id);

    private static JsonValueKind LayoutKind(JsonElement overview) => Board(overview).GetProperty("layout").ValueKind;

    private static string Parts(JsonElement overview, string column, string id = "me")
    {
        var parts = Board(overview, id).GetProperty("layout").GetProperty(column).EnumerateArray();
        return string.Join(" ", parts.Select(part => part.GetString()));
    }

    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        await Post(admin, "/api/clients/settings", new { approve = false });
        await TestApp.Confirm(admin, "correct horse");
        return admin;
    }

    private Task<HttpClient> With(HttpClient admin, string name, params string[] permissions) => InRole(admin, name, new
    {
        name = $"{name}s",
        color = "#5FD4A0",
        permissions,
    });

    private async Task<HttpClient> InRole(HttpClient admin, string name, object role)
    {
        var created = await Json(await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }));
        var id = created.GetProperty("id").GetString()!;
        await Post(admin, $"/api/roles/{id}", role);
        await Post(admin, "/api/accounts", new { username = name, password = "user password", roles = new[] { id } });
        return await app.SignedIn(name, "user password");
    }

    private async Task<(string Id, HttpClient Client)> Computer(string computer, string os)
    {
        var joined = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.597" }));
        var id = joined.GetProperty("id").GetString()!;
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "RabbidLab-Client", $"{id}:{joined.GetProperty("secret").GetString()}");
        return (id, client);
    }

    // --- dashboards ---
    [Fact]
    public async Task Each_person_has_their_own_overview_and_it_is_kept()
    {
        var admin = await Admin();
        var other = await With(admin, "helpdesk", "ad.view");
        Assert.Equal(JsonValueKind.Null, LayoutKind(await Overview(admin)));

        await Post(admin, Boards, new { left = new[] { "links", "run" }, mid = new[] { "pcs" }, right = None });
        await Post(admin, $"{Boards}/note", new { text = "Call the ISP" });
        var kept = await Overview(admin);
        var theirs = await Overview(other);

        Assert.Equal("links run", Parts(kept, "left"));
        Assert.Equal("pcs", Parts(kept, "mid"));
        Assert.Equal("", Parts(kept, "right"));
        Assert.Equal("Call the ISP", kept.GetProperty("note").GetString());
        Assert.Equal(JsonValueKind.Null, LayoutKind(theirs));
        Assert.Equal("", theirs.GetProperty("note").GetString());

        // everything can be taken off, and the note stays
        await Post(admin, Boards, new { left = None, mid = None, right = None });
        var empty = await Overview(admin);
        Assert.Equal("", Parts(empty, "mid"));
        Assert.Equal("Call the ISP", empty.GetProperty("note").GetString());
    }

    [Fact]
    public async Task A_part_that_is_not_one_or_is_in_two_places_is_refused_and_so_is_a_long_note()
    {
        var admin = await Admin();
        var unknown = await admin.PostAsJsonAsync(Boards, new { mid = new[] { "pcs", "<b>" } });
        var twice = await admin.PostAsJsonAsync(Boards, new { left = new[] { "pcs" }, mid = new[] { "pcs" } });
        var nothing = await admin.PostAsJsonAsync(Boards, new { mid = new string?[] { null } });
        var note = await admin.PostAsJsonAsync($"{Boards}/note", new { text = new string('x', Dashboards.LongestNote + 1) });

        Assert.All([unknown, twice, nothing, note], response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.Contains("5000 characters", await note.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, LayoutKind(await Overview(admin)));
    }

    [Fact]
    public async Task A_named_dashboard_can_be_shared_and_only_the_person_who_made_it_changes_it()
    {
        var admin = await Admin();
        var maker = await With(admin, "maker", "ad.view");
        var other = await With(admin, "other", "ad.view");

        var created = await Json(await maker.PostAsJsonAsync(Boards, new { id = "new", name = "Servers", mid = new[] { "links" } }));
        var id = created.GetProperty("id").GetString()!;
        Assert.DoesNotContain(id, (await Overview(other)).ToString());

        await Post(maker, Boards, new { id, name = "Servers", open = true, mid = new[] { "links", "note" } });
        await Post(other, $"{Boards}/shown", new { id });
        var seen = await Overview(other);
        Assert.Equal("links note", Parts(seen, "mid", id));
        Assert.Equal("maker", Board(seen, id).GetProperty("by").GetString());
        Assert.False(Board(seen, id).GetProperty("edit").GetBoolean());
        Assert.Equal(id, seen.GetProperty("shown").GetString());

        // administrators can't either
        foreach (var person in new[] { other, admin })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusOf(person.PostAsJsonAsync(Boards, new { id, name = "Mine", mid = None })));
            Assert.Equal(HttpStatusCode.BadRequest, await StatusOf(person.PostAsJsonAsync($"{Boards}/{id}/delete", new { })));
        }

        foreach (var name in new[] { "servers", " " })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await StatusOf(maker.PostAsJsonAsync(Boards, new { id = "new", name, mid = None })));
        }

        // whoever had it open is back on their own
        await Post(maker, $"{Boards}/{id}/delete", new { });
        Assert.Equal("me", (await Overview(other)).GetProperty("shown").GetString());
    }

    [Fact]
    public async Task Changing_it_needs_the_page_header_and_a_sign_in()
    {
        var admin = await Admin();
        admin.DefaultRequestHeaders.Remove("X-Rabbid-Lab");

        Assert.Equal(HttpStatusCode.Forbidden, await StatusOf(admin.PostAsJsonAsync(Boards, new { mid = new[] { "pcs" } })));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusOf(admin.PostAsJsonAsync($"{Boards}/note", new { text = "x" })));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusOf(app.CreateClient().GetAsync(Boards)));
    }

    [Fact]
    public async Task A_saved_file_opens_the_same()
    {
        await File.WriteAllTextAsync(Path.Combine(data, "dashboards.json"), """
            {
              "people": {
                "local:admin": {
                  "note": "Call the ISP",
                  "shown": "0123456789abcdef",
                  "left": ["note"],
                  "mid": ["pcs", "links"],
                  "right": ["servers"]
                }
              },
              "named": [
                {
                  "id": "0123456789abcdef",
                  "name": "Servers",
                  "owner": "local:admin",
                  "by": "admin",
                  "open": true,
                  "left": [],
                  "mid": ["servers"],
                  "right": []
                }
              ]
            }
            """);

        var overview = await Overview(await Admin());

        Assert.Equal("note", Parts(overview, "left"));
        Assert.Equal("pcs links", Parts(overview, "mid"));
        Assert.Equal("servers", Parts(overview, "right"));
        Assert.Equal("Call the ISP", overview.GetProperty("note").GetString());
        Assert.Equal("0123456789abcdef", overview.GetProperty("shown").GetString());
        Assert.Equal("servers", Parts(overview, "mid", "0123456789abcdef"));
    }

    // --- the parts ---
    [Fact]
    public async Task Each_part_reads_only_what_the_person_may_see()
    {
        var admin = await Admin();
        var accounts = await With(admin, "accounts", "ad.view");
        var desk = await With(admin, "desk", "seats.view");

        await AssertReads("/api/dashboard/servers", accounts, desk);
        await AssertReads("/api/dashboard/requests", accounts, desk);
        await AssertReads("/api/ad/help", desk, accounts);
        await AssertReads("/api/ad/audit/newest", desk, accounts);

        static async Task AssertReads(string url, HttpClient refused, HttpClient allowed)
        {
            Assert.Equal(HttpStatusCode.Forbidden, await StatusOf(refused.GetAsync(url)));
            Assert.NotEqual(HttpStatusCode.Forbidden, await StatusOf(allowed.GetAsync(url)));
        }
    }

    [Fact]
    public void Every_page_of_the_sidebar_has_a_part_and_every_part_is_drawn()
    {
        var web = Path.Combine(ReleaseKeyTests.Root(), "Src", "RabbidLab.Server", "wwwroot");
        var index = File.ReadAllText(Path.Combine(web, "index.html"));
        var pages = Regex.Matches(index, "<a href=\"#[^\"]*\" data-page=\"([\\w-]+)\"").Select(match => match.Groups[1].Value).ToHashSet();
        Assert.True(pages.Count > 20);

        // a new page gets a part with R.homePart at the end of its script, and its name in Dashboards.Pages
        Assert.All(pages, page => Assert.NotEmpty(Dashboards.Pages.GetValueOrDefault(page, [])));
        Assert.Empty(Dashboards.Pages.Keys.Except(pages));

        var drawn = Directory.GetFiles(Path.Combine(web, "Assets"), "*.js")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"\bhomePart\('(\w+)'|\bO\.parts\.(\w+) = \{"))
            .Select(match => match.Groups[1].Value + match.Groups[2].Value);
        Assert.Equal(Dashboards.Parts.Order(), drawn.Order());
    }

    [Fact]
    public async Task A_help_request_shows_with_what_was_asked_and_only_for_the_computers_a_person_sees()
    {
        var admin = await Admin();
        var (id, shop) = await Computer("SHOP-1", "Windows 11 Pro");
        var (_, other) = await Computer("SHOP-2", "Windows 11 Pro");
        // no mail server here, so it's kept as not sent
        await shop.PostAsJsonAsync("/api/clients/help", new { title = "The printer is stuck" });

        var request = Assert.Single(await List(admin, "/api/dashboard/requests"));
        Assert.Equal(id, request.GetProperty("client").GetString());
        Assert.Equal("SHOP-1", request.GetProperty("computer").GetString());
        Assert.False(request.GetProperty("sent").GetBoolean());
        Assert.StartsWith("The printer is stuck. ", request.GetProperty("text").GetString());

        // one that comes in later is there too
        await other.PostAsJsonAsync("/api/clients/help", new { title = "The screen is black" });
        Assert.Equal(2, (await List(admin, "/api/dashboard/requests")).Count);

        var servers = await InRole(admin, "server", new
        {
            name = "Servers only",
            color = "#5FD4A0",
            permissions = new[] { "seats.view" },
            levels = new Dictionary<string, int> { ["workstations"] = 0 },
            newGroups = 0,
        });
        Assert.Empty(await List(servers, "/api/dashboard/requests"));
    }

    [Fact]
    public void How_busy_a_processor_is_goes_by_how_long_it_sat_idle()
    {
        var second = Stopwatch.Frequency;

        // 10 s on 4 cores is 40 s, and it was idle for 10 of them
        Assert.Equal(75, ServerLoads.Busy((second, 0), (second * 11, 1e7 * 10), 4));
        // idle for longer than there was, the two clocks aren't the same one
        Assert.Equal(0, ServerLoads.Busy((second, 0), (second * 2, 5e7), 4));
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
        for (var tries = 0; tries < 300 && !commands.Listening(server); tries++)
        {
            await Task.Delay(10);
        }

        var loads = await admin.GetFromJsonAsync<JsonElement>("/api/dashboard/servers");
        for (var tries = 0; tries < 5 && !loads.TryGetProperty(server, out _); tries++)
        {
            loads = await admin.GetFromJsonAsync<JsonElement>("/api/dashboard/servers");
        }
        await stop.CancelAsync();
        await answering;

        Assert.Equal(75, loads.GetProperty(server).GetProperty("memory").GetInt32());
        // Answer always gives the same idle time, so it was never idle
        Assert.InRange(loads.GetProperty(server).GetProperty("cpu").GetInt32(), 90, 100);
        Assert.False(loads.TryGetProperty(desk, out _));
    }

    // answers every question the way a server's client does
    private static async Task Answer(HttpClient client, CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var next = await client.PostAsync("/api/clients/next", null, stop);
                if (next.StatusCode != HttpStatusCode.OK)
                {
                    continue;
                }

                var order = await next.Content.ReadFromJsonAsync<JsonElement>(stop);
                var (columns, row) = AnswerTo(order.GetProperty("query").GetString()!);
                await Post(client, "/api/clients/done", new
                {
                    id = order.GetProperty("id").GetString(),
                    ok = true,
                    columns,
                    kinds = columns.Select(_ => "number"),
                    rows = new[] { row },
                    more = false,
                });
            }
        }
        catch (OperationCanceledException)
        {
            // the test is done
        }
    }

    private static (string[] Columns, string[] Row) AnswerTo(string query)
    {
        if (query.Contains("NumberOfLogicalProcessors"))
        {
            return (["NumberOfLogicalProcessors"], ["4"]);
        }
        if (query.Contains("KernelModeTime"))
        {
            return (["KernelModeTime"], ["5000000"]);
        }
        return (["TotalVisibleMemorySize", "FreePhysicalMemory"], ["16000", "4000"]);
    }

    [Fact]
    public async Task The_next_jobs_come_soonest_first_and_only_the_ones_that_run_by_themselves()
    {
        var admin = await Admin();
        await Computer("SHOP-1", "Windows 11 Pro");
        object[] steps = [new { kind = "gpupdate" }];
        var today = app.Clock.GetLocalNow();

        foreach (var (name, days) in new[] { ("In five days", 5), ("In two days", 2) })
        {
            var date = today.AddDays(days).ToString("yyyy-MM-dd");
            await Post(admin, "/api/jobs", new { name, steps, all = true, when = "once", at = "02:00", date });
        }
        await Post(admin, "/api/jobs", new { name = "By hand", steps, all = true, when = "hand" });

        var next = await admin.GetFromJsonAsync<JsonElement>("/api/queue/next");
        var names = next.GetProperty("rows").EnumerateArray().Select(job => job.GetProperty("name").GetString());
        Assert.Equal(["In two days", "In five days"], names);
    }

    [Fact]
    public void A_certificate_a_sensor_read_is_kept_with_who_issued_it()
    {
        using var key = RSA.Create(2048);
        var now = DateTime.UtcNow;
        var request = new CertificateRequest("CN=vpn.contoso.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(9.5));

        SiteCerts.Keep("dashboard-test.contoso.com", 8443, certificate);

        Assert.Equal(new LinkCert(9, true, "vpn.contoso.com"), SiteCerts.Of("dashboard-test.contoso.com", 8443, now));
        Assert.Null(SiteCerts.Of("dashboard-test.contoso.com", 443, now));
    }
}
