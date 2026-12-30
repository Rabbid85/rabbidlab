using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ClientsTests : AppTests
{
    private async Task<(string Id, string Secret, bool Approved)> Join(string computer = "CONTOSO-LT-022")
    {
        var r = await App.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version = "0.2.0" });
        r.EnsureSuccessStatusCode();
        var j = await r.Json();
        return (j.Text("id"), j.Text("secret"), j.Is("approved"));
    }

    private async Task<HttpResponseMessage> CheckIn(string id, string secret, string? user = @"CONTOSO\jreyes")
    {
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        return await client.PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = "CONTOSO-LT-022",
            os = "Windows 11 Pro",
            version = "0.2.0",
            user,
        });
    }

    [Fact]
    public async Task A_computer_joins_with_just_the_address_and_waits_until_someone_lets_it_in()
    {
        var admin = await App.SignedIn();

        var (id, secret, approved) = await Join();
        var waiting = await CheckIn(id, secret).Json();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        var letIn = await CheckIn(id, secret).Json();
        var listed = Assert.Single((await admin.GetJson("/api/clients")).EnumerateArray());

        Assert.False(approved);
        Assert.False(waiting.Is("approved"));
        Assert.True(letIn.Is("approved"));
        Assert.Equal(@"CONTOSO\jreyes", listed.Text("user"));
        Assert.True(listed.Is("online"));
    }

    [Fact]
    public async Task The_name_on_peoples_computers_names_the_client_and_its_entries_in_Installed_apps()
    {
        var settings = App.Services.GetRequiredService<SettingsStore>();
        var (id, secret, _) = await Join();
        static string? Entry(JsonElement lab) =>
            lab.TryGetProperty("entry", out var entry) && entry.ValueKind == JsonValueKind.String ? entry.GetString() : null;

        settings.Change(s => s.LabName = "North Lab");
        var labOnly = (await CheckIn(id, secret).Json()).GetProperty("lab");
        settings.Change(s => s.ClientName = "Contoso");
        var named = (await CheckIn(id, secret).Json()).GetProperty("lab");

        Assert.Equal("North Lab", labOnly.Text("name"));
        Assert.Null(Entry(labOnly)); // the client keeps Rabbid Lab Client
        Assert.Equal("Contoso", named.Text("name"));
        Assert.Equal("Contoso Client", Entry(named));
        Assert.Equal($"Contoso Server ({Product.Name})", InstallEntry.Server("Contoso"));
        Assert.Equal($"{Product.Name} Server", InstallEntry.Server(null));
    }

    [Fact]
    public async Task A_rejected_computer_stays_listed_is_told_so_and_cannot_join_again_until_it_is_allowed()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();

        await admin.PostAsync($"/api/clients/{id}/reject", null).Ok();
        var told = await CheckIn(id, secret).Json();
        var listed = Assert.Single((await admin.GetJson("/api/clients")).EnumerateArray());

        // The same computer asking to join again is turned away, and no second row appears.
        var again = await App.CreateClient().PostAsJsonAsync("/api/clients/join", new
        {
            computer = "contoso-lt-022",
            os = "Windows 11 Pro",
            version = "0.2.0",
        });

        Assert.False(told.Is("approved"));
        Assert.True(told.Is("rejected"));
        Assert.NotEqual(JsonValueKind.Null, listed.GetProperty("rejected").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.True((await again.Refusal()).Is("rejected"));
        Assert.Single((await admin.GetJson("/api/clients")).EnumerateArray());

        // Rejecting is for a computer that waits: not twice.
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync($"/api/clients/{id}/reject", null).Status());

        await admin.PostAsync($"/api/clients/{id}/allow", null).Ok();
        Assert.False((await CheckIn(id, secret).Json()).Is("rejected"));

        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();

        // Nor for one that has been let in.
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync($"/api/clients/{id}/reject", null).Status());
        Assert.True((await CheckIn(id, secret).Json()).Is("approved"));
    }

    [Fact]
    public async Task A_decommissioned_computer_leaves_the_list_its_client_is_told_to_uninstall_and_its_history_is_kept()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        await CheckIn(id, secret).Ok();

        await admin.PostAsync($"/api/clients/{id}/decommission", null).Ok();
        Assert.Empty((await admin.GetJson("/api/clients")).EnumerateArray());

        var gone = Assert.Single((await admin.GetJson("/api/clients/gone")).EnumerateArray());
        Assert.Equal("CONTOSO-LT-022", gone.Text("computer"));
        Assert.Equal(JsonValueKind.Null, gone.GetProperty("left").ValueKind);

        // What was kept about it can still be read, and nothing can be done to it as a computer in Devices.
        Assert.Equal(HttpStatusCode.OK, await admin.GetAsync($"/api/clients/{id}/activity").Status());
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true }).Status());

        // Recommissioned before its client was told: back as it was, with the secret it had.
        await admin.PostAsync($"/api/clients/{id}/recommission", null).Ok();
        var back = await CheckIn(id, secret).Json();
        Assert.True(back.Is("approved"));
        Assert.False(back.Is("uninstall"));
        Assert.Empty((await admin.GetJson("/api/clients/gone")).EnumerateArray());

        // Decommissioned again: its client is told to uninstall each time it checks in, and from then on it only comes back by being installed again.
        await admin.PostAsync($"/api/clients/{id}/decommission", null).Ok();
        var order = await CheckIn(id, secret).Json();
        Assert.True(order.Is("uninstall"));
        Assert.False(order.Is("approved"));
        Assert.True((await CheckIn(id, secret).Json()).Is("uninstall"));
        Assert.NotEqual(
            JsonValueKind.Null,
            Assert.Single((await admin.GetJson("/api/clients/gone")).EnumerateArray()).GetProperty("left").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, await admin.PostAsync($"/api/clients/{id}/recommission", null).Status());

        // The client installed again: the same computer, pending approval, with a new secret. The old one no longer works.
        var (id2, secret2, approved) = await Join();
        Assert.Equal(id, id2);
        Assert.False(approved);
        Assert.NotEqual(secret, secret2);
        Assert.Equal(HttpStatusCode.Unauthorized, await CheckIn(id, secret).Status());
        Assert.Empty((await admin.GetJson("/api/clients/gone")).EnumerateArray());
        Assert.Equal(
            JsonValueKind.Null,
            Assert.Single((await admin.GetJson("/api/clients")).EnumerateArray()).GetProperty("approved").ValueKind);

        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();
        Assert.Contains("Decommissioned CONTOSO-LT-022", log);
        Assert.Contains("was told to uninstall", log);
        Assert.Contains("connected again after it was decommissioned", log);
    }

    [Fact]
    public async Task A_decommissioned_computer_that_is_removed_is_gone_for_good()
    {
        var admin = await App.SignedIn();
        var (id, _, _) = await Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();

        // A computer that waits is not decommissioned: it is rejected or removed.
        var (waiting, _, _) = await Join("CONTOSO-LT-023");
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync($"/api/clients/{waiting}/decommission", null).Status());

        await admin.PostAsync($"/api/clients/{id}/decommission", null).Ok();
        await admin.PostAsync($"/api/clients/{id}/remove", null).Ok();
        Assert.Empty((await admin.GetJson("/api/clients/gone")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, await admin.GetAsync($"/api/clients/{id}/activity").Status());

        var (fresh, _, _) = await Join();
        Assert.NotEqual(id, fresh);
    }

    [Fact]
    public async Task New_computers_are_seen_rejected_and_decommissioned_only_by_roles_that_may()
    {
        var admin = await App.SignedIn();
        var (waiting, _, _) = await Join("CONTOSO-LT-030");
        var (inside, _, _) = await Join("CONTOSO-LT-031");
        await admin.PostAsync($"/api/clients/{inside}/approve", null).Ok();

        // View computers alone: the one that waits is not shown.
        var viewer = await admin.AddPersonWith("viewer", "seats.view");
        Assert.Equal(new[] { "CONTOSO-LT-031" }, (await viewer.GetJson("/api/clients")).EnumerateArray().Select(c => c.Text("computer")));
        Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsync($"/api/clients/{waiting}/reject", null).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsync($"/api/clients/{inside}/decommission", null).Status());

        // Approve new computers brings View new computers with it, and neither rejects nor decommissions.
        var desk = await admin.AddPersonWith("desk", "seats.view", "seats.approve");
        Assert.Contains(
            "seats.new",
            (await admin.GetJson("/api/roles"))
                .Items("roles")
                .First(r => r.Text("name") == "desks")
                .Items("permissions")
                .Select(p => p.GetString()));
        Assert.Equal(2, (await desk.GetJson("/api/clients")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, await desk.PostAsync($"/api/clients/{waiting}/reject", null).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await desk.PostAsync($"/api/clients/{inside}/decommission", null).Status());

        // Each of the two with its own permission.
        var keeper = await admin.AddPersonWith("keeper", "seats.view", "seats.reject", "seats.decommission");
        await keeper.PostAsync($"/api/clients/{waiting}/reject", null).Ok();
        await keeper.PostAsync($"/api/clients/{inside}/decommission", null).Ok();
        await keeper.PostAsync($"/api/clients/{inside}/recommission", null).Ok();

        // Removing stays its own.
        Assert.Equal(HttpStatusCode.Forbidden, await keeper.PostAsync($"/api/clients/{inside}/remove", null).Status());
    }

    [Fact]
    public async Task Uninstalling_the_client_is_locked_until_someone_allows_it_and_only_for_an_hour()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();

        var locked = await CheckIn(id, secret).Json();
        var allowedBy = await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true }).Json();
        var allowed = await CheckIn(id, secret).Json();
        var listed = Assert.Single((await admin.GetJson("/api/clients")).EnumerateArray());
        App.Clock.Advance(TimeSpan.FromMinutes(61));
        var expired = await CheckIn(id, secret).Json();
        admin = await App.SignedIn();
        await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true, now = true }).Ok();
        var ordered = await CheckIn(id, secret).Json();
        var onlyOnce = await CheckIn(id, secret).Json();
        await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = false }).Ok();
        var lockedAgain = await CheckIn(id, secret).Json();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer", password = "viewer password" }).Ok();
        var viewer = App.Page();
        await viewer.PostAsJsonAsync("/api/signin", new { username = "viewer", password = "viewer password" }).Ok();
        var refused = await viewer.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true });
        var missing = await admin.PostAsJsonAsync("/api/clients/nobody/removal", new { allow = true });

        Assert.Equal(JsonValueKind.Null, locked.GetProperty("removalUntil").ValueKind);
        Assert.False(locked.Is("uninstall"));
        Assert.Equal(JsonValueKind.String, allowedBy.GetProperty("removalUntil").ValueKind);
        Assert.Equal(JsonValueKind.String, allowed.GetProperty("removalUntil").ValueKind);
        Assert.False(allowed.Is("uninstall")); // allowed isn't ordered
        Assert.Equal(JsonValueKind.String, listed.GetProperty("removalUntil").ValueKind);
        Assert.Equal(JsonValueKind.Null, expired.GetProperty("removalUntil").ValueKind);
        Assert.True(ordered.Is("uninstall"));
        Assert.False(onlyOnce.Is("uninstall"));
        Assert.Equal(JsonValueKind.Null, lockedAgain.GetProperty("removalUntil").ValueKind);

        // no role of theirs has a level in its group, so it is not there for them
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task A_removed_computer_or_a_wrong_secret_is_turned_away()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();

        var wrongSecret = await CheckIn(id, "not the secret");
        await admin.PostAsync($"/api/clients/{id}/remove", null).Ok();
        var removed = await CheckIn(id, secret);

        Assert.Equal(HttpStatusCode.Unauthorized, wrongSecret.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, removed.StatusCode);
    }

    [Fact]
    public async Task Joining_again_while_waiting_replaces_the_old_entry_and_a_flood_of_joins_is_slowed()
    {
        var admin = await App.SignedIn();
        await Join();
        await Join();
        var listed = (await admin.GetJson("/api/clients")).GetArrayLength();
        for (var i = 0; i < 28; i++)
        {
            await App.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = $"PC-{i}" });
        }

        var flood = await App.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "PC-LAST" });

        Assert.Equal(1, listed);
        Assert.Equal((HttpStatusCode) 429, flood.StatusCode);
    }

    [Fact]
    public async Task Without_approval_computers_join_straight_away_and_go_offline_when_they_stop_checking_in()
    {
        var admin = await App.SignedIn();
        await admin.LetComputersIn();
        var (_, _, approved) = await Join();

        App.Clock.Advance(TimeSpan.FromMinutes(4));
        var listed = Assert.Single((await (await App.SignedIn()).GetJson("/api/clients")).EnumerateArray());

        Assert.True(approved);
        Assert.False(listed.Is("online"));
    }

    [Fact]
    public async Task What_a_client_says_about_itself_is_kept_short()
    {
        var admin = await App.SignedIn();
        var joined = await App.CreateClient().PostAsJsonAsync("/api/clients/join", new
        {
            computer = "CONTOSO-LT-022",
            os = new string('o', 5000),
            version = new string('v', 5000),
        }).Json();
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "RabbidLab-Client", $"{joined.Text("id")}:{joined.Text("secret")}");

        await client.PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = new string('c', 5000),
            os = new string('O', 5000),
            user = new string('u', 5000),
        }).Ok();
        var listed = Assert.Single((await admin.GetJson("/api/clients")).EnumerateArray());

        Assert.Equal("CONTOSO-LT-022", listed.Text("computer")); // a name that long isn't a computer's
        Assert.Equal(new string('O', 128), listed.Text("os"));
        Assert.Equal(new string('v', 128), listed.Text("version"));
        Assert.Equal(new string('u', 128), listed.Text("user"));
        Assert.True(new FileInfo(Path.Combine(Data, "clients.json")).Length < 4000);
    }

    [Fact]
    public async Task A_removed_computer_s_open_request_ends_and_nothing_is_kept_for_it()
    {
        var admin = await App.SignedIn();
        await admin.LetComputersIn();
        var (id, secret, _) = await Join();
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        var commands = App.Services.GetRequiredService<ClientCommands>();

        var waiting = client.PostAsync("/api/clients/next", null);
        while (!commands.Listening(id))
        {
            await Task.Delay(10);
        }

        await admin.PostAsync($"/api/clients/{id}/remove", null).Ok();
        var ended = await waiting.WaitAsync(TimeSpan.FromSeconds(10)); // not the 50 seconds it would otherwise be held

        Assert.Equal(HttpStatusCode.NoContent, ended.StatusCode);
        Assert.False(commands.Listening(id));
    }

    [Fact]
    public async Task Only_people_allowed_to_see_clients_or_change_their_settings()
    {
        await App.SignedIn();
        App.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Ok();

        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/clients").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/clients/settings").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.PostAsJsonAsync("/api/clients/settings", new { approve = false }).Status());
    }
    // A check-in as clients send it since uninstall codes: the hash of the check value it holds, and when the code was typed.
    private async Task<JsonElement> CheckInSaying(string id, string secret, string? code = null, string? codeUsed = null)
    {
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        var response = await client.PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = "CONTOSO-LT-022",
            os = "Windows 11 Pro",
            version = "1.1.152",
            code,
            codeUsed,
        });
        response.EnsureSuccessStatusCode();
        return await response.Json();
    }

    [Fact]
    public async Task Each_computer_has_an_uninstall_code_an_admin_can_show_and_the_computer_can_check_offline()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        var (other, _, _) = await Join("CONTOSO-LT-023");

        var first = await CheckInSaying(id, secret);
        var check = first.Text("code");
        var shown = await admin.PostAsync($"/api/clients/{id}/code", null).Json();
        var code = shown.Text("code");
        await CheckInSaying(id, secret, code: check.Split(':')[1]);
        var again = await admin.PostAsync($"/api/clients/{id}/code", null).Json();
        var others = (await admin.PostAsync($"/api/clients/{other}/code", null).Json()).Text("code");
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();

        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{5}(-[0-9A-HJKMNP-TV-Z]{5}){3}$", code);
        Assert.False(shown.Is("held"));
        Assert.True(again.Is("held"));
        Assert.Equal(code, again.Text("code"));
        Assert.NotEqual(code, others);
        Assert.Equal(30, first.Number("unlockAfterDays"));

        // The computer's side: only the right code passes the check, typed however.
        Assert.True(RabbidLab.Client.UninstallCode.Matches(code, check));
        Assert.True(RabbidLab.Client.UninstallCode.Matches(" " + code.ToLowerInvariant().Replace("-", " "), check));
        Assert.False(RabbidLab.Client.UninstallCode.Matches(others, check));
        Assert.False(RabbidLab.Client.UninstallCode.Matches(code[..^1], check));
        Assert.False(RabbidLab.Client.UninstallCode.Matches(code, null));
        Assert.DoesNotContain(code.Replace("-", ""), await File.ReadAllTextAsync(Path.Combine(Data, "clients.json")));
        Assert.Contains("Viewed the uninstall code for CONTOSO-LT-022", log);
    }

    [Fact]
    public async Task Using_the_code_is_logged_once_and_showing_it_needs_the_right_to_remove_computers()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        App.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Ok();
        var used = DateTime.UtcNow.AddSeconds(-20).ToString("o");

        await CheckInSaying(id, secret, codeUsed: used);
        await CheckInSaying(id, secret, codeUsed: used);
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();

        // no level in its group: not there for them
        Assert.Equal(HttpStatusCode.NotFound, await user.PostAsync($"/api/clients/{id}/code", null).Status());
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync("/api/clients/nobody/code", null).Status());
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(log, "Uninstall code used on CONTOSO-LT-022"));
    }

    [Fact]
    public async Task The_lock_letting_go_after_30_days_offline_is_turned_off_in_the_computer_s_policy_without_changing_approval()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();

        await admin.PostAsJsonAsync("/api/devices/policies/workstations", new { unlock = 0 }).Ok();
        var off = await CheckInSaying(id, secret);
        var settings = await admin.GetJson("/api/clients/settings");
        await admin.LetComputersIn();
        var after = await admin.GetJson("/api/clients/settings");

        Assert.Equal(0, off.Number("unlockAfterDays"));
        Assert.True(settings.Is("approve"));
        Assert.False(after.Is("approve"));
        Assert.Equal(0, (await CheckInSaying(id, secret)).Number("unlockAfterDays"));
    }
    [Fact]
    public async Task A_client_that_says_its_service_is_stopping_is_offline_at_once_until_it_checks_in_again()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        await CheckInSaying(id, secret);
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        var stranger = App.CreateClient();
        stranger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:not-its-secret");
        async Task<bool> Online() => (await admin.GetJson("/api/clients"))[0].Is("online");

        var before = await Online();
        var refused = await stranger.PostAsJsonAsync("/api/clients/bye", new { computer = "CONTOSO-LT-022" });
        var stillOn = await Online();
        await client.PostAsJsonAsync("/api/clients/bye", new { computer = "CONTOSO-LT-022" }).Ok();
        var stopped = await Online();
        await CheckInSaying(id, secret);
        var back = await Online();

        Assert.True(before);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.True(stillOn);
        Assert.False(stopped);
        Assert.True(back);
    }

    [Fact]
    public async Task An_ordered_uninstall_ends_its_allowance_so_a_client_installed_again_is_locked()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true, now = true }).Ok();
        static bool Allowed(JsonElement answer) =>
            answer.TryGetProperty("removalUntil", out var until) && until.ValueKind == JsonValueKind.String;

        var ordered = await CheckInSaying(id, secret);
        var installedAgain = await CheckInSaying(id, secret);

        Assert.True(ordered.Is("uninstall"));
        Assert.True(Allowed(ordered));
        Assert.False(installedAgain.Is("uninstall"));
        Assert.False(Allowed(installedAgain));
    }
    [Fact]
    public async Task Errors_a_client_sends_add_up_show_on_its_computer_and_can_be_cleared()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        object Problem(string area, string message, int count) => new { area, message, at = DateTime.UtcNow.ToString("o"), count };
        async Task Send(params object[] problems) => (await client.PostAsJsonAsync("/api/clients/checkin", new
        {
            computer = "CONTOSO-LT-022",
            os = "Windows 11 Pro",
            version = "1.1.203",
            problems,
        })).EnsureSuccessStatusCode();
        JsonElement Errors(JsonElement list) => list[0].GetProperty("problems");

        // Waiting for approval: not kept, so a computer nobody let in can't fill the list.
        await Send(Problem("update", "Could not download client 1.1.203 from the server.", 1));
        Assert.Equal(0, Errors(await admin.GetJson("/api/clients")).GetArrayLength());

        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        await Send(
            Problem("windows-update", "Windows Update scan failed: busy (0x80240016)", 2),
            Problem("inventory", new string('x', 1000), 1));
        await Send(Problem("windows-update", "Windows Update scan failed: busy (0x80240016)", 3));
        var errors = Errors(await admin.GetJson("/api/clients"));
        Assert.Equal(2, errors.GetArrayLength());

        var windowsUpdate = errors.EnumerateArray().Single(e => e.Text("area") == "windows-update");
        Assert.Equal(5, windowsUpdate.Number("count")); // the same one again counts up, not a new line
        Assert.Equal(Clients.MostProblemText, errors.EnumerateArray().Single(e => e.Text("area") == "inventory").Text("message").Length);

        await admin.PostAsync($"/api/clients/{id}/problems/clear", null).Ok();
        Assert.Equal(0, Errors(await admin.GetJson("/api/clients")).GetArrayLength());
        Assert.Contains("Cleared the errors on CONTOSO-LT-022", await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync());
    }

    // A computer's inventory, as its client sends it.
    private async Task<HttpResponseMessage> SendInventory(string id, string secret, object inventory)
    {
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        return await client.PostAsJsonAsync("/api/clients/inventory", inventory);
    }

    private static object Inventory(string chrome, bool missing) => new
    {
        manufacturer = "Dell Inc.",
        model = "OptiPlex 7090",
        serial = "J8K2LM3",
        processor = "Intel Core i7-11700",
        memory = 34359738368L,
        started = DateTime.UtcNow.AddDays(-3),
        restartNeeded = missing,
        antivirus = !missing,
        bitLocker = missing,
        disks = new[]
        {
            new { name = "C:", total = 500_000_000_000L, free = 200_000_000_000L },
            new { name = "D:", total = 1_000_000_000_000L, free = 10_000_000_000L },
        },
        software = new[]
        {
            new { name = "Google Chrome", version = chrome, publisher = "Google LLC", installed = "2026-10-02" },
            new { name = "7-Zip 24.08 (x64)", version = "24.08", publisher = "Igor Pavlov", installed = "2026-01-15" },
        },
        updates = new[] { new { kb = "KB5045935", title = "Servicing Stack Update", kind = "Update", installed = "2026-10-14" } },
        missing = missing
            ? new[] { new { kb = "KB5046617", title = "2026-11 Cumulative Update for Windows 11", kind = "Security Updates" } }
            : [],
        missingChecked = DateTime.UtcNow,
    };

    [Fact]
    public async Task A_computers_client_sends_its_inventory_and_the_list_and_the_computer_show_it()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        var waiting = await SendInventory(id, secret, Inventory("131.0", true));
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();

        await SendInventory(id, secret, Inventory("131.0", true)).Ok();
        var row = (await admin.GetJson("/api/clients"))[0].GetProperty("inventory");
        var whole = (await admin.GetJson($"/api/clients/{id}/inventory")).GetProperty("inventory");

        Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        Assert.Equal("OptiPlex 7090", row.Text("model"));
        Assert.Equal(40, row.Number("disk"));
        Assert.Equal(1, row.Number("missing"));
        Assert.True(row.Is("restartNeeded"));
        Assert.False(row.Is("antivirus"));
        Assert.True(row.Is("bitLocker"));
        Assert.Equal(2, row.Number("software"));
        Assert.Equal(2, whole.Items("software").Count);
        Assert.Equal("KB5046617", whole.GetProperty("missing")[0].Text("kb"));
        Assert.True(File.Exists(Path.Combine(Data, "Inventory", id + ".json")));

        // Windows Update history by name, then a restarted client that hasn't scanned yet: the last answer and history stay.
        await SendInventory(id, secret, new
        {
            model = "OptiPlex 7090",
            missing = new[] { new { kb = "KB5046617", title = "2026-11 Cumulative Update" } },
            missingChecked = DateTime.UtcNow,
            history = new[]
            {
                new
                {
                    title = "2026-11 Cumulative Update for Windows 11 (KB5132688)",
                    kb = "KB5132688",
                    date = DateTime.UtcNow.AddDays(-4),
                    result = "installed",
                },
            },
        }).Ok();
        await SendInventory(id, secret, new { model = "OptiPlex 7090", disks = Array.Empty<object>() }).Ok();
        var kept = (await admin.GetJson($"/api/clients/{id}/inventory")).GetProperty("inventory");
        Assert.Equal("KB5132688", kept.GetProperty("history")[0].Text("kb"));

        var after = (await admin.GetJson("/api/clients"))[0].GetProperty("inventory");
        Assert.Equal(1, after.Number("missing"));
        Assert.NotEqual(JsonValueKind.Null, after.GetProperty("missingChecked").ValueKind);
    }

    [Fact]
    public async Task Group_Policy_results_come_with_the_inventory_are_cut_to_size_and_stay_when_a_report_comes_without_them()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        var gpo = (int policies, string? why) => new
        {
            id = $"{{{policies:D8}-0000-0000-0000-000000000000}}",
            name = $"GPO {policies}",
            link = "contoso.com/Workstations",
            why,
        };
        await SendInventory(id, secret, new
        {
            model = "OptiPlex 7090",
            groupPolicy = new
            {
                @checked = DateTime.UtcNow,
                computer = new
                {
                    who = @"CONTOSO\CONTOSO-LT-022$",
                    som = "contoso.com/Workstations",
                    refreshed = DateTime.UtcNow.AddMinutes(-5),
                    took = 2.4,
                    applied = Enumerable.Range(1, 80).Select(n => gpo(n, null)),
                    denied = new[] { gpo(90, "made up") },
                },
                user = new { who = @"CONTOSO\mcole", applied = new[] { gpo(91, null) }, denied = Array.Empty<object>() },
                errors = new[]
                {
                    new { when = DateTime.UtcNow, source = "Drive Maps", text = new string('x', 900), warning = false },
                    new { when = DateTime.UtcNow, source = "Registry", text = "slow", warning = true },
                },
                local = new { minLength = 14, firewall = "On", rdp = "Off", lockout = -3 },
            },
        }).Ok();
        await SendInventory(id, secret, new { model = "OptiPlex 7090" }).Ok();

        var groupPolicy = (await admin.GetJson($"/api/clients/{id}/inventory")).GetProperty("inventory").GetProperty("groupPolicy");
        var row = (await admin.GetJson("/api/clients"))[0].GetProperty("inventory").GetProperty("gp");
        Assert.Equal(Inventories.MaxGpos, groupPolicy.GetProperty("computer").Items("applied").Count);
        Assert.Equal("empty", groupPolicy.GetProperty("computer").GetProperty("denied")[0].Text("why"));
        Assert.Equal(400, groupPolicy.GetProperty("errors")[0].Text("text").Length);
        Assert.Equal(JsonValueKind.Null, groupPolicy.GetProperty("local").GetProperty("lockout").ValueKind);
        Assert.Equal(Inventories.MaxGpos, row.Number("computer"));
        Assert.Equal(1, row.Number("user"));
        Assert.Equal(1, row.Number("errors"));
        Assert.Equal(1, row.Number("warnings"));
        Assert.Equal("contoso.com/Workstations", row.Text("som"));
        Assert.Contains(row.Items("gpos"), g => g.GetString() == "{00000091-0000-0000-0000-000000000000}");
    }

    [Fact]
    public async Task Software_and_updates_are_listed_across_computers_and_go_when_a_computer_is_removed()
    {
        var admin = await App.SignedIn();
        var (one, oneSecret, _) = await Join();
        var (two, twoSecret, _) = await Join("CONTOSO-LT-023");
        await admin.PostAsync($"/api/clients/{one}/approve", null).Ok();
        await admin.PostAsync($"/api/clients/{two}/approve", null).Ok();
        await SendInventory(one, oneSecret, Inventory("131.0", true)).Ok();
        await SendInventory(two, twoSecret, Inventory("130.2", false)).Ok();

        var software = await admin.GetJson("/api/devices/software");
        var updates = await admin.GetJson("/api/devices/updates");
        await admin.PostAsync($"/api/clients/{two}/remove", null).Ok();
        var after = await admin.GetJson("/api/devices/software");

        var chrome = software.EnumerateArray().Single(s => s.Text("name") == "Google Chrome");
        Assert.Equal(2, software.GetArrayLength());
        Assert.Equal(2, chrome.Items("computers").Count);
        Assert.Equal(["130.2", "131.0"], chrome.Items("versions").Select(v => v.GetString()));

        var cumulative = updates.EnumerateArray().Single(u => u.Text("kb") == "KB5046617");
        Assert.Single(cumulative.Items("missing"));
        Assert.Equal(2, updates.EnumerateArray().Single(u => u.Text("kb") == "KB5045935").Items("installed").Count);
        Assert.Single(after.EnumerateArray().Single(s => s.Text("name") == "Google Chrome").Items("computers"));
        Assert.False(File.Exists(Path.Combine(Data, "Inventory", two + ".json")));
    }

    [Fact]
    public async Task Inventory_is_cut_to_size_and_only_for_people_who_may_see_computers()
    {
        var admin = await App.SignedIn();
        var (id, secret, _) = await Join();
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        App.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = App.Page();
        await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" }).Ok();

        await SendInventory(id, secret, new
        {
            model = new string('m', 5000),
            software = new[] { new { name = new string('n', 5000) }, new { name = " " } },
        }).Ok();
        var whole = (await admin.GetJson($"/api/clients/{id}/inventory")).GetProperty("inventory");

        Assert.Equal(Inventories.MaxText, whole.Text("model").Length);
        Assert.Single(whole.Items("software"));
        Assert.Equal(Inventories.MaxText, whole.GetProperty("software")[0].Text("name").Length);
        Assert.Equal(
            JsonValueKind.Null,
            (await admin.GetJson("/api/clients"))[0].GetProperty("inventory").GetProperty("missing").ValueKind);

        // no level in its group: not there for them
        Assert.Equal(HttpStatusCode.NotFound, await user.GetAsync($"/api/clients/{id}/inventory").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/devices/software").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await user.GetAsync("/api/devices/updates").Status());
    }
}
