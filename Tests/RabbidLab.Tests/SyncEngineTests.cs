using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>a sync from start to end, over pretend domain controllers that each have their own copy of AD</summary>
public sealed class SyncEngineTests : IDisposable
{
    private const string Lab = "OU=Lab,DC=amw,DC=com";
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-sync-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, FakeLdap> dcs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DC1"] = new FakeLdap(),
        ["DC2"] = new FakeLdap(),
        ["DC3"] = new FakeLdap(),
    };
    private readonly FakeReplicator replicator;
    private readonly TestApp app;
    private readonly DirectoryTools tools;
    private readonly SyncEngine sync;
    private readonly ActivityLog log;

    public SyncEngineTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
        var services = app.Services;
        foreach (var ad in dcs.Values)
        {
            ad.Rows.RemoveAll(row => row.Dn.StartsWith("CN=DC9,", StringComparison.Ordinal));
            foreach (var name in dcs.Keys)
            {
                ad.Add(
                    $"CN={name},{Lab}",
                    ("objectClass", "computer"),
                    ("objectCategory", "computer"),
                    ("cn", name),
                    ("userAccountControl", "8192"));
            }
        }

        replicator = new FakeReplicator(dcs);
        log = services.GetRequiredService<ActivityLog>();
        tools = new DirectoryTools(
            services.GetRequiredService<DataFolder>(),
            services.GetRequiredService<SettingsStore>(),
            services.GetRequiredService<Accounts>(),
            app.Finder,
            (domain, host, username, password, stop) => dcs.GetValueOrDefault(host, dcs["DC1"]).Open(domain, host, username, password, stop));
        sync = new SyncEngine(
            tools,
            replicator,
            services.GetRequiredService<DeviceJobs>(),
            services.GetRequiredService<Clients>(),
            log,
            services.GetRequiredService<DataFolder>(),
            NullLogger<SyncEngine>.Instance);
    }

    public void Dispose()
    {
        tools.Dispose();
        app.Dispose();
        try
        {
            Directory.Delete(data, recursive: true);
        }
        catch (IOException)
        {
            // windows gets to it
        }
    }

    [Fact]
    public async Task A_change_on_one_dc_is_copied_to_the_others_and_written_down()
    {
        await SetUp();
        AddPerson("DC1", "Avery Brooks");
        var before = await View();
        Assert.Equal("In sync", Dc(before, "DC1").Text("label"));
        Assert.Equal("1 change pending", Dc(before, "DC2").Text("label"));

        var after = await Run("dcs");

        Assert.Equal("Already in sync", Dc(after, "DC1").Text("label"));
        Assert.Equal("Replicated 1 change", Dc(after, "DC2").Text("label"));
        Assert.Equal(2, after.Number("copied"));
        Assert.Equal(["DC2", "DC3"], after.Items("feed").Select(copy => copy.Text("to")).Order());
        Assert.All(after.Items("feed"), copy => Assert.Equal(("DC1", "ok"), (copy.Text("from"), copy.Text("s"))));
        Assert.Equal(("ok", "Replicated all domain controllers"), LastLogged());
    }

    [Fact]
    public async Task A_dc_that_cannot_copy_fails_alone_and_the_log_says_so()
    {
        await SetUp();
        AddPerson("DC1", "Avery Brooks");
        replicator.Broken["DC3"] = new InvalidDataException("The directory service is busy.");

        var after = await Run("dcs");

        Assert.Equal("Replicated 1 change", Dc(after, "DC2").Text("label"));
        Assert.Equal(("bad", "Failed: The directory service is busy"), (Dc(after, "DC3").Text("s"), Dc(after, "DC3").Text("label")));
        Assert.Contains(after.Items("feed"), copy => copy.Text("to") == "DC3" && copy.Text("s") == "bad");
        Assert.Equal("failed", LastLogged().Result);
    }

    [Fact]
    public async Task A_sync_that_stops_halfway_is_a_failed_one()
    {
        await SetUp();
        AddPerson("DC1", "Avery Brooks");
        await View();
        dcs["DC1"].Fail = what => what.Contains("objectCategory=computer", StringComparison.Ordinal) ? new InvalidDataException("No idea what happened.") : null;
        Assert.Null(sync.Start("dcs", false, "admin", null));
        await WaitForLog();
        dcs["DC1"].Fail = null;

        var after = await View();

        Assert.False(after.IsTrue("running"));
        Assert.Equal("No idea what happened.", after.Text("problem"));
        Assert.All(after.Items("dcs"), dc => Assert.Equal(("bad", "Stopped"), (dc.Text("s"), dc.Text("label"))));
        Assert.Equal("failed", LastLogged().Result);
    }

    [Theory]
    [InlineData("whenChanged>=")]
    [InlineData("(|(objectGUID=")]
    public async Task A_dc_that_stops_answering_is_unreachable_and_the_rest_still_shows(string at)
    {
        await SetUp();
        AddPerson("DC1", "Avery Brooks");
        dcs["DC2"].Fail = what => what.Contains(at, StringComparison.Ordinal) ? new TimeoutException("No answer in 30 seconds.") : null;

        var view = await View();

        Assert.Equal(("Unreachable", "No answer in 30 seconds."), (Dc(view, "DC2").Text("label"), Dc(view, "DC2").Text("error")));
        var places = Assert.Single(view.Items("changes")).At("places")!.Value;
        Assert.Equal(("origin", "unknown", "pending"), (places.Text("DC1"), places.Text("DC2"), places.Text("DC3")));
    }

    [Fact]
    public async Task Only_the_newest_500_copies_are_kept()
    {
        await SetUp();
        for (var i = 0; i < 260; i++)
        {
            AddPerson("DC1", $"Person {i}");
        }

        var after = await Run("dcs");

        Assert.Equal(520, after.Number("copied"));
        var file = JsonElement.Parse(File.ReadAllText(Path.Combine(data, "sync.json")));
        Assert.Equal(500, file.Items("feed").Count());
    }

    [Fact]
    public async Task Without_Entra_Connect_sync_all_is_the_dcs_only()
    {
        await SetUp();

        var after = await Run("all");

        Assert.Equal(JsonValueKind.Null, after.At("m365")!.Value.ValueKind);
        Assert.Equal(("ok", "Replicated all domain controllers"), LastLogged());
    }

    [Fact]
    public async Task Microsoft_365_needs_our_client_on_the_Entra_Connect_server()
    {
        await SetUp();
        dcs["DC1"].Add(
            $"CN=MSOL_1,{Lab}",
            ("objectClass", "user"),
            ("objectCategory", "person"),
            ("sAMAccountName", "MSOL_1"),
            ("userAccountControl", "512"),
            ("description", "running on computer SYNC01 configured to synchronize to tenant contoso.onmicrosoft.com."));
        Assert.Equal("Client not installed", (await View()).Text("m365", "label"));

        var after = await Run("m365");

        Assert.Equal(("bad", "Client not installed"), (after.Text("m365", "s"), after.Text("m365", "label")));
        Assert.Equal(("failed", "Synced Microsoft 365 (delta)"), LastLogged());
    }

    private Task<string?> SetUp() =>
        tools.Connect(new SetupForm("amw.com", "svc-existing", "right", Existing: true, null, null, Lab), "admin", None);

    private void AddPerson(string dc, string name)
    {
        var at = DateTime.UtcNow.AddMinutes(-5).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        dcs[dc].Add(
            $"CN={name},{Lab}",
            ("objectClass", "user"),
            ("objectCategory", "person"),
            ("cn", name),
            ("displayName", name),
            ("objectGUID", Guid.NewGuid().ToByteArray()),
            ("title", "Analyst"),
            ("msDS-ReplAttributeMetaData",
                "<DS_REPL_ATTR_META_DATA><pszAttributeName>title</pszAttributeName><dwVersion>2</dwVersion>"
                + $"<ftimeLastOriginatingChange>{at}</ftimeLastOriginatingChange>"
                + $"<pszLastOriginatingDsaDN>CN=NTDS Settings,CN={dc},CN=Servers,CN=Lab</pszLastOriginatingDsaDN></DS_REPL_ATTR_META_DATA>"));
    }

    private async Task<JsonElement> Run(string what)
    {
        Assert.Null(sync.Start(what, false, "admin", null));
        await WaitForLog();
        return await View();
    }

    private async Task WaitForLog()
    {
        for (var tries = 0; tries < 500 && !Logged().Any(); tries++)
        {
            await Task.Delay(20);
        }
    }

    private async Task<JsonElement> View() => JsonSerializer.SerializeToElement(await sync.View(true, None), JsonStyle.Compact);

    private static JsonElement Dc(JsonElement view, string name) => view.Items("dcs").Single(dc => dc.Text("name") == name);

    private IEnumerable<ActivityEntry> Logged() => log.Recent(50).Where(entry => entry.Action == "ad.sync");

    private (string Result, string Title) LastLogged() => (Logged().First().Result, Logged().First().Title);

    private sealed class FakeReplicator(Dictionary<string, FakeLdap> dcs) : IReplicator
    {
        public Dictionary<string, Exception> Broken { get; } = new(StringComparer.OrdinalIgnoreCase);

        public IReplicaDc Open(string host, string user, string password) => new Replica(this, host);

        private sealed class Replica(FakeReplicator replicator, string host) : IReplicaDc
        {
            public IReadOnlyList<string> Partitions => ["DC=amw,DC=com"];

            public IReadOnlyList<string> From(string partition) =>
                replicator.Broken.TryGetValue(host, out var why) ? throw why : [.. replicator.Dcs.Keys.Where(name => name != host)];

            public void Pull(string partition, string from)
            {
                var own = replicator.Dcs[host].Rows;
                own.AddRange(replicator.Dcs[from].Rows.Where(row => !own.Any(mine => mine.Dn == row.Dn)).ToList());
            }

            public void Dispose()
            {
            }
        }

        private Dictionary<string, FakeLdap> Dcs => dcs;
    }
}
