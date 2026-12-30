using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class DeviceActivityTests : AppTests
{
    private static Task<HttpResponseMessage> CheckIn(HttpClient client, string version = "1.1.451") => client.PostAsJsonAsync(
        "/api/clients/checkin",
        new { computer = "SHOP-PC", os = "Windows 11 Pro", version, user = @"CONTOSO\maya" });

    private static async Task<List<JsonElement>> Activity(HttpClient admin, string id) =>
        [.. (await admin.GetJson($"/api/clients/{id}/activity")).Items("entries")];

    private static string Title(JsonElement entry) => entry.Text("title");

    [Fact]
    public async Task A_computer_that_reports_a_new_name_is_written_down_and_a_name_another_has_is_flagged()
    {
        var admin = await App.SignedIn();
        var (other, _) = await App.Join("DC01");
        await admin.PostAsync($"/api/clients/{other}/approve", null).Ok();
        var (id, client) = await App.Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        await CheckIn(client).Ok();
        await client.PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = "SHOP-PC2",
            os = "Windows 11 Pro",
            version = "1.1.451",
        }).Ok();
        await client.PostAsJsonAsync("/api/clients/checkin", new { computer = "dc01", os = "Windows 11 Pro", version = "1.1.451" }).Ok();

        var renames = (await Activity(admin, id)).Where(e => Title(e) == "Computer renamed").ToList();

        Assert.Equal(2, renames.Count);
        Assert.StartsWith("SHOP-PC2 now calls itself dc01, the name of another computer", renames[0].Text("detail"));
        Assert.Equal("bad", renames[0].Text("tone"));
        Assert.Equal("ok", renames[1].Text("tone"));
        Assert.Equal("SHOP-PC now calls itself SHOP-PC2.", renames[1].Text("detail"));
        Assert.Contains("Computer renamed from SHOP-PC2 to dc01", await admin.GetStringAsync("/api/activity"));
    }

    [Fact]
    public async Task A_computers_activity_says_who_approved_it_and_when_its_client_updated()
    {
        var admin = await App.SignedIn();
        var (id, client) = await App.Join(version: "1.1.451");
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        await CheckIn(client).Ok();
        await CheckIn(client, "1.1.453").Ok();

        var entries = await Activity(admin, id);
        var approved = entries.Single(e => Title(e) == "Approved");
        var updated = entries.Single(e => Title(e) == "Client updated");

        Assert.Equal(["Client updated", "Approved", "Client connected"], entries.Select(Title)); // newest first
        Assert.Equal("link", approved.Text("kind"));
        Assert.False(string.IsNullOrEmpty(approved.Text("by")));
        Assert.Equal("From 1.1.451 to 1.1.453.", updated.Text("detail"));
        Assert.Equal("Automatic", updated.Text("by"));
        Assert.Equal(HttpStatusCode.NotFound, await admin.GetAsync("/api/clients/0123456789abcdef01234567/activity").Status());

        // not without signing in
        Assert.NotEqual(HttpStatusCode.OK, await App.CreateClient().GetAsync($"/api/clients/{id}/activity").Status());
    }

    [Fact]
    public async Task A_computer_away_longer_than_a_restart_is_said_to_have_gone_offline_and_come_back()
    {
        var admin = await App.SignedIn();
        var (id, client) = await App.Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        await CheckIn(client).Ok();
        var seen = App.Clock.GetUtcNow().UtcDateTime;

        // A restart: its client says it is stopping and is back a minute later. Nothing is written.
        await client.PostAsync("/api/clients/bye", null).Ok();
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        await CheckIn(client).Ok();
        admin = await App.SignedIn();
        var afterRestart = (await Activity(admin, id)).Select(Title).ToList();

        // Then twenty minutes with no check-in.
        seen = App.Clock.GetUtcNow().UtcDateTime;
        App.Clock.Advance(TimeSpan.FromMinutes(20));
        await CheckIn(client).Ok();
        admin = await App.SignedIn();
        var entries = await Activity(admin, id);
        var went = entries.Single(e => Title(e) == "Went offline");
        var back = entries.Single(e => Title(e) == "Back online");

        Assert.DoesNotContain("Went offline", afterRestart);
        Assert.Equal("bad", went.Text("tone"));
        Assert.Equal(seen, went.GetProperty("at").GetDateTime().ToUniversalTime(), TimeSpan.FromSeconds(1)); // when it was last heard from
        Assert.Equal("Offline for 20 minutes.", back.Text("detail"));
        Assert.Equal("Back online", Title(entries[0]));
    }

    [Fact]
    public async Task A_job_that_ends_on_a_computer_is_in_its_activity_with_who_started_it()
    {
        var admin = await App.SignedIn();
        await admin.LetComputersIn();
        await admin.Confirm("correct horse");
        var (id, client) = await App.Join();

        var ran = await admin.PostAsJsonAsync("/api/devices/run", new
        {
            kind = "script",
            clients = new[] { id },
            script = "builtin-flush-dns",
        }).Json();
        var job = ran.Text("id");
        await client.PostAsync("/api/clients/jobs/take", null).Ok();
        await client.PostAsJsonAsync("/api/clients/jobs/done", new
        {
            id = job,
            steps = new[] { new { exit = 1, output = "Failed", seconds = 9 } },
        }).Ok();

        var task = (await Activity(admin, id)).Single(e => e.Text("kind") == "task");
        var hidden = App.Services.GetRequiredService<DeviceActivity>().Read(id, DateTime.MinValue, DateTime.MaxValue, tasks: false);

        Assert.Equal("Task failed", Title(task));
        Assert.Equal("bad", task.Text("tone"));
        Assert.Contains("exit code 1", task.Text("detail"));
        Assert.False(string.IsNullOrEmpty(task.Text("by")));
        Assert.DoesNotContain(hidden, e => e.Kind == DeviceActivity.Task); // only for whoever may see jobs
    }

    [Fact]
    public void An_inventory_adds_what_changed_in_the_software_and_nothing_when_nothing_did()
    {
        var activity = App.Services.GetRequiredService<DeviceActivity>();
        var client = new RabbidLab.Server.Client { Id = "0123456789abcdef", Computer = "SHOP-PC" };
        static DeviceInventory With(params (string Name, string Version)[] software) =>
            new() { Software = [.. software.Select(p => new DeviceProgram { Name = p.Name, Version = p.Version })] };

        activity.Inventory(client, null, With(("Google Chrome", "131.0"), ("Notepad++", "8.6")));
        activity.Inventory(
            client,
            With(("Google Chrome", "131.0"), ("Notepad++", "8.6")),
            With(("Google Chrome", "131.0"), ("Notepad++", "8.6")));
        activity.Inventory(client, With(("Google Chrome", "131.0"), ("Notepad++", "8.6")), With(("Google Chrome", "132.0"), ("7-Zip", "24.08")));
        var entries = activity.Read(client.Id, DateTime.MinValue, DateTime.MaxValue);

        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.Title == "Inventory received" && e.Detail == "2 programs installed.");
        Assert.Contains(
            entries,
            e => e.Title == "Software changed" && e.Detail == "7-Zip 24.08 installed; Google Chrome 131.0 to 132.0; Notepad++ removed.");
    }

    [Fact]
    public async Task A_client_that_comes_back_older_was_rolled_back()
    {
        var admin = await App.SignedIn();
        var (id, client) = await App.Join(version: "1.1.570");
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        foreach (var version in new[] { "1.1.571", "1.1.570", "1.1.570" })
        {
            await CheckIn(client, version).Ok();
        }

        var entries = await Activity(admin, id);

        Assert.Equal("From 1.1.571 to 1.1.570.", Assert.Single(entries, e => Title(e) == "Client rolled back").Text("detail"));
        Assert.Single(entries, e => Title(e) == "Client updated" && e.Text("detail") == "From 1.1.570 to 1.1.571.");
        Assert.Single(App.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "client.rollback");
    }

    [Fact]
    public async Task A_client_that_went_back_before_the_new_one_ever_checked_in_says_so_once()
    {
        var admin = await App.SignedIn();
        var (id, client) = await App.Join(version: "1.0.0");
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        for (var i = 0; i < 2; i++)
        {
            var said = await client.PostAsJsonAsync("/api/clients/checkin", new
            {
                computer = "SHOP-PC",
                os = "Windows 11 Pro",
                version = "1.0.0",
                failed = Product.ClientVersion,
            });
            Assert.Equal("1.0.0", (await said.Json()).Text("version"));
        }

        var row = (await admin.GetJson("/api/clients")).EnumerateArray().Single(c => c.Text("id") == id);

        Assert.Equal(
            $"From {Product.ClientVersion} to 1.0.0.",
            Assert.Single(await Activity(admin, id), e => Title(e) == "Client rolled back").Text("detail"));

        var entry = Assert.Single(App.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "client.rollback");
        Assert.Equal(("dev.rollback", "SHOP-PC"), (AlertFacts.FromActivity(entry)?.Event, AlertFacts.FromActivity(entry)?.Computer));
        Assert.Equal(("back", true), (row.Text("update"), row.Is("behind")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Twenty_clients_that_join_for_hours_and_never_check_in_are_twenty_rows_and_twenty_log_lines(bool approve)
    {
        var admin = await App.SignedIn();
        await admin.PostAsJsonAsync("/api/clients/settings", new { approve }).Ok();
        var client = App.CreateClient();
        for (var minute = 0; minute < 60; minute++)
        {
            for (var pc = 1; pc <= 20; pc++)
            {
                App.From = System.Net.IPAddress.Parse($"192.0.2.{pc}");
                await client.PostAsJsonAsync("/api/clients/join", new
                {
                    computer = $"PC-{pc}",
                    os = "Windows 11 Pro",
                    version = "1.0.0",
                }).Ok();
            }

            App.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        App.From = null;
        var clients = App.Services.GetRequiredService<Clients>();

        Assert.Equal(20, clients.All().Count);
        Assert.Equal(20, App.Services.GetRequiredService<ActivityLog>().Recent(5000).Count(e => e.Action == "client.join"));
        Assert.All(
            clients.All(),
            c => Assert.Single(App.Services.GetRequiredService<DeviceActivity>().Read(c.Id, DateTime.MinValue, DateTime.MaxValue)));
    }

    [Fact]
    public async Task Computers_that_do_not_return_from_an_update_are_logged_once_and_send_an_alert()
    {
        var admin = await App.SignedIn();
        var pcs = new List<HttpClient>();
        foreach (var name in new[] { "SHOP-PC1", "SHOP-PC2", "SHOP-PC3", "SHOP-PC4" })
        {
            var (id, client) = await App.Join(name, "1.0.0");
            await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
            pcs.Add(client);
        }

        async Task<string> Told(int pc) => (await pcs[pc].PostAsJsonAsync("/api/clients/checkin", new
        {
            os = "Windows 11 Pro",
            version = "1.0.0",
        }).Json()).Text("version");
        Assert.Equal([Product.ClientVersion, Product.ClientVersion], [await Told(0), await Told(1)]);

        App.Clock.Advance(ClientRollout.Late);
        Assert.Equal(["1.0.0", "1.0.0"], [await Told(2), await Told(3)]);

        var entry = Assert.Single(App.Services.GetRequiredService<ActivityLog>().Recent(50), e => e.Action == "client.stopped");
        Assert.Equal("dev.rollback", AlertFacts.FromActivity(entry)?.Event);
    }

    [Fact]
    public async Task Computers_are_told_the_version_of_the_client_and_not_of_the_server()
    {
        var admin = await App.SignedIn();
        var (id, client) = await App.Join(version: Product.ClientVersion);
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();

        var said = await CheckIn(client, Product.ClientVersion).Json();

        Assert.Equal(Product.ClientVersion, said.Text("version"));
        Assert.False(ClientRollout.IsBehind(Product.ClientVersion));
        Assert.True(ClientRollout.IsBehind("1.1.451"));
    }

    [Fact]
    public void Activity_is_kept_180_days_and_goes_with_a_computer_that_is_removed()
    {
        var activity = App.Services.GetRequiredService<DeviceActivity>();
        const string id = "0123456789abcdef";

        activity.Note(id, DeviceActivity.Link, "Client connected");
        App.Clock.Advance(TimeSpan.FromDays(DeviceActivity.Days + 1));
        activity.Note(id, DeviceActivity.Update, "Client updated", "From 1.1.451 to 1.1.453.", DeviceActivity.Automatic);
        var kept = activity.Read(id, DateTime.MinValue, DateTime.MaxValue);
        var lines = File.ReadAllLines(Path.Combine(Data, "DeviceActivity", id + ".jsonl"));
        activity.Note("../outside", DeviceActivity.Link, "Not a computer's id"); // never a path
        activity.Forget(id);

        Assert.Equal("Client updated", Assert.Single(kept).Title);
        Assert.Single(lines); // the old entry left the file too
        Assert.Empty(activity.Read(id, DateTime.MinValue, DateTime.MaxValue));
        Assert.Empty(Directory.GetFiles(Data, "outside*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, "DeviceActivity")));
    }
}
