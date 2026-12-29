using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Each computer's activity, for its side panel: what is written for it, and what is given back.</summary>
public sealed class DeviceActivityTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-devact-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public DeviceActivityTests()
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

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    /// <summary>A computer's client: joined, and signing what it sends.</summary>
    private async Task<(string Id, HttpClient Client)> Computer(string computer = "SHOP-PC", string version = "1.1.451")
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{j.GetProperty("id").GetString()}:{j.GetProperty("secret").GetString()}");
        return (j.GetProperty("id").GetString()!, client);
    }

    private static Task<HttpResponseMessage> CheckIn(HttpClient client, string version = "1.1.451") =>
        client.PostAsJsonAsync("/api/clients/checkin", new { computer = "SHOP-PC", os = "Windows 11 Pro", version, user = @"AMW\megan" });

    private static async Task<List<JsonElement>> Activity(HttpClient admin, string id) =>
        [.. (await admin.GetFromJsonAsync<JsonElement>($"/api/clients/{id}/activity")).GetProperty("entries").EnumerateArray()];

    private static string Title(JsonElement e) => e.GetProperty("title").GetString()!;

    [Fact]
    public async Task A_computer_that_reports_a_new_name_is_written_down_and_a_name_another_has_is_flagged()
    {
        var admin = await app.SignedIn();
        var (other, _) = await Computer("DC01");
        (await admin.PostAsync($"/api/clients/{other}/approve", null)).EnsureSuccessStatusCode();
        var (id, client) = await Computer();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        (await CheckIn(client)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/clients/checkin", new { computer = "SHOP-PC2", os = "Windows 11 Pro", version = "1.1.451" })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/clients/checkin", new { computer = "dc01", os = "Windows 11 Pro", version = "1.1.451" })).EnsureSuccessStatusCode();

        var renames = (await Activity(admin, id)).Where(e => Title(e) == "Computer renamed").ToList();

        Assert.Equal(2, renames.Count);
        Assert.StartsWith("SHOP-PC2 now calls itself dc01, the name of another computer", renames[0].GetProperty("detail").GetString());
        Assert.Equal("bad", renames[0].GetProperty("tone").GetString());
        Assert.Equal("ok", renames[1].GetProperty("tone").GetString());
        Assert.Equal("SHOP-PC now calls itself SHOP-PC2.", renames[1].GetProperty("detail").GetString());
        Assert.Contains("Computer renamed from SHOP-PC2 to dc01", await admin.GetStringAsync("/api/activity"));
    }

    [Fact]
    public async Task A_computers_activity_says_who_approved_it_and_when_its_client_updated()
    {
        var admin = await app.SignedIn();
        var (id, client) = await Computer();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        (await CheckIn(client)).EnsureSuccessStatusCode();
        (await CheckIn(client, "1.1.453")).EnsureSuccessStatusCode();

        var entries = await Activity(admin, id);
        var approved = entries.Single(e => Title(e) == "Approved");
        var updated = entries.Single(e => Title(e) == "Client updated");

        Assert.Equal(["Client updated", "Approved", "Client connected"], entries.Select(Title)); // newest first
        Assert.Equal("link", approved.GetProperty("kind").GetString());
        Assert.False(string.IsNullOrEmpty(approved.GetProperty("by").GetString()));
        Assert.Equal("From 1.1.451 to 1.1.453.", updated.GetProperty("detail").GetString());
        Assert.Equal("Automatic", updated.GetProperty("by").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/clients/0123456789abcdef01234567/activity")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await app.CreateClient().GetAsync($"/api/clients/{id}/activity")).StatusCode); // not without signing in
    }

    [Fact]
    public async Task A_computer_away_longer_than_a_restart_is_said_to_have_gone_offline_and_come_back()
    {
        var admin = await app.SignedIn();
        var (id, client) = await Computer();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        (await CheckIn(client)).EnsureSuccessStatusCode();
        var seen = app.Clock.GetUtcNow().UtcDateTime;

        // A restart: its client says it is stopping and is back a minute later. Nothing is written.
        (await client.PostAsync("/api/clients/bye", null)).EnsureSuccessStatusCode();
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        (await CheckIn(client)).EnsureSuccessStatusCode();
        admin = await app.SignedIn();
        var afterRestart = (await Activity(admin, id)).Select(Title).ToList();

        // Then twenty minutes with no check-in.
        seen = app.Clock.GetUtcNow().UtcDateTime;
        app.Clock.Advance(TimeSpan.FromMinutes(20));
        (await CheckIn(client)).EnsureSuccessStatusCode();
        admin = await app.SignedIn();
        var entries = await Activity(admin, id);
        var went = entries.Single(e => Title(e) == "Went offline");
        var back = entries.Single(e => Title(e) == "Back online");

        Assert.DoesNotContain("Went offline", afterRestart);
        Assert.Equal("bad", went.GetProperty("tone").GetString());
        Assert.Equal(seen, went.GetProperty("at").GetDateTime().ToUniversalTime(), TimeSpan.FromSeconds(1)); // when it was last heard from
        Assert.Equal("Offline for 20 minutes.", back.GetProperty("detail").GetString());
        Assert.Equal("Back online", Title(entries[0]));
    }

    [Fact]
    public async Task A_job_that_ends_on_a_computer_is_in_its_activity_with_who_started_it()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        var (id, client) = await Computer();

        var ran = await Json(await admin.PostAsJsonAsync("/api/devices/run", new { kind = "script", clients = new[] { id }, script = "builtin-flush-dns" }));
        var job = ran.GetProperty("id").GetString();
        (await client.PostAsync("/api/clients/jobs/take", null)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job, steps = new[] { new { exit = 1, output = "Failed", seconds = 9 } } })).EnsureSuccessStatusCode();

        var task = (await Activity(admin, id)).Single(e => e.GetProperty("kind").GetString() == "task");
        var hidden = app.Services.GetRequiredService<DeviceActivity>().Read(id, DateTime.MinValue, DateTime.MaxValue, tasks: false);

        Assert.Equal("Task failed", Title(task));
        Assert.Equal("bad", task.GetProperty("tone").GetString());
        Assert.Contains("exit code 1", task.GetProperty("detail").GetString());
        Assert.False(string.IsNullOrEmpty(task.GetProperty("by").GetString()));
        Assert.DoesNotContain(hidden, e => e.Kind == DeviceActivity.Task); // only for whoever may see jobs
    }

    [Fact]
    public void An_inventory_adds_what_changed_in_the_software_and_nothing_when_nothing_did()
    {
        var activity = app.Services.GetRequiredService<DeviceActivity>();
        var c = new RabbidLab.Server.Client { Id = "0123456789abcdef", Computer = "SHOP-PC" };
        static DeviceInventory With(params (string Name, string Version)[] software) => new() { Software = [.. software.Select(p => new DeviceProgram { Name = p.Name, Version = p.Version })] };

        activity.Inventory(c, null, With(("Google Chrome", "131.0"), ("Notepad++", "8.6")));
        activity.Inventory(c, With(("Google Chrome", "131.0"), ("Notepad++", "8.6")), With(("Google Chrome", "131.0"), ("Notepad++", "8.6")));
        activity.Inventory(c, With(("Google Chrome", "131.0"), ("Notepad++", "8.6")), With(("Google Chrome", "132.0"), ("7-Zip", "24.08")));
        var entries = activity.Read(c.Id, DateTime.MinValue, DateTime.MaxValue);

        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Title == "Inventory received" && e.Detail == "2 programs installed.");
        Assert.Contains(entries, e => e.Title == "Software changed" && e.Detail == "7-Zip 24.08 installed; Google Chrome 131.0 to 132.0; Notepad++ removed.");
    }

    [Fact]
    public async Task A_client_that_comes_back_older_was_rolled_back()
    {
        var admin = await app.SignedIn();
        var (id, client) = await Computer(version: "1.1.570");
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        foreach (var version in new[] { "1.1.571", "1.1.570", "1.1.570" })
        {
            (await CheckIn(client, version)).EnsureSuccessStatusCode();
        }
        var entries = await Activity(admin, id);

        Assert.Equal("From 1.1.571 to 1.1.570.", Assert.Single(entries, e => Title(e) == "Client rolled back").GetProperty("detail").GetString());
        Assert.Single(entries, e => Title(e) == "Client updated" && e.GetProperty("detail").GetString() == "From 1.1.570 to 1.1.571.");
        Assert.Single(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "client.rollback");
    }

    [Fact]
    public async Task A_client_that_went_back_before_the_new_one_ever_checked_in_says_so_once()
    {
        var admin = await app.SignedIn();
        var (id, client) = await Computer(version: "1.0.0");
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        for (var i = 0; i < 2; i++)
        {
            var said = await client.PostAsJsonAsync("/api/clients/checkin", new { computer = "SHOP-PC", os = "Windows 11 Pro", version = "1.0.0", failed = Product.ClientVersion });
            Assert.Equal("1.0.0", (await Json(said)).GetProperty("version").GetString());
        }
        var row = (await admin.GetFromJsonAsync<JsonElement>("/api/clients")).EnumerateArray().Single(c => c.GetProperty("id").GetString() == id);

        Assert.Equal($"From {Product.ClientVersion} to 1.0.0.", Assert.Single(await Activity(admin, id), e => Title(e) == "Client rolled back").GetProperty("detail").GetString());
        var entry = Assert.Single(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "client.rollback");
        Assert.Equal(("dev.rollback", "SHOP-PC"), (EventAlerts.FromActivity(entry)?.Event, EventAlerts.FromActivity(entry)?.Computer));
        Assert.Equal(("back", true), (row.GetProperty("update").GetString(), row.GetProperty("behind").GetBoolean()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Twenty_clients_that_join_for_hours_and_never_check_in_are_twenty_rows_and_twenty_log_lines(bool approve)
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve })).EnsureSuccessStatusCode();
        var client = app.CreateClient();
        for (var minute = 0; minute < 60; minute++)
        {
            for (var pc = 1; pc <= 20; pc++)
            {
                app.From = System.Net.IPAddress.Parse($"192.0.2.{pc}");
                (await client.PostAsJsonAsync("/api/clients/join", new { computer = $"PC-{pc}", os = "Windows 11 Pro", version = "1.0.0" })).EnsureSuccessStatusCode();
            }
            app.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        app.From = null;
        var clients = app.Services.GetRequiredService<Clients>();

        Assert.Equal(20, clients.All().Count);
        Assert.Equal(20, app.Services.GetRequiredService<ActivityLog>().Recent(5000).Count(e => e.Action == "client.join"));
        Assert.All(clients.All(), c => Assert.Single(app.Services.GetRequiredService<DeviceActivity>().Read(c.Id, DateTime.MinValue, DateTime.MaxValue)));
    }

    [Fact]
    public async Task Computers_that_do_not_return_from_an_update_are_logged_once_and_send_an_alert()
    {
        var admin = await app.SignedIn();
        var pcs = new List<HttpClient>();
        foreach (var name in new[] { "SHOP-PC1", "SHOP-PC2", "SHOP-PC3", "SHOP-PC4" })
        {
            var (id, client) = await Computer(name, "1.0.0");
            (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
            pcs.Add(client);
        }
        async Task<string?> Told(int pc) => (await Json(await pcs[pc].PostAsJsonAsync("/api/clients/checkin", new { os = "Windows 11 Pro", version = "1.0.0" }))).GetProperty("version").GetString();
        Assert.Equal([Product.ClientVersion, Product.ClientVersion], [await Told(0), await Told(1)]);
        app.Clock.Advance(ClientRollout.Late);
        Assert.Equal(["1.0.0", "1.0.0"], [await Told(2), await Told(3)]);

        var entry = Assert.Single(app.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "client.stopped");
        Assert.Equal("dev.rollback", EventAlerts.FromActivity(entry)?.Event);
    }

    [Fact]
    public async Task Computers_are_told_the_version_of_the_client_and_not_of_the_server()
    {
        var admin = await app.SignedIn();
        var (id, client) = await Computer(version: Product.ClientVersion);
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();

        var said = await Json(await CheckIn(client, Product.ClientVersion));

        Assert.Equal(Product.ClientVersion, said.GetProperty("version").GetString());
        Assert.False(ClientRollout.IsBehind(Product.ClientVersion));
        Assert.True(ClientRollout.IsBehind("1.1.451"));
    }

    [Fact]
    public void Activity_is_kept_180_days_and_goes_with_a_computer_that_is_removed()
    {
        var activity = app.Services.GetRequiredService<DeviceActivity>();
        const string id = "0123456789abcdef";

        activity.Note(id, DeviceActivity.Link, "Client connected");
        app.Clock.Advance(TimeSpan.FromDays(DeviceActivity.Days + 1));
        activity.Note(id, DeviceActivity.Update, "Client updated", "From 1.1.451 to 1.1.453.", DeviceActivity.Automatic);
        var kept = activity.Read(id, DateTime.MinValue, DateTime.MaxValue);
        var lines = File.ReadAllLines(Path.Combine(data, "DeviceActivity", id + ".jsonl"));
        activity.Note("../outside", DeviceActivity.Link, "Not a computer's id"); // never a path
        activity.Forget(id);

        Assert.Equal("Client updated", Assert.Single(kept).Title);
        Assert.Single(lines); // the old entry left the file too
        Assert.Empty(activity.Read(id, DateTime.MinValue, DateTime.MaxValue));
        Assert.Empty(Directory.GetFiles(data, "outside*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Path.Combine(data, "DeviceActivity")));
    }
}
