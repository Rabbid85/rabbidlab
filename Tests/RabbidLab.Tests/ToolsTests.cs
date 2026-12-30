using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

public sealed class ToolsTests : AppTests
{
    private async Task<HttpClient> With(HttpClient admin, string name, int tier, params string[] permissions)
    {
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = $"{name}s",
            color = "#5FD4A0",
            tier,
            permissions,
            levels = TestPeople.WorkstationsOnly,
        }).Ok();
        App.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name }).Ok();
        var page = App.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" }).Ok();
        await page.Confirm($"{name} password");
        return page;
    }

    private IReadOnlyList<ActivityEntry> Logged(string action) =>
        [.. App.Services.GetRequiredService<ActivityLog>().Recent(100).Where(e => e.Action == action)];

    [Fact]
    public async Task A_computers_processes_and_services_come_back_from_its_client()
    {
        var admin = await App.Admin();
        var (pc, client) = await App.Join("SHOP-PC");

        var served = await App.Answer(pc, client, o => new
        {
            id = o.Text("id"),
            ok = true,
            columns = new[] { "name", "pid", "user", "cpu", "memory", "path" },
            rows = new[]
            {
                new[]
                {
                    "chrome.exe",
                    "4312",
                    @"CONTOSO\maya",
                    "12.4",
                    "509607936",
                    @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                },
                new[] { "System", "4", "SYSTEM", "0.1", "151552", "" },
            },
        });
        var list = await admin.GetAsync($"/api/clients/{pc}/tools/processes");
        Assert.True(list.IsSuccessStatusCode, await list.Content.ReadAsStringAsync());
        Assert.Equal(AccountOrder.Processes, (await served).Text("action"));

        var chrome = (await list.Json()).GetProperty("processes")[0];
        Assert.Equal(
            ("chrome.exe", 4312, 12.4, 509607936),
            (chrome.Text("name"), chrome.Number("pid"), chrome.GetProperty("cpu").GetDouble(), chrome.GetProperty("memory").GetInt64()));

        served = await App.Answer(pc, client, o => new
        {
            id = o.Text("id"),
            ok = true,
            columns = new[] { "display", "name", "status", "start", "canStop" },
            rows = new[]
            {
                new[] { "Print Spooler", "Spooler", "Running", "Automatic", "1" },
                new[] { "Windows Update", "wuauserv", "Stopped", "Manual", "0" },
            },
        });
        var services = await admin.GetJson($"/api/clients/{pc}/tools/services");
        Assert.Equal(AccountOrder.Services, (await served).Text("action"));

        var spooler = services.GetProperty("services")[0];
        Assert.Equal(
            ("Print Spooler", "Spooler", "Running", true),
            (spooler.Text("display"), spooler.Text("name"), spooler.Text("status"), spooler.Is("canStop")));
        Assert.False(services.GetProperty("services")[1].Is("canStop"));
    }

    [Fact]
    public async Task Ending_a_process_takes_the_permission_the_level_in_its_group_and_confirming_and_is_logged()
    {
        var admin = await App.Admin();
        var (pc, client) = await App.Join("SHOP-PC");
        var (dc, _) = await App.Join("DC01", "Windows Server 2016 Standard");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.processes");
        var viewer = await With(admin, "viewer", 2, "seats.view");

        Assert.Equal(HttpStatusCode.Forbidden, await viewer.GetAsync($"/api/clients/{pc}/tools/processes").Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await viewer.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 4312, name = "chrome.exe" }).Status());

        // A server is in Servers, where this role only views: its tools are not for it, to look at or to change.
        var above = await desk.GetAsync($"/api/clients/{dc}/tools/processes");
        Assert.Equal(HttpStatusCode.Forbidden, above.StatusCode);
        Assert.Contains("Servers", await above.Error());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync($"/api/clients/{dc}/tools/processes/end", new { pid = 4312, name = "chrome.exe" }).Status());

        // It changes the computer, so who's asking is confirmed first.
        var cold = await App.SignedIn(confirmed: false);
        var asked = await cold.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 4312, name = "chrome.exe" });
        Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);
        Assert.True((await asked.Refusal()).TryGetProperty("confirm", out _));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await desk.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 4, name = "System" }).Status());

        var served = await App.Answer(pc, client, o => new { id = o.Text("id"), ok = true, detail = "chrome.exe" });
        var ended = await desk.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 4312, name = "chrome.exe" });
        Assert.True(ended.IsSuccessStatusCode, await ended.Content.ReadAsStringAsync());

        var order = await served;
        Assert.Equal((AccountOrder.EndProcess, "4312", "chrome.exe"), (order.Text("action"), order.Text("name"), order.Text("query")));

        var entry = Assert.Single(Logged("tools.process.end"));
        Assert.Equal(("desk", "Ended chrome.exe on SHOP-PC", "ok", "PID 4312"), (entry.By, entry.Title, entry.Result, entry.Detail));

        // What the computer refuses comes back in its own words, and is logged as failed.
        served = await App.Answer(pc, client, o => new
        {
            id = o.Text("id"),
            ok = false,
            error = "Ending csrss.exe would stop Windows on SHOP-PC.",
        });
        var refused = await desk.PostAsJsonAsync($"/api/clients/{pc}/tools/processes/end", new { pid = 620, name = "csrss.exe" });
        await served;
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("would stop Windows", await refused.Error());
        Assert.Contains(Logged("tools.process.end"), e => e.Result == "failed" && e.Title == "Could not end csrss.exe on SHOP-PC");
    }

    [Fact]
    public async Task A_service_is_started_stopped_or_restarted_by_whoever_may_and_is_logged()
    {
        var admin = await App.Admin();
        var (pc, client) = await App.Join("SHOP-PC");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.processes");

        Assert.Equal(HttpStatusCode.Forbidden, await desk.GetAsync($"/api/clients/{pc}/tools/services").Status()); // processes only
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await admin.PostAsJsonAsync($"/api/clients/{pc}/tools/services/do", new { name = "Spooler", what = "explode" }).Status());

        var served = await App.Answer(pc, client, o => new { id = o.Text("id"), ok = true, state = "Running", detail = "Print Spooler" });
        var did = await admin.PostAsJsonAsync($"/api/clients/{pc}/tools/services/do", new { name = "Spooler", what = "restart" });
        Assert.True(did.IsSuccessStatusCode, await did.Content.ReadAsStringAsync());

        var order = await served;
        Assert.Equal((AccountOrder.ServiceDo, "Spooler", "restart"), (order.Text("action"), order.Text("name"), order.Text("query")));
        Assert.Equal("Running", (await did.Json()).Text("status"));
        Assert.Equal("Restarted the service Print Spooler (Spooler) on SHOP-PC", Assert.Single(Logged("tools.service.restart")).Title);
    }

    [Fact]
    public async Task A_command_runs_for_whoever_may_use_the_command_line_and_is_logged_word_for_word()
    {
        var admin = await App.Admin();
        var (pc, client) = await App.Join("SHOP-PC", version: "1.1.461");
        var (dc, _) = await App.Join("DC01", "Windows Server 2016 Standard", "1.1.461");
        var (before, _) = await App.Join("OLD-PC", version: "1.1.460");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.processes", "seats.services");
        var shell = await With(admin, "shell", 2, "seats.view", "seats.shell");

        // Its own permission, the level in the computer's group, and a fresh confirmation.
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await desk.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "whoami" }).Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await shell.PostAsJsonAsync($"/api/clients/{dc}/tools/shell", new { command = "whoami" }).Status());

        var cold = await App.SignedIn(confirmed: false);
        Assert.True(
            (await cold.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "whoami" }).Refusal())
                .TryGetProperty("confirm", out _));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await shell.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "  " }).Status());

        var early = await admin.PostAsJsonAsync($"/api/clients/{before}/tools/shell", new { command = "whoami" });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("1.1.461", await early.Error());

        var served = await App.Answer(pc, client, o => new
        {
            id = o.Text("id"),
            ok = true,
            detail = "nt authority\\system",
            state = @"C:\Windows\Temp",
            exit = 0,
        });
        var ran = await shell.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new
        {
            command = " cd C:\\Windows\\Temp; whoami ",
            folder = @"C:\Users",
        });
        Assert.True(ran.IsSuccessStatusCode, await ran.Content.ReadAsStringAsync());

        var order = await served;
        Assert.Equal(
            (AccountOrder.Shell, "cd C:\\Windows\\Temp; whoami", @"C:\Users"),
            (order.Text("action"), order.Text("query"), order.Text("name")));

        var said = await ran.Json();
        Assert.Equal(("nt authority\\system", @"C:\Windows\Temp", 0), (said.Text("output"), said.Text("folder"), said.Number("exit")));

        var entry = Assert.Single(Logged("tools.shell"));
        Assert.Equal(("shell", "Ran a command on SHOP-PC", "cd C:\\Windows\\Temp; whoami"), (entry.By, entry.Title, entry.Detail));
    }

    [Fact]
    public async Task A_command_runs_as_someone_signed_in_when_asked_and_the_log_says_who()
    {
        var admin = await App.Admin();
        var (pc, client) = await App.Join("SHOP-PC", version: "1.1.462");
        var (before, _) = await App.Join("OLD-PC", version: "1.1.461");

        // The client before it would run it as SYSTEM, so it is not asked.
        var early = await admin.PostAsJsonAsync($"/api/clients/{before}/tools/shell", new
        {
            command = "whoami",
            @as = "user",
            user = @"CONTOSO\maya",
        });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("1.1.462", await early.Error());

        var served = await App.Answer(pc, client, o => new
        {
            id = o.Text("id"),
            ok = true,
            detail = @"contoso\maya",
            state = @"C:\Users\maya",
            exit = 0,
        });
        var ran = await admin.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new
        {
            command = "whoami",
            @as = "user",
            user = @" CONTOSO\maya ",
        });
        Assert.True(ran.IsSuccessStatusCode, await ran.Content.ReadAsStringAsync());

        var order = await served;
        Assert.Equal((AccountOrder.Shell, "user", @"CONTOSO\maya", "whoami"),
            (order.Text("action"), order.Text("space"), order.Text("fullName"), order.Text("query")));
        Assert.Equal(@"C:\Users\maya", (await ran.Json()).Text("folder"));
        Assert.Equal(
            (@"Ran a command on SHOP-PC as CONTOSO\maya", "whoami"),
            (Logged("tools.shell")[0].Title, Logged("tools.shell")[0].Detail));

        // As SYSTEM nothing says user, and the log names nobody.
        served = await App.Answer(pc, client, o => new { id = o.Text("id"), ok = true, detail = @"nt authority\system", exit = 0 });
        await admin.PostAsJsonAsync($"/api/clients/{pc}/tools/shell", new { command = "whoami" }).Ok();
        Assert.False((await served).TryGetProperty("space", out var space) && space.GetString() == "user");
        Assert.Contains(Logged("tools.shell"), e => e.Title == "Ran a command on SHOP-PC");
    }

    [Fact]
    public async Task The_event_log_is_read_by_whoever_may_with_the_filter_asked_for()
    {
        var admin = await App.Admin();
        var (pc, client) = await App.Join("SHOP-PC", version: "1.1.462");
        var (dc, _) = await App.Join("DC01", "Windows Server 2016 Standard", "1.1.462");
        var (before, _) = await App.Join("OLD-PC", version: "1.1.461");
        var desk = await With(admin, "desk", 2, "seats.view", "seats.processes");
        var reader = await With(admin, "reader", 2, "seats.view", "seats.events");

        // Its own permission, the level in the computer's group, and a client that can.
        Assert.Equal(HttpStatusCode.Forbidden, await desk.GetAsync($"/api/clients/{pc}/tools/events").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await reader.GetAsync($"/api/clients/{dc}/tools/events").Status());

        var early = await admin.GetAsync($"/api/clients/{before}/tools/events");
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("1.1.462", await early.Error());

        // Asked for nothing in particular: every log, warnings and worse, the last 24 hours. A read, so no confirmation.
        var served = await App.Answer(pc, client, o => new
        {
            id = o.Text("id"),
            ok = true,
            columns = new[] { "log", "level", "at", "source", "id", "text" },
            more = true,
            warning = "The Security log could not be read.",
            rows = new[]
            {
                new[]
                {
                    "System",
                    "Error",
                    "2026-11-28T14:31:00Z",
                    "Service Control Manager",
                    "7031",
                    "The Print Spooler service terminated unexpectedly.",
                },
            },
        });
        var cold = await App.SignedIn(confirmed: false);
        var list = await cold.GetAsync($"/api/clients/{pc}/tools/events");
        Assert.True(list.IsSuccessStatusCode, await list.Content.ReadAsStringAsync());

        var order = await served;
        Assert.Equal((AccountOrder.Events, "System,Application,Security", "1,2,3", "24"),
            (order.Text("action"), order.Text("space"), order.Text("name"), order.Text("query")));

        var got = await list.Json();
        var first = got.GetProperty("events")[0];
        Assert.Equal(
            ("System", "Error", "Service Control Manager", 7031),
            (first.Text("log"), first.Text("level"), first.Text("source"), first.Number("id")));
        Assert.Equal((true, "The Security log could not be read."), (got.Is("more"), got.Text("warning")));

        // Only the logs, levels and times there are: anything else is left out, or the usual is used.
        served = await App.Answer(pc, client, o => new { id = o.Text("id"), ok = true, rows = Array.Empty<string[]>() });
        await reader.GetAsync($"/api/clients/{pc}/tools/events?logs=security,Setup&levels=4,2,9&hours=168").Ok();
        order = await served;
        Assert.Equal(("Security", "2,4", "168"), (order.Text("space"), order.Text("name"), order.Text("query")));

        served = await App.Answer(pc, client, o => new { id = o.Text("id"), ok = true, rows = Array.Empty<string[]>() });
        await reader.GetAsync($"/api/clients/{pc}/tools/events?hours=5000").Ok();
        Assert.Equal("24", (await served).Text("query"));
        Assert.DoesNotContain(
            App.Services.GetRequiredService<ActivityLog>().Recent(100),
            e => e.Action.StartsWith("tools.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_client_that_is_too_old_or_not_connected_says_so()
    {
        var admin = await App.Admin();
        var (old, _) = await App.Join("OLD-PC", version: "1.1.459");
        var (away, _) = await App.Join("AWAY-PC");

        var early = await admin.GetAsync($"/api/clients/{old}/tools/processes");
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Contains("1.1.460", await early.Error());

        var gone = await admin.GetAsync($"/api/clients/{away}/tools/services");
        Assert.Equal(HttpStatusCode.Conflict, gone.StatusCode);
        Assert.Contains("not connected", await gone.Error());
        Assert.Equal(HttpStatusCode.NotFound, await admin.GetAsync("/api/clients/nobody/tools/processes").Status());
    }
}
