using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

public sealed class WatchActionsTests : AppTests
{
    private const string AnyDesk = @"C:\Users\priya\Downloads\AnyDesk.exe";
    private const string PowerShell = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";

    private async Task<(HttpClient Admin, HttpClient Pc, string Id, string Program)> Start()
    {
        var admin = await App.SignedIn();
        await admin.LetComputersIn();
        var (pc, id) = await Computer("PC-SHOP");
        var form = new
        {
            name = "AnyDesk",
            end = true,
            matches = new[] { new { by = "name", value = "anydesk*.exe" }, new { by = "cmd", value = "--anydesk-install" } },
        };
        var program = await admin.PostAsJsonAsync("/api/devices/watch", form).Id();
        return (admin, pc, id, program);
    }

    private async Task<(HttpClient Client, string Id)> Computer(string computer, string os = "Windows 11 Pro")
    {
        var joined = await App.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.649" }).Json();
        var id = joined.Text("id");
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{joined.Text("secret")}");
        return (client, id);
    }

    private async Task<HttpClient> With(HttpClient admin, string name, params string[] permissions)
    {
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }).Id();
        var form = new { name = $"{name}s", color = "#5FD4A0", tier = 2, permissions, levels = TestPeople.WorkstationsOnly };
        await admin.PostAsJsonAsync($"/api/roles/{role}", form).Ok();
        App.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name }).Ok();
        var page = App.Page();
        await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" }).Ok();
        await page.Confirm($"{name} password");
        return page;
    }

    private static object ByFile(string program, bool ended = false, bool fileBlocked = false) => new
    {
        program,
        how = "started",
        path = AnyDesk,
        user = @"CONTOSO\priya",
        hash = "AB12",
        by = "name",
        value = "anydesk*.exe",
        ended,
        fileBlocked,
    };

    private static object ByCommand(string program, int pid, string started) => new
    {
        program,
        how = "started",
        path = PowerShell,
        user = @"CONTOSO\kim",
        command = "powershell --anydesk-install",
        by = "cmd",
        value = "--anydesk-install",
        pid,
        started,
    };

    private static async Task Report(HttpClient pc, object seen) =>
        (await pc.PostAsJsonAsync("/api/clients/seen", seen)).EnsureSuccessStatusCode();

    private static async Task<JsonElement> Bar(HttpClient page) => (await page.GetJson("/api/banners")).GetProperty("items");

    private static async Task<JsonElement> OnBar(HttpClient page) => (await Bar(page))[0].GetProperty("program");

    private static Task<HttpResponseMessage> End(HttpClient page, JsonElement seen) =>
        page.PostAsJsonAsync($"/api/devices/watch/seen/{seen.Text("id")}/end", new { });

    private static Task<HttpResponseMessage> Allow(HttpClient page, JsonElement seen, bool everywhere) =>
        page.PostAsJsonAsync($"/api/devices/watch/seen/{seen.Text("id")}/allow", new { everywhere });

    private static async Task<JsonElement> CheckIn(HttpClient pc, string computer = "PC-SHOP") => (await pc.PostAsJsonAsync(
        "/api/clients/checkin", new { computer, os = "Windows 11 Pro", version = "1.1.649" })
        .Json()).GetProperty("watch");

    private async Task<Task<List<JsonElement>>> Answering(string id, HttpClient pc, int count, Func<JsonElement, object> answer)
    {
        var commands = App.Services.GetRequiredService<ClientCommands>();
        var next = pc.PostAsync("/api/clients/next", null);
        while (!commands.Listening(id) && !next.IsCompleted)
        {
            await Task.Delay(10);
        }

        return Serve();

        async Task<List<JsonElement>> Serve()
        {
            var orders = new List<JsonElement>();
            while (true)
            {
                var order = await next.Json();
                orders.Add(order);
                if (orders.Count < count)
                {
                    next = pc.PostAsync("/api/clients/next", null);
                }

                await pc.PostAsJsonAsync("/api/clients/done", answer(order)).Ok();
                if (orders.Count == count)
                {
                    return orders;
                }
            }
        }
    }

    private static object Running(JsonElement order, params string[][] rows) => new
    {
        id = order.Text("id"),
        ok = true,
        columns = new[] { "name", "pid", "user", "cpu", "memory", "path" },
        rows,
    };

    private static object Done(JsonElement order, string? state = null) => new { id = order.Text("id"), ok = true, state };

    [Fact]
    public async Task Ending_one_seen_by_its_file_ends_that_file_of_that_user_only()
    {
        var (admin, pc, id, program) = await Start();
        await Report(pc, ByFile(program));
        var seen = await OnBar(admin);
        Assert.True(seen.Is("canEnd"));
        Assert.False(seen.Is("canAllow"));

        var served = await Answering(id, pc, 2, order => order.Text("action") == AccountOrder.Processes
            ? Running(
                order,
                ["AnyDesk.exe", "4312", @"CONTOSO\priya", "1", "1", AnyDesk],
                ["AnyDesk.exe", "5120", @"CONTOSO\kim", "1", "1", AnyDesk],
                ["AnyDesk.exe", "6001", @"CONTOSO\priya", "1", "1", @"C:\Program Files\AnyDesk\AnyDesk.exe"])
            : Done(order));
        var ended = await End(admin, seen);
        var orders = await served;

        Assert.True(ended.IsSuccessStatusCode, await ended.Content.ReadAsStringAsync());
        Assert.Equal(1, (await ended.Json()).Number("ended"));
        Assert.Equal((AccountOrder.EndProcess, "4312"), (orders[1].Text("action"), orders[1].Text("name")));

        // even empty it says the page asked, not Tools: one that already closed is fine then
        Assert.Equal("", orders[1].Text("started"));

        var after = await OnBar(admin);
        Assert.True(after.Is("ended"));
        Assert.False(after.Is("canEnd"));
        Assert.True(after.Is("canAllow"));
    }

    [Fact]
    public async Task Ending_one_seen_by_its_command_ends_the_exact_process_and_an_old_client_is_told_apart()
    {
        var (admin, pc, id, program) = await Start();
        await Report(pc, ByCommand(program, 9120, "638000000000000000"));
        var seen = await OnBar(admin);

        var served = await Answering(id, pc, 1, order => Done(order));
        await End(admin, seen).Ok();
        var order = Assert.Single(await served);
        Assert.Equal(("9120", "638000000000000000"), (order.Text("name"), order.Text("started")));

        // an older client didn't say which PowerShell it was
        App.Clock.Advance(TimeSpan.FromMinutes(3));
        await Report(pc, ByCommand(program, 0, ""));
        var old = (await Bar(admin)).EnumerateArray().Select(item => item.GetProperty("program")).Single(one => !one.Is("ended"));
        Assert.False(old.Is("canTell"));

        var refused = await End(admin, old);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("did not say which powershell.exe it was", await refused.Error());
    }

    [Fact]
    public async Task One_that_closed_by_itself_is_no_longer_running()
    {
        var (admin, pc, id, program) = await Start();
        await Report(pc, ByCommand(program, 9120, "638000000000000000"));
        var seen = await OnBar(admin);

        var served = await Answering(id, pc, 1, order => Done(order, AccountAnswer.Gone));
        var answer = await End(admin, seen).Json();
        await served;

        Assert.Equal(0, answer.Number("ended"));

        var after = await OnBar(admin);
        Assert.True(after.Is("gone"));
        Assert.False(after.Is("ended"));
    }

    [Fact]
    public async Task Each_action_takes_its_own_permission_and_a_server_is_not_for_someone_with_workstations_only()
    {
        var (admin, pc, _, program) = await Start();
        var (server, _) = await Computer("SRV-FILES", "Windows Server 2022 Standard");
        await Report(server, ByFile(program));
        var onServer = await OnBar(admin);
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        await Report(pc, ByFile(program, ended: true));
        var onPc = (await Bar(admin))
            .EnumerateArray()
            .Select(item => item.GetProperty("program"))
            .Single(one => one.Text("computer") == "PC-SHOP");

        var desk = await With(admin, "desk", "seats.view", "seats.processes", "alerts.banner");
        Assert.Equal(HttpStatusCode.Forbidden, await End(desk, onServer).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await Allow(desk, onPc, everywhere: false).Status());
        Assert.All((await Bar(desk)).EnumerateArray(), item =>
        {
            Assert.False(item.GetProperty("program").Is("canEnd"));
            Assert.False(item.GetProperty("program").Is("canAllow"));
        });
    }

    [Fact]
    public async Task One_allowed_on_a_computer_is_left_alone_there_and_nowhere_else_until_it_is_removed()
    {
        var (admin, pc, _, program) = await Start();
        var (other, _) = await Computer("PC-FRONT");
        var before = await CheckIn(pc);
        var stamp = before.Text("stamp");
        await Report(pc, ByFile(program, ended: true, fileBlocked: true));

        await Allow(admin, await OnBar(admin), everywhere: false).Ok();
        var after = await CheckIn(pc);
        var elsewhere = await CheckIn(other, "PC-FRONT");
        var allowed = after.Items("programs").Single(p => p.Text("id") == program).GetProperty("allow")[0];

        Assert.NotEqual(stamp, after.Text("stamp"));
        Assert.Equal((AnyDesk, "AB12"), (allowed.Text("path"), allowed.Text("hash")));
        Assert.Equal(stamp, elsewhere.Text("stamp")); // the others have nothing new to look for

        App.Clock.Advance(TimeSpan.FromMinutes(3));
        var alerts = (await Bar(admin)).GetArrayLength();
        await Report(pc, ByFile(program));
        Assert.Equal(alerts, (await Bar(admin)).GetArrayLength());

        // stopped anyway by a client that didn't know yet
        await Report(pc, ByFile(program, ended: true));
        Assert.Equal(alerts + 1, (await Bar(admin)).GetArrayLength());

        var list = await admin.GetJson("/api/devices/watch");
        var row = list.Items("programs").Single(p => p.Text("id") == program).GetProperty("allowed")[0];
        Assert.Equal("PC-SHOP", row.Text("computer"));

        await admin.PostAsync($"/api/devices/watch/allowed/{row.Text("id")}/delete", null).Ok();
        Assert.Equal(stamp, (await CheckIn(pc)).Text("stamp"));
    }

    [Fact]
    public async Task One_allowed_on_all_computers_reaches_every_client()
    {
        var (admin, pc, _, program) = await Start();
        var (other, _) = await Computer("PC-FRONT");
        await Report(pc, ByFile(program, ended: true));

        await Allow(admin, await OnBar(admin), everywhere: true).Ok();

        foreach (var watch in new[] { await CheckIn(pc), await CheckIn(other, "PC-FRONT") })
        {
            var sent = watch.Items("programs").Single(p => p.Text("id") == program);
            Assert.Single(sent.Items("allow"));
        }
    }

    [Fact]
    public async Task A_blocked_file_is_said_on_the_bar_and_in_the_list()
    {
        var (admin, pc, _, program) = await Start();
        await Report(pc, ByFile(program, ended: true, fileBlocked: true));
        await Report(pc, new
        {
            program,
            how = "arrived",
            path = @"C:\Users\kim\Downloads\AnyDesk.exe",
            by = "name",
            value = "anydesk*.exe",
            fileBlocked = true,
        });

        var items = (await Bar(admin)).EnumerateArray().ToList();
        var rows = (await admin.GetJson("/api/devices/watch")).Items("seen");

        Assert.Equal(2, items.Count);
        Assert.All(items, item => Assert.True(item.GetProperty("program").Is("fileBlocked")));
        Assert.All(items, item => Assert.Contains("The client blocked the file, so it cannot be started.", item.Text("text")));
        Assert.All(rows, row => Assert.True(row.Is("fileBlocked")));
    }
}
