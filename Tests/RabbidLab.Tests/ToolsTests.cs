using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

/// <summary>Live tools on a computer: processes and services through its client, who can use them, and what is logged.</summary>
public sealed class ToolsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-tools-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public ToolsTests()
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

    private static async Task<string> Error(HttpResponseMessage r) => (await Json(r)).GetProperty("error").GetString()!;

    /// <summary>An administrator who has just confirmed who they are, with computers joining without approval.</summary>
    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        return admin;
    }

    private async Task<(string Id, HttpClient Client)> Computer(string computer, string os = "Windows 11 Pro", string version = "1.1.460")
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{j.GetProperty("id").GetString()}:{j.GetProperty("secret").GetString()}");
        return (j.GetProperty("id").GetString()!, client);
    }

    /// <summary>Someone signed in with one role of their own, in this role tier, that does everything on workstations and only views servers, who has just confirmed who they are.</summary>
    private async Task<HttpClient> With(HttpClient admin, string name, int tier, params string[] permissions)
    {
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = $"{name}s", color = "#5FD4A0", tier, permissions, levels = TestApp.WorkstationsOnly })).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name })).EnsureSuccessStatusCode();
        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(page, $"{name} password");
        return page;
    }

    /// <summary>The computer starts listening and answers its next order as the client would; the order it was given.</summary>
    private async Task<Task<JsonElement>> Listening(string id, HttpClient client, Func<JsonElement, object> answer)
    {
        var next = client.PostAsync("/api/clients/next", null);
        var commands = app.Services.GetRequiredService<ClientCommands>();
        while (!commands.Listening(id) && !next.IsCompleted)
        {
            await Task.Delay(10);
        }
        return Serve(next, client, answer);
    }

    private static async Task<JsonElement> Serve(Task<HttpResponseMessage> next, HttpClient client, Func<JsonElement, object> answer)
    {
        var r = await next;
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var order = await Json(r);
        (await client.PostAsJsonAsync("/api/clients/done", answer(order))).EnsureSuccessStatusCode();
        return order;
    }

    private static object Ok(JsonElement order, object? more = null) => more ?? new { id = order.GetProperty("id").GetString(), ok = true };

    private IReadOnlyList<ActivityEntry> Logged(string action) => [.. app.Services.GetRequiredService<ActivityLog>().Recent(100).Where(e => e.Action == action)];

    [Fact]
    public async Task A_computers_processes_and_services_come_back_from_its_client()
    {
        var admin = await Admin();
        var (pc, client) = await Computer("SHOP-PC");

        var served = await Listening(pc, client, o => new
        {
            id = o.GetProperty("id").GetString(), ok = true, columns = new[] { "name", "pid", "user", "cpu", "memory", "path" },
            rows = new[] { new[] { "chrome.exe", "4312", @"AMW\megan", "12.4", "509607936", @"C:\Program Files\Google\Chrome\Application\chrome.exe" }, new[] { "System", "4", "SYSTEM", "0.1", "151552", "" } },
        });
        var list = await admin.GetAsync($"/api/clients/{pc}/tools/processes");
        Assert.True(list.IsSuccessStatusCode, await list.Content.ReadAsStringAsync());
        Assert.Equal(AccountOrder.Processes, (await served).GetProperty("action").GetString());
        var chrome = (await Json(list)).GetProperty("processes")[0];
        Assert.Equal(("chrome.exe", 4312, 12.4, 509607936), (chrome.GetProperty("name").GetString(), chrome.GetProperty("pid").GetInt32(), chrome.GetProperty("cpu").GetDouble(), chrome.GetProperty("memory").GetInt64()));

        served = await Listening(pc, client, o => new
        {
            id = o.GetProperty("id").GetString(), ok = true, columns = new[] { "display", "name", "status", "start", "canStop" },
            rows = new[] { new[] { "Print Spooler", "Spooler", "Running", "Automatic", "1" }, new[] { "Windows Update", "wuauserv", "Stopped", "Manual", "0" } },
        });
        var services = await Json(await admin.GetAsync($"/api/clients/{pc}/tools/services"));
        Assert.Equal(AccountOrder.Services, (await served).GetProperty("action").GetString());
        var spooler = services.GetProperty("services")[0];
        Assert.Equal(("Print Spooler", "Spooler", "Running", true), (spooler.GetProperty("display").GetString(), spooler.GetProperty("name").GetString(), spooler.GetProperty("status").GetString(), spooler.GetProperty("canStop").GetBoolean()));
        Assert.False(services.GetProperty("services")[1].GetProperty("canStop").GetBoolean());
    }

    [Fact]
    public async Task Ending_a_process_takes_the_permission_the_level_in_its_group_and_confirming_and_is_logged()
    {
        var admin = await Admin();
        var (pc, client) = await Computer("SHOP-PC");
        var (dc, _) = await Computer("DC01", "Windows Server 2016 Standard");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.processes");
        var viewer = await With(admin, "viewer", 2, "seats.view");

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/api/clients/{pc}/tools/processes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 4312, name = "chrome.exe" })).StatusCode);
        // A server is in Servers, where this role only views: its tools are not for it, to look at or to change.
        var above = await desk.GetAsync($"/api/clients/{dc}/tools/processes");
        Assert.Equal(HttpStatusCode.Forbidden, above.StatusCode);
        Assert.Contains("Servers", await Error(above));
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync($"/api/clients/{dc}/tools/processes/end", new { pid = 4312, name = "chrome.exe" })).StatusCode);

        // It changes the computer, so who's asking is confirmed first.
        var cold = await app.SignedIn(confirmed: false);
        var asked = await cold.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 4312, name = "chrome.exe" });
        Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);
        Assert.True((await Json(asked)).TryGetProperty("confirm", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await desk.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 4, name = "System" })).StatusCode);

        var served = await Listening(pc, client, o => new { id = o.GetProperty("id").GetString(), ok = true, detail = "chrome.exe" });
        var ended = await desk.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 4312, name = "chrome.exe" });
        Assert.True(ended.IsSuccessStatusCode, await ended.Content.ReadAsStringAsync());
        var order = await served;
        Assert.Equal((AccountOrder.EndProcess, "4312", "chrome.exe"), (order.GetProperty("action").GetString(), order.GetProperty("name").GetString(), order.GetProperty("query").GetString()));
        var entry = Assert.Single(Logged("tools.process.end"));
        Assert.Equal(("desk", "Ended chrome.exe on SHOP-PC", "ok", "PID 4312"), (entry.By, entry.Title, entry.Result, entry.Detail));

        // What the computer refuses comes back in its own words, and is logged as failed.
        served = await Listening(pc, client, o => new { id = o.GetProperty("id").GetString(), ok = false, error = "Ending csrss.exe would stop Windows on SHOP-PC." });
        var refused = await desk.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 620, name = "csrss.exe" });
        await served;
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("would stop Windows", await Error(refused));
        Assert.Contains(Logged("tools.process.end"), e => e.Result == "failed" && e.Title == "Could not end csrss.exe on SHOP-PC");
    }

    [Fact]
    public async Task A_service_is_started_stopped_or_restarted_by_whoever_may_and_is_logged()
    {
        var admin = await Admin();
        var (pc, client) = await Computer("SHOP-PC");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.processes");

        Assert.Equal(HttpStatusCode.Forbidden, (await desk.GetAsync($"/api/clients/{pc}/tools/services")).StatusCode); // processes only
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/clients/{pc}/tools/services/do", new { name = "Spooler", what = "explode" })).StatusCode);

        var served = await Listening(pc, client, o => new { id = o.GetProperty("id").GetString(), ok = true, state = "Running", detail = "Print Spooler" });
        var did = await admin.PostAsJsonAsync($"/api/clients/{pc}/tools/services/do", new { name = "Spooler", what = "restart" });
        Assert.True(did.IsSuccessStatusCode, await did.Content.ReadAsStringAsync());
        var order = await served;
        Assert.Equal((AccountOrder.ServiceDo, "Spooler", "restart"), (order.GetProperty("action").GetString(), order.GetProperty("name").GetString(), order.GetProperty("query").GetString()));
        Assert.Equal("Running", (await Json(did)).GetProperty("status").GetString());
        Assert.Equal("Restarted the service Print Spooler (Spooler) on SHOP-PC", Assert.Single(Logged("tools.service.restart")).Title);
    }

    [Fact]
    public async Task A_command_runs_for_whoever_may_use_the_command_line_and_is_logged_word_for_word()
    {
        var admin = await Admin();
        var (pc, client) = await Computer("SHOP-PC", version: "1.1.461");
        var (dc, _) = await Computer("DC01", "Windows Server 2016 Standard", "1.1.461");
        var (before, _) = await Computer("OLD-PC", version: "1.1.460");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.processes", "seats.services");
        var shell = await With(admin, "shell", 2, "seats.view", "seats.shell");

        // Its own permission, the level in the computer's group, and a fresh confirmation.
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "whoami" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await shell.PostAsJsonAsync($"/api/clients/{dc}/tools/shell", new { command = "whoami" })).StatusCode);
        var cold = await app.SignedIn(confirmed: false);
        Assert.True((await Json(await cold.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "whoami" }))).TryGetProperty("confirm", out _));
        Assert.Equal(HttpStatusCode.BadRequest, (await shell.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "  " })).StatusCode);
        var early = await admin.PostAsJsonAsync($"/api/clients/{before}/tools/shell", new { command = "whoami" });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("1.1.461", await Error(early));

        var served = await Listening(pc, client, o => new { id = o.GetProperty("id").GetString(), ok = true, detail = "nt authority\\system", state = @"C:\Windows\Temp", exit = 0 });
        var ran = await shell.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = " cd C:\\Windows\\Temp; whoami ", folder = @"C:\Users" });
        Assert.True(ran.IsSuccessStatusCode, await ran.Content.ReadAsStringAsync());
        var order = await served;
        Assert.Equal((AccountOrder.Shell, "cd C:\\Windows\\Temp; whoami", @"C:\Users"), (order.GetProperty("action").GetString(), order.GetProperty("query").GetString(), order.GetProperty("name").GetString()));
        var said = await Json(ran);
        Assert.Equal(("nt authority\\system", @"C:\Windows\Temp", 0), (said.GetProperty("output").GetString(), said.GetProperty("folder").GetString(), said.GetProperty("exit").GetInt32()));
        var entry = Assert.Single(Logged("tools.shell"));
        Assert.Equal(("shell", "Ran a command on SHOP-PC", "cd C:\\Windows\\Temp; whoami"), (entry.By, entry.Title, entry.Detail));
    }

    [Fact]
    public async Task A_command_runs_as_someone_signed_in_when_asked_and_the_log_says_who()
    {
        var admin = await Admin();
        var (pc, client) = await Computer("SHOP-PC", version: "1.1.462");
        var (before, _) = await Computer("OLD-PC", version: "1.1.461");

        // The client before it would run it as SYSTEM, so it is not asked.
        var early = await admin.PostAsJsonAsync($"/api/clients/{before}/tools/shell", new { command = "whoami", @as = "user", user = @"AMW\megan" });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("1.1.462", await Error(early));

        var served = await Listening(pc, client, o => new { id = o.GetProperty("id").GetString(), ok = true, detail = @"amw\megan", state = @"C:\Users\megan", exit = 0 });
        var ran = await admin.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "whoami", @as = "user", user = @" AMW\megan " });
        Assert.True(ran.IsSuccessStatusCode, await ran.Content.ReadAsStringAsync());
        var order = await served;
        Assert.Equal((AccountOrder.Shell, "user", @"AMW\megan", "whoami"),
            (order.GetProperty("action").GetString(), order.GetProperty("space").GetString(), order.GetProperty("fullName").GetString(), order.GetProperty("query").GetString()));
        Assert.Equal(@"C:\Users\megan", (await Json(ran)).GetProperty("folder").GetString());
        Assert.Equal((@"Ran a command on SHOP-PC as AMW\megan", "whoami"), (Logged("tools.shell")[0].Title, Logged("tools.shell")[0].Detail));

        // As SYSTEM nothing says user, and the log names nobody.
        served = await Listening(pc, client, o => new { id = o.GetProperty("id").GetString(), ok = true, detail = @"nt authority\system", exit = 0 });
        (await admin.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "whoami" })).EnsureSuccessStatusCode();
        Assert.False((await served).TryGetProperty("space", out var space) && space.GetString() == "user");
        Assert.Contains(Logged("tools.shell"), e => e.Title == "Ran a command on SHOP-PC");
    }

    [Fact]
    public async Task The_event_log_is_read_by_whoever_may_with_the_filter_asked_for()
    {
        var admin = await Admin();
        var (pc, client) = await Computer("SHOP-PC", version: "1.1.462");
        var (dc, _) = await Computer("DC01", "Windows Server 2016 Standard", "1.1.462");
        var (before, _) = await Computer("OLD-PC", version: "1.1.461");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.processes");
        var reader = await With(admin, "reader", 2, "seats.view", "seats.events");

        // Its own permission, the level in the computer's group, and a client that can.
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.GetAsync($"/api/clients/{pc}/tools/events")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync($"/api/clients/{dc}/tools/events")).StatusCode);
        var early = await admin.GetAsync($"/api/clients/{before}/tools/events");
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("1.1.462", await Error(early));

        // Asked for nothing in particular: every log, warnings and worse, the last 24 hours. A read, so no confirmation.
        var served = await Listening(pc, client, o => new
        {
            id = o.GetProperty("id").GetString(), ok = true, columns = new[] { "log", "level", "at", "source", "id", "text" }, more = true, warning = "The Security log could not be read.",
            rows = new[] { new[] { "System", "Error", "2026-11-28T14:31:00Z", "Service Control Manager", "7031", "The Print Spooler service terminated unexpectedly." } },
        });
        var cold = await app.SignedIn(confirmed: false);
        var list = await cold.GetAsync($"/api/clients/{pc}/tools/events");
        Assert.True(list.IsSuccessStatusCode, await list.Content.ReadAsStringAsync());
        var order = await served;
        Assert.Equal((AccountOrder.Events, "System,Application,Security", "1,2,3", "24"),
            (order.GetProperty("action").GetString(), order.GetProperty("space").GetString(), order.GetProperty("name").GetString(), order.GetProperty("query").GetString()));
        var got = await Json(list);
        var first = got.GetProperty("events")[0];
        Assert.Equal(("System", "Error", "Service Control Manager", 7031), (first.GetProperty("log").GetString(), first.GetProperty("level").GetString(), first.GetProperty("source").GetString(), first.GetProperty("id").GetInt32()));
        Assert.Equal((true, "The Security log could not be read."), (got.GetProperty("more").GetBoolean(), got.GetProperty("warning").GetString()));

        // Only the logs, levels and times there are: anything else is left out, or the usual is used.
        served = await Listening(pc, client, o => new { id = o.GetProperty("id").GetString(), ok = true, rows = Array.Empty<string[]>() });
        (await reader.GetAsync($"/api/clients/{pc}/tools/events?logs=security,Setup&levels=4,2,9&hours=168")).EnsureSuccessStatusCode();
        order = await served;
        Assert.Equal(("Security", "2,4", "168"), (order.GetProperty("space").GetString(), order.GetProperty("name").GetString(), order.GetProperty("query").GetString()));
        served = await Listening(pc, client, o => new { id = o.GetProperty("id").GetString(), ok = true, rows = Array.Empty<string[]>() });
        (await reader.GetAsync($"/api/clients/{pc}/tools/events?hours=5000")).EnsureSuccessStatusCode();
        Assert.Equal("24", (await served).GetProperty("query").GetString());
        Assert.DoesNotContain(app.Services.GetRequiredService<ActivityLog>().Recent(100), e => e.Action.StartsWith("tools.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_client_that_is_too_old_or_not_connected_says_so()
    {
        var admin = await Admin();
        var (old, _) = await Computer("OLD-PC", version: "1.1.459");
        var (away, _) = await Computer("AWAY-PC");

        var early = await admin.GetAsync($"/api/clients/{old}/tools/processes");
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("1.1.460", await Error(early));
        var gone = await admin.GetAsync($"/api/clients/{away}/tools/services");
        Assert.Equal(HttpStatusCode.Conflict, gone.StatusCode);
        Assert.Contains("not connected", await Error(gone));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/clients/nobody/tools/processes")).StatusCode);
    }
}
