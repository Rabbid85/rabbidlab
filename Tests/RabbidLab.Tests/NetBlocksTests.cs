using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Network block from Devices: the order to the client, an offline computer, an unblock done at the computer, a block the client made itself, and what a blocked computer is protected from.</summary>
public sealed class NetBlocksTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-netblock-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public NetBlocksTests()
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

    // A computer that joined and was approved, as its client. version: the client version, which must be new enough to block.
    private async Task<(HttpClient Client, string Id)> Computer(HttpClient admin, string computer = "PC-SHOP", string version = "1.1.506", bool here = false)
    {
        var joined = await Json(await Caller(here).PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version }));
        var id = joined.GetProperty("id").GetString()!;
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        var client = Caller(here);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{joined.GetProperty("secret").GetString()}");
        (await CheckIn(client, computer, version)).GetProperty("approved").GetBoolean();
        return (client, id);
    }

    // A client from another computer, or with here from this one (the server's own address).
    private HttpClient Caller(bool here) => here
        ? new HttpClient(app.Server.CreateHandler(c => c.Connection.RemoteIpAddress = IPAddress.Loopback)) { BaseAddress = app.Server.BaseAddress }
        : app.CreateClient();

    private static async Task<JsonElement> CheckIn(HttpClient client, string computer = "PC-SHOP", string version = "1.1.506", bool blocked = false, string? since = null, string? why = null, string? opened = null, bool dc = false) =>
        await Json(await client.PostAsJsonAsync("/api/clients/checkin", new { computer, os = "Windows 11 Pro", version, user = @"AMW\shop", blocked, blockedSince = since, blockedWhy = why, opened, dc }));

    // The computer listens and answers its next order as its client would; the order it was given.
    private async Task<Task<JsonElement>> Listening(string id, HttpClient client, bool ok = true, string? error = null)
    {
        var next = client.PostAsync("/api/clients/next", null);
        var commands = app.Services.GetRequiredService<ClientCommands>();
        while (!commands.Listening(id) && !next.IsCompleted)
        {
            await Task.Delay(10);
        }
        return Serve();
        async Task<JsonElement> Serve()
        {
            var order = await Json(await next);
            (await client.PostAsJsonAsync("/api/clients/done", new { id = order.GetProperty("id").GetString(), ok, error })).EnsureSuccessStatusCode();
            return order;
        }
    }

    private static async Task<JsonElement> Listed(HttpClient admin, string id) =>
        (await admin.GetFromJsonAsync<JsonElement>("/api/clients")).EnumerateArray().Single(c => c.GetProperty("id").GetString() == id);

    [Fact]
    public async Task A_computer_in_contact_is_blocked_and_unblocked_at_once_and_both_are_written_down()
    {
        var admin = await app.SignedIn();
        var (pc, id) = await Computer(admin);

        var served = await Listening(id, pc);
        var blocked = await Json(await admin.PostAsJsonAsync($"/api/clients/{id}/block", new { why = "Sign-ins from two countries within an hour." }));
        var order = await served;
        var listed = await Listed(admin, id);
        var told = await CheckIn(pc, blocked: true, since: app.Clock.GetUtcNow().UtcDateTime.ToString("o"));
        var twice = await admin.PostAsJsonAsync($"/api/clients/{id}/block", new { });
        var opening = await Listening(id, pc);
        var unblocked = await Json(await admin.PostAsync($"/api/clients/{id}/unblock", null));
        var opened = await opening;
        var after = await Listed(admin, id);
        var answer = await CheckIn(pc);
        var log = await admin.GetStringAsync("/api/activity");
        var activity = await admin.GetStringAsync($"/api/clients/{id}/activity");

        Assert.Equal("blocked", blocked.GetProperty("state").GetString());
        Assert.Equal(("net-block", "Sign-ins from two countries within an hour."), (order.GetProperty("action").GetString(), order.GetProperty("name").GetString()));
        Assert.True(listed.GetProperty("blocked").GetProperty("seen").GetBoolean());
        Assert.Equal("Sign-ins from two countries within an hour.", listed.GetProperty("blocked").GetProperty("why").GetString());
        Assert.True(told.GetProperty("block").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("unblocked", unblocked.GetProperty("state").GetString());
        Assert.Equal("net-unblock", opened.GetProperty("action").GetString());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("blocked").ValueKind);
        Assert.False(answer.GetProperty("block").GetBoolean());
        Assert.Contains("Blocked the network on PC-SHOP", log);
        Assert.Contains("Unblocked the network on PC-SHOP", log);
        Assert.Contains("Network blocked", activity);
        Assert.Contains("Network unblocked", activity);
    }

    [Fact]
    public async Task A_computer_out_of_contact_is_blocked_and_unblocked_when_it_is_back()
    {
        var admin = await app.SignedIn();
        var (pc, id) = await Computer(admin);

        var waits = await Json(await admin.PostAsJsonAsync($"/api/clients/{id}/block", new { why = "Stolen." }));
        var before = await Listed(admin, id);
        var told = await CheckIn(pc);
        var done = await CheckIn(pc, blocked: true, since: app.Clock.GetUtcNow().UtcDateTime.ToString("o"));
        var inPlace = await Listed(admin, id);
        var opening = await Json(await admin.PostAsync($"/api/clients/{id}/unblock", null));
        var waiting = await Listed(admin, id);
        var back = await CheckIn(pc, blocked: true, since: app.Clock.GetUtcNow().UtcDateTime.AddMinutes(-1).ToString("o"));
        var stillListed = await Listed(admin, id);
        await CheckIn(pc);
        var gone = await Listed(admin, id);

        Assert.Equal("waiting", waits.GetProperty("state").GetString());
        Assert.False(before.GetProperty("blocked").GetProperty("seen").GetBoolean());
        Assert.True(told.GetProperty("block").GetBoolean());
        Assert.Equal("Stolen.", told.GetProperty("blockWhy").GetString());
        Assert.True(done.GetProperty("block").GetBoolean());
        Assert.True(inPlace.GetProperty("blocked").GetProperty("seen").GetBoolean());
        Assert.Equal("waiting", opening.GetProperty("state").GetString());
        Assert.True(waiting.GetProperty("blocked").GetProperty("unblocking").GetBoolean());
        // Still blocked when it is back: told to unblock, and kept until it says it has.
        Assert.False(back.GetProperty("block").GetBoolean());
        Assert.True(stillListed.GetProperty("blocked").GetProperty("unblocking").GetBoolean());
        Assert.Equal(JsonValueKind.Null, gone.GetProperty("blocked").ValueKind);
    }

    [Fact]
    public async Task An_unblock_made_at_the_computer_is_taken_as_done_and_written_down_and_an_old_block_is_not_taken_up_again()
    {
        var admin = await app.SignedIn();
        var (pc, id) = await Computer(admin);
        var served = await Listening(id, pc);
        (await admin.PostAsJsonAsync($"/api/clients/{id}/block", new { })).EnsureSuccessStatusCode();
        await served;
        var since = app.Clock.GetUtcNow().UtcDateTime.AddSeconds(-5).ToString("o"); // when its client blocked it, before the unblock
        app.Clock.Advance(TimeSpan.FromSeconds(30));

        var answer = await CheckIn(pc, opened: "code");
        var after = await Listed(admin, id);
        // A check-in that still says blocked, from before the unblock: not a new block.
        var stale = await CheckIn(pc, blocked: true, since: since);
        var still = await Listed(admin, id);
        var log = await admin.GetStringAsync("/api/activity");

        Assert.False(answer.GetProperty("block").GetBoolean());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("blocked").ValueKind);
        Assert.False(stale.GetProperty("block").GetBoolean());
        Assert.Equal(JsonValueKind.Null, still.GetProperty("blocked").ValueKind);
        Assert.Contains("was unblocked at the computer", log);
        Assert.Contains("with its uninstall code", log);
    }

    [Fact]
    public async Task A_block_the_client_made_itself_over_a_watched_program_is_taken_up_and_shown()
    {
        var admin = await app.SignedIn();
        var (pc, id) = await Computer(admin);
        var mimikatz = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch")).GetProperty("programs").EnumerateArray().First();
        (await admin.PostAsJsonAsync("/api/devices/watch", new { id = mimikatz.GetProperty("id").GetString(), name = "Mimikatz", matches = mimikatz.GetProperty("matches"), end = true, block = true })).EnsureSuccessStatusCode();

        var told = (await CheckIn(pc)).GetProperty("watch").GetProperty("programs").EnumerateArray().First();
        (await pc.PostAsJsonAsync("/api/clients/seen", new { program = mimikatz.GetProperty("id").GetString(), how = "started", path = @"C:\Temp\m.exe", by = "inside", value = "mimikatz*", ended = true, blocked = true })).EnsureSuccessStatusCode();
        var listed = await Listed(admin, id);
        var answer = await CheckIn(pc, blocked: true, since: app.Clock.GetUtcNow().UtcDateTime.ToString("o"), why: "Mimikatz was seen on this computer.");
        var banner = Assert.Single(app.Services.GetRequiredService<Banners>().Open());
        var seen = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch")).GetProperty("seen")[0];

        Assert.True(told.GetProperty("block").GetBoolean());
        Assert.Equal("The client", listed.GetProperty("blocked").GetProperty("by").GetString());
        Assert.Equal("Mimikatz was seen on this computer.", listed.GetProperty("blocked").GetProperty("why").GetString());
        Assert.True(listed.GetProperty("blocked").GetProperty("seen").GetBoolean());
        Assert.True(answer.GetProperty("block").GetBoolean());
        Assert.Contains("The client blocked the computer's network.", banner.Text);
        Assert.True(seen.GetProperty("blocked").GetBoolean());
    }

    [Fact]
    public async Task A_block_a_client_reports_by_itself_at_check_in_is_taken_up_too_and_a_domain_controller_is_marked()
    {
        var admin = await app.SignedIn();
        var (pc, id) = await Computer(admin);

        var answer = await CheckIn(pc, blocked: true, since: app.Clock.GetUtcNow().UtcDateTime.ToString("o"), why: "Rubeus was seen on this computer.", dc: true);
        var listed = await Listed(admin, id);

        Assert.True(answer.GetProperty("block").GetBoolean());
        Assert.Equal("Rubeus was seen on this computer.", listed.GetProperty("blocked").GetProperty("why").GetString());
        Assert.True(listed.GetProperty("dc").GetBoolean());
        Assert.Contains("blocked its network", await admin.GetStringAsync("/api/activity"));
    }

    [Fact]
    public async Task What_cannot_be_blocked_says_why_and_a_blocked_computer_is_not_removed_or_uninstalled()
    {
        var admin = await app.SignedIn();
        var (_, old) = await Computer(admin, "PC-OLD", "1.1.505");
        var (_, server) = await Computer(admin, Environment.MachineName, here: true);
        var (_, namedLikeIt) = await Computer(admin, Environment.MachineName);
        var (pc, id) = await Computer(admin);
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Help desk", color = "#5FD4A0" }))).GetProperty("id").GetString();
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Help desk", color = "#5FD4A0", permissions = new[] { "seats.view", "seats.actions" }, levels = TestApp.Everywhere })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "desk1", password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();
        var desk = await app.SignedIn("desk1", "user password");

        var tooOld = await admin.PostAsJsonAsync($"/api/clients/{old}/block", new { });
        var itself = await admin.PostAsJsonAsync($"/api/clients/{server}/block", new { });
        var notAllowed = await desk.PostAsJsonAsync($"/api/clients/{id}/block", new { });
        var notBlocked = await admin.PostAsync($"/api/clients/{id}/unblock", null);
        var refused = await Listening(id, pc, ok: false, error: "PC-SHOP: Windows' filtering engine could not be opened (access is denied).");
        var failed = await admin.PostAsJsonAsync($"/api/clients/{id}/block", new { });
        await refused;
        var none = await Listed(admin, id);
        var taken = await Listening(id, pc);
        (await admin.PostAsJsonAsync($"/api/clients/{id}/block", new { why = "Stolen." })).EnsureSuccessStatusCode();
        await taken;
        var remove = await admin.PostAsync($"/api/clients/{id}/remove", null);
        var uninstall = await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true, now = true });
        var lockAgain = await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = false, now = false });

        Assert.Equal(HttpStatusCode.BadRequest, tooOld.StatusCode);
        Assert.Contains("cannot block the network", await tooOld.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, itself.StatusCode);
        Assert.Contains("cannot be blocked", await itself.Content.ReadAsStringAsync());
        // Another computer that only says the server's name is not the server: it can be blocked.
        Assert.True((await Listed(admin, server)).GetProperty("thisServer").GetBoolean());
        Assert.False((await Listed(admin, namedLikeIt)).GetProperty("thisServer").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, notAllowed.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notBlocked.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        Assert.Contains("could not be opened", await failed.Content.ReadAsStringAsync());
        Assert.Equal(JsonValueKind.Null, none.GetProperty("blocked").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, remove.StatusCode);
        Assert.Contains("Unblock it first", await remove.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, uninstall.StatusCode);
        Assert.True(lockAgain.IsSuccessStatusCode);
    }
}
