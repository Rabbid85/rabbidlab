using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Computers with the Rabbid Lab client: joining, checking in, and what admins do with them.</summary>
public sealed class ClientsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-clients-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public ClientsTests()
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

    private async Task<(string Id, string Secret, bool Approved)> Join(string computer = "AMW-LT-022")
    {
        var r = await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os = "Windows 11 Pro", version = "0.2.0" });
        r.EnsureSuccessStatusCode();
        var j = await Json(r);
        return (j.GetProperty("id").GetString()!, j.GetProperty("secret").GetString()!, j.GetProperty("approved").GetBoolean());
    }

    private async Task<HttpResponseMessage> CheckIn(string id, string secret, string? user = @"AMW\jreyes")
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        return await client.PostAsJsonAsync("/api/clients/checkin", new { computer = "AMW-LT-022", os = "Windows 11 Pro", version = "0.2.0", user });
    }

    [Fact]
    public async Task A_computer_joins_with_just_the_address_and_waits_until_someone_lets_it_in()
    {
        var admin = await app.SignedIn();

        var (id, secret, approved) = await Join();
        var waiting = await Json(await CheckIn(id, secret));
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        var letIn = await Json(await CheckIn(id, secret));
        var listed = Assert.Single((await Json(await admin.GetAsync("/api/clients"))).EnumerateArray());

        Assert.False(approved);
        Assert.False(waiting.GetProperty("approved").GetBoolean());
        Assert.True(letIn.GetProperty("approved").GetBoolean());
        Assert.Equal(@"AMW\jreyes", listed.GetProperty("user").GetString());
        Assert.True(listed.GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task The_name_on_peoples_computers_names_the_client_and_its_entries_in_Installed_apps()
    {
        var settings = app.Services.GetRequiredService<SettingsStore>();
        var (id, secret, _) = await Join();
        static string? Entry(JsonElement lab) => lab.TryGetProperty("entry", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

        settings.Change(s => s.LabName = "Wiles Lab");
        var labOnly = (await Json(await CheckIn(id, secret))).GetProperty("lab");
        settings.Change(s => s.ClientName = "Contoso");
        var named = (await Json(await CheckIn(id, secret))).GetProperty("lab");

        Assert.Equal("Wiles Lab", labOnly.GetProperty("name").GetString());
        Assert.Null(Entry(labOnly)); // the client keeps Rabbid Lab Client
        Assert.Equal("Contoso", named.GetProperty("name").GetString());
        Assert.Equal("Contoso Client", Entry(named));
        Assert.Equal($"Contoso Server ({Product.Name})", InstallEntry.Server("Contoso"));
        Assert.Equal($"{Product.Name} Server", InstallEntry.Server(null));
    }

    /// <summary>Someone signed in with one role of their own, with these permissions, who has just confirmed who they are.</summary>
    private async Task<HttpClient> With(HttpClient admin, string name, params string[] permissions)
    {
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = $"{name}s", color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = $"{name}s", color = "#5FD4A0", tier = 1, permissions, levels = TestApp.Everywhere })).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name })).EnsureSuccessStatusCode();
        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(page, $"{name} password");
        return page;
    }

    [Fact]
    public async Task A_rejected_computer_stays_listed_is_told_so_and_cannot_join_again_until_it_is_allowed()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();

        (await admin.PostAsync($"/api/clients/{id}/reject", null)).EnsureSuccessStatusCode();
        var told = await Json(await CheckIn(id, secret));
        var listed = Assert.Single((await Json(await admin.GetAsync("/api/clients"))).EnumerateArray());
        // The same computer asking to join again is turned away, and no second row appears.
        var again = await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "amw-lt-022", os = "Windows 11 Pro", version = "0.2.0" });

        Assert.False(told.GetProperty("approved").GetBoolean());
        Assert.True(told.GetProperty("rejected").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, listed.GetProperty("rejected").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.True((await Json(again)).GetProperty("rejected").GetBoolean());
        Assert.Single((await Json(await admin.GetAsync("/api/clients"))).EnumerateArray());
        // Rejecting is for a computer that waits: not twice.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/clients/{id}/reject", null)).StatusCode);

        (await admin.PostAsync($"/api/clients/{id}/allow", null)).EnsureSuccessStatusCode();
        Assert.False((await Json(await CheckIn(id, secret))).GetProperty("rejected").GetBoolean());
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        // Nor for one that has been let in.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/clients/{id}/reject", null)).StatusCode);
        Assert.True((await Json(await CheckIn(id, secret))).GetProperty("approved").GetBoolean());
    }

    [Fact]
    public async Task A_decommissioned_computer_leaves_the_list_its_client_is_told_to_uninstall_and_its_history_is_kept()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        (await CheckIn(id, secret)).EnsureSuccessStatusCode();

        (await admin.PostAsync($"/api/clients/{id}/decommission", null)).EnsureSuccessStatusCode();
        Assert.Empty((await Json(await admin.GetAsync("/api/clients"))).EnumerateArray());
        var gone = Assert.Single((await Json(await admin.GetAsync("/api/clients/gone"))).EnumerateArray());
        Assert.Equal("AMW-LT-022", gone.GetProperty("computer").GetString());
        Assert.Equal(JsonValueKind.Null, gone.GetProperty("left").ValueKind);
        // What was kept about it can still be read, and nothing can be done to it as a computer in Devices.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/clients/{id}/activity")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true })).StatusCode);

        // Recommissioned before its client was told: back as it was, with the secret it had.
        (await admin.PostAsync($"/api/clients/{id}/recommission", null)).EnsureSuccessStatusCode();
        var back = await Json(await CheckIn(id, secret));
        Assert.True(back.GetProperty("approved").GetBoolean());
        Assert.False(back.GetProperty("uninstall").GetBoolean());
        Assert.Empty((await Json(await admin.GetAsync("/api/clients/gone"))).EnumerateArray());

        // Decommissioned again: its client is told to uninstall each time it checks in, and from then on it only comes back by being installed again.
        (await admin.PostAsync($"/api/clients/{id}/decommission", null)).EnsureSuccessStatusCode();
        var order = await Json(await CheckIn(id, secret));
        Assert.True(order.GetProperty("uninstall").GetBoolean());
        Assert.False(order.GetProperty("approved").GetBoolean());
        Assert.True((await Json(await CheckIn(id, secret))).GetProperty("uninstall").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, Assert.Single((await Json(await admin.GetAsync("/api/clients/gone"))).EnumerateArray()).GetProperty("left").ValueKind);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/clients/{id}/recommission", null)).StatusCode);

        // The client installed again: the same computer, pending approval, with a new secret. The old one no longer works.
        var (id2, secret2, approved) = await Join();
        Assert.Equal(id, id2);
        Assert.False(approved);
        Assert.NotEqual(secret, secret2);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CheckIn(id, secret)).StatusCode);
        Assert.Empty((await Json(await admin.GetAsync("/api/clients/gone"))).EnumerateArray());
        Assert.Equal(JsonValueKind.Null, Assert.Single((await Json(await admin.GetAsync("/api/clients"))).EnumerateArray()).GetProperty("approved").ValueKind);
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();
        Assert.Contains("Decommissioned AMW-LT-022", log);
        Assert.Contains("was told to uninstall", log);
        Assert.Contains("connected again after it was decommissioned", log);
    }

    [Fact]
    public async Task A_decommissioned_computer_that_is_removed_is_gone_for_good()
    {
        var admin = await app.SignedIn();
        var (id, _, _) = await Join();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        // A computer that waits is not decommissioned: it is rejected or removed.
        var (waiting, _, _) = await Join("AMW-LT-023");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/clients/{waiting}/decommission", null)).StatusCode);

        (await admin.PostAsync($"/api/clients/{id}/decommission", null)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/clients/{id}/remove", null)).EnsureSuccessStatusCode();
        Assert.Empty((await Json(await admin.GetAsync("/api/clients/gone"))).EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/clients/{id}/activity")).StatusCode);
        var (fresh, _, _) = await Join();
        Assert.NotEqual(id, fresh);
    }

    [Fact]
    public async Task New_computers_are_seen_rejected_and_decommissioned_only_by_roles_that_may()
    {
        var admin = await app.SignedIn();
        var (waiting, _, _) = await Join("AMW-LT-030");
        var (inside, _, _) = await Join("AMW-LT-031");
        (await admin.PostAsync($"/api/clients/{inside}/approve", null)).EnsureSuccessStatusCode();

        // View computers alone: the one that waits is not shown.
        var viewer = await With(admin, "viewer", "seats.view");
        Assert.Equal(new[] { "AMW-LT-031" }, (await Json(await viewer.GetAsync("/api/clients"))).EnumerateArray().Select(c => c.GetProperty("computer").GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/clients/{waiting}/reject", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"/api/clients/{inside}/decommission", null)).StatusCode);

        // Approve new computers brings View new computers with it, and neither rejects nor decommissions.
        var desk = await With(admin, "desk", "seats.view", "seats.approve");
        Assert.Contains("seats.new", (await Json(await admin.GetAsync("/api/roles"))).GetProperty("roles").EnumerateArray().First(r => r.GetProperty("name").GetString() == "desks").GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(2, (await Json(await desk.GetAsync("/api/clients"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsync($"/api/clients/{waiting}/reject", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await desk.PostAsync($"/api/clients/{inside}/decommission", null)).StatusCode);

        // Each of the two with its own permission.
        var keeper = await With(admin, "keeper", "seats.view", "seats.reject", "seats.decommission");
        (await keeper.PostAsync($"/api/clients/{waiting}/reject", null)).EnsureSuccessStatusCode();
        (await keeper.PostAsync($"/api/clients/{inside}/decommission", null)).EnsureSuccessStatusCode();
        (await keeper.PostAsync($"/api/clients/{inside}/recommission", null)).EnsureSuccessStatusCode();
        // Removing stays its own.
        Assert.Equal(HttpStatusCode.Forbidden, (await keeper.PostAsync($"/api/clients/{inside}/remove", null)).StatusCode);
    }

    [Fact]
    public async Task Uninstalling_the_client_is_locked_until_someone_allows_it_and_only_for_an_hour()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();

        var locked = await Json(await CheckIn(id, secret));
        var allowedBy = await Json(await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true }));
        var allowed = await Json(await CheckIn(id, secret));
        var listed = Assert.Single((await Json(await admin.GetAsync("/api/clients"))).EnumerateArray());
        app.Clock.Advance(TimeSpan.FromMinutes(61));
        var expired = await Json(await CheckIn(id, secret));
        admin = await app.SignedIn();
        (await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true, now = true })).EnsureSuccessStatusCode();
        var ordered = await Json(await CheckIn(id, secret));
        var onlyOnce = await Json(await CheckIn(id, secret));
        (await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = false })).EnsureSuccessStatusCode();
        var lockedAgain = await Json(await CheckIn(id, secret));
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "viewer", password = "viewer password" })).EnsureSuccessStatusCode();
        var viewer = app.Page();
        (await viewer.PostAsJsonAsync("/api/signin", new { username = "viewer", password = "viewer password" })).EnsureSuccessStatusCode();
        var refused = await viewer.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true });
        var missing = await admin.PostAsJsonAsync("/api/clients/nobody/removal", new { allow = true });

        Assert.Equal(JsonValueKind.Null, locked.GetProperty("removalUntil").ValueKind);
        Assert.False(locked.GetProperty("uninstall").GetBoolean());
        Assert.Equal(JsonValueKind.String, allowedBy.GetProperty("removalUntil").ValueKind);
        Assert.Equal(JsonValueKind.String, allowed.GetProperty("removalUntil").ValueKind);
        Assert.False(allowed.GetProperty("uninstall").GetBoolean()); // allowed isn't ordered
        Assert.Equal(JsonValueKind.String, listed.GetProperty("removalUntil").ValueKind);
        Assert.Equal(JsonValueKind.Null, expired.GetProperty("removalUntil").ValueKind);
        Assert.True(ordered.GetProperty("uninstall").GetBoolean());
        Assert.False(onlyOnce.GetProperty("uninstall").GetBoolean());
        Assert.Equal(JsonValueKind.Null, lockedAgain.GetProperty("removalUntil").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode); // no role of theirs has a level in its group, so it is not there for them
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task A_removed_computer_or_a_wrong_secret_is_turned_away()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();

        var wrongSecret = await CheckIn(id, "not the secret");
        (await admin.PostAsync($"/api/clients/{id}/remove", null)).EnsureSuccessStatusCode();
        var removed = await CheckIn(id, secret);

        Assert.Equal(HttpStatusCode.Unauthorized, wrongSecret.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, removed.StatusCode);
    }

    [Fact]
    public async Task Joining_again_while_waiting_replaces_the_old_entry_and_a_flood_of_joins_is_slowed()
    {
        var admin = await app.SignedIn();
        await Join();
        await Join();
        var listed = (await Json(await admin.GetAsync("/api/clients"))).GetArrayLength();
        for (var i = 0; i < 28; i++)
        {
            await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = $"PC-{i}" });
        }
        var flood = await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "PC-LAST" });

        Assert.Equal(1, listed);
        Assert.Equal((HttpStatusCode) 429, flood.StatusCode);
    }

    [Fact]
    public async Task Without_approval_computers_join_straight_away_and_go_offline_when_they_stop_checking_in()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        var (_, _, approved) = await Join();

        app.Clock.Advance(TimeSpan.FromMinutes(4));
        var listed = Assert.Single((await Json(await (await app.SignedIn()).GetAsync("/api/clients"))).EnumerateArray());

        Assert.True(approved);
        Assert.False(listed.GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task What_a_client_says_about_itself_is_kept_short()
    {
        var admin = await app.SignedIn();
        var joined = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "AMW-LT-022", os = new string('o', 5000), version = new string('v', 5000) }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{joined.GetProperty("id").GetString()}:{joined.GetProperty("secret").GetString()}");

        (await client.PostAsJsonAsync("/api/clients/checkin", new { computer = new string('c', 5000), os = new string('O', 5000), user = new string('u', 5000) })).EnsureSuccessStatusCode();
        var listed = Assert.Single((await Json(await admin.GetAsync("/api/clients"))).EnumerateArray());

        Assert.Equal("AMW-LT-022", listed.GetProperty("computer").GetString()); // a name that long isn't a computer's
        Assert.Equal(new string('O', 128), listed.GetProperty("os").GetString());
        Assert.Equal(new string('v', 128), listed.GetProperty("version").GetString());
        Assert.Equal(new string('u', 128), listed.GetProperty("user").GetString());
        Assert.True(new FileInfo(Path.Combine(data, "clients.json")).Length < 4000);
    }

    [Fact]
    public async Task A_removed_computer_s_open_request_ends_and_nothing_is_kept_for_it()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        var (id, secret, _) = await Join();
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        var commands = app.Services.GetRequiredService<ClientCommands>();

        var waiting = client.PostAsync("/api/clients/next", null);
        while (!commands.Listening(id))
        {
            await Task.Delay(10);
        }
        (await admin.PostAsync($"/api/clients/{id}/remove", null)).EnsureSuccessStatusCode();
        var ended = await waiting.WaitAsync(TimeSpan.FromSeconds(10)); // not the 50 seconds it would otherwise be held

        Assert.Equal(HttpStatusCode.NoContent, ended.StatusCode);
        Assert.False(commands.Listening(id));
    }

    [Fact]
    public async Task Only_people_allowed_to_see_clients_or_change_their_settings()
    {
        await app.SignedIn();
        app.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = app.Page();
        (await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/clients")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/clients/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync("/api/clients/settings", new { approve = false })).StatusCode);
    }
    // A check-in as clients send it since uninstall codes: the hash of the check value it holds, and when the code was typed.
    private async Task<JsonElement> CheckInSaying(string id, string secret, string? code = null, string? codeUsed = null)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        var r = await client.PostAsJsonAsync("/api/clients/checkin", new { computer = "AMW-LT-022", os = "Windows 11 Pro", version = "1.1.152", code, codeUsed });
        r.EnsureSuccessStatusCode();
        return await Json(r);
    }

    [Fact]
    public async Task Each_computer_has_an_uninstall_code_an_admin_can_show_and_the_computer_can_check_offline()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        var (other, _, _) = await Join("AMW-LT-023");

        var first = await CheckInSaying(id, secret);
        var check = first.GetProperty("code").GetString()!;
        var shown = await Json(await admin.PostAsync($"/api/clients/{id}/code", null));
        var code = shown.GetProperty("code").GetString()!;
        await CheckInSaying(id, secret, code: check.Split(':')[1]);
        var again = await Json(await admin.PostAsync($"/api/clients/{id}/code", null));
        var others = (await Json(await admin.PostAsync($"/api/clients/{other}/code", null))).GetProperty("code").GetString()!;
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();

        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{5}(-[0-9A-HJKMNP-TV-Z]{5}){3}$", code);
        Assert.False(shown.GetProperty("held").GetBoolean());
        Assert.True(again.GetProperty("held").GetBoolean());
        Assert.Equal(code, again.GetProperty("code").GetString());
        Assert.NotEqual(code, others);
        Assert.Equal(30, first.GetProperty("unlockAfterDays").GetInt32());
        // The computer's side: only the right code passes the check, typed however.
        Assert.True(RabbidLab.Client.UninstallCode.Matches(code, check));
        Assert.True(RabbidLab.Client.UninstallCode.Matches(" " + code.ToLowerInvariant().Replace("-", " "), check));
        Assert.False(RabbidLab.Client.UninstallCode.Matches(others, check));
        Assert.False(RabbidLab.Client.UninstallCode.Matches(code[..^1], check));
        Assert.False(RabbidLab.Client.UninstallCode.Matches(code, null));
        Assert.DoesNotContain(code.Replace("-", ""), await File.ReadAllTextAsync(Path.Combine(data, "clients.json")));
        Assert.Contains("Viewed the uninstall code for AMW-LT-022", log);
    }

    [Fact]
    public async Task Using_the_code_is_logged_once_and_showing_it_needs_the_right_to_remove_computers()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        app.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = app.Page();
        (await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" })).EnsureSuccessStatusCode();
        var used = DateTime.UtcNow.AddSeconds(-20).ToString("o");

        await CheckInSaying(id, secret, codeUsed: used);
        await CheckInSaying(id, secret, codeUsed: used);
        var log = await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await user.PostAsync($"/api/clients/{id}/code", null)).StatusCode); // no level in its group: not there for them
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync("/api/clients/nobody/code", null)).StatusCode);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(log, "Uninstall code used on AMW-LT-022"));
    }

    [Fact]
    public async Task The_lock_letting_go_after_30_days_offline_is_turned_off_in_the_computer_s_policy_without_changing_approval()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();

        (await admin.PostAsJsonAsync("/api/devices/policies/workstations", new { unlock = 0 })).EnsureSuccessStatusCode();
        var off = await CheckInSaying(id, secret);
        var settings = await admin.GetFromJsonAsync<JsonElement>("/api/clients/settings");
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        var after = await admin.GetFromJsonAsync<JsonElement>("/api/clients/settings");

        Assert.Equal(0, off.GetProperty("unlockAfterDays").GetInt32());
        Assert.True(settings.GetProperty("approve").GetBoolean());
        Assert.False(after.GetProperty("approve").GetBoolean());
        Assert.Equal(0, (await CheckInSaying(id, secret)).GetProperty("unlockAfterDays").GetInt32());
    }
    [Fact]
    public async Task A_client_that_says_its_service_is_stopping_is_offline_at_once_until_it_checks_in_again()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        await CheckInSaying(id, secret);
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        var stranger = app.CreateClient();
        stranger.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:not-its-secret");
        async Task<bool> Online() => (await admin.GetFromJsonAsync<JsonElement>("/api/clients"))[0].GetProperty("online").GetBoolean();

        var before = await Online();
        var refused = await stranger.PostAsJsonAsync("/api/clients/bye", new { computer = "AMW-LT-022" });
        var stillOn = await Online();
        (await client.PostAsJsonAsync("/api/clients/bye", new { computer = "AMW-LT-022" })).EnsureSuccessStatusCode();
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
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/clients/{id}/removal", new { allow = true, now = true })).EnsureSuccessStatusCode();
        static bool Allowed(JsonElement answer) => answer.TryGetProperty("removalUntil", out var until) && until.ValueKind == JsonValueKind.String;

        var ordered = await CheckInSaying(id, secret);
        var installedAgain = await CheckInSaying(id, secret);

        Assert.True(ordered.GetProperty("uninstall").GetBoolean());
        Assert.True(Allowed(ordered));
        Assert.False(installedAgain.GetProperty("uninstall").GetBoolean());
        Assert.False(Allowed(installedAgain));
    }
    [Fact]
    public async Task Errors_a_client_sends_add_up_show_on_its_computer_and_can_be_cleared()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        object Problem(string area, string message, int count) => new { area, message, at = DateTime.UtcNow.ToString("o"), count };
        async Task Send(params object[] problems) =>
            (await client.PostAsJsonAsync("/api/clients/checkin", new { computer = "AMW-LT-022", os = "Windows 11 Pro", version = "1.1.203", problems })).EnsureSuccessStatusCode();
        JsonElement Errors(JsonElement list) => list[0].GetProperty("problems");

        // Waiting for approval: not kept, so a computer nobody let in can't fill the list.
        await Send(Problem("update", "Could not download client 1.1.203 from the server.", 1));
        Assert.Equal(0, Errors(await admin.GetFromJsonAsync<JsonElement>("/api/clients")).GetArrayLength());

        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        await Send(Problem("windows-update", "Windows Update scan failed: busy (0x80240016)", 2), Problem("inventory", new string('x', 1000), 1));
        await Send(Problem("windows-update", "Windows Update scan failed: busy (0x80240016)", 3));
        var errors = Errors(await admin.GetFromJsonAsync<JsonElement>("/api/clients"));
        Assert.Equal(2, errors.GetArrayLength());
        var wu = errors.EnumerateArray().Single(e => e.GetProperty("area").GetString() == "windows-update");
        Assert.Equal(5, wu.GetProperty("count").GetInt32()); // the same one again counts up, not a new line
        Assert.Equal(Clients.MostProblemText, errors.EnumerateArray().Single(e => e.GetProperty("area").GetString() == "inventory").GetProperty("message").GetString()!.Length);

        (await admin.PostAsync($"/api/clients/{id}/problems/clear", null)).EnsureSuccessStatusCode();
        Assert.Equal(0, Errors(await admin.GetFromJsonAsync<JsonElement>("/api/clients")).GetArrayLength());
        Assert.Contains("Cleared the errors on AMW-LT-022", await (await admin.GetAsync("/api/activity")).Content.ReadAsStringAsync());
    }

    // A computer's inventory, as its client sends it.
    private async Task<HttpResponseMessage> SendInventory(string id, string secret, object inventory)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{secret}");
        return await client.PostAsJsonAsync("/api/clients/inventory", inventory);
    }

    private static object Inventory(string chrome, bool missing) => new
    {
        manufacturer = "Dell Inc.", model = "OptiPlex 7090", serial = "J8K2LM3", processor = "Intel Core i7-11700", memory = 34359738368L,
        started = DateTime.UtcNow.AddDays(-3), restartNeeded = missing, antivirus = !missing, bitLocker = missing,
        disks = new[] { new { name = "C:", total = 500_000_000_000L, free = 200_000_000_000L }, new { name = "D:", total = 1_000_000_000_000L, free = 10_000_000_000L } },
        software = new[] { new { name = "Google Chrome", version = chrome, publisher = "Google LLC", installed = "2026-10-02" }, new { name = "7-Zip 24.08 (x64)", version = "24.08", publisher = "Igor Pavlov", installed = "2026-01-15" } },
        updates = new[] { new { kb = "KB5045935", title = "Servicing Stack Update", kind = "Update", installed = "2026-10-14" } },
        missing = missing ? new[] { new { kb = "KB5046617", title = "2026-11 Cumulative Update for Windows 11", kind = "Security Updates" } } : [],
        missingChecked = DateTime.UtcNow,
    };

    [Fact]
    public async Task A_computers_client_sends_its_inventory_and_the_list_and_the_computer_show_it()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        var waiting = await SendInventory(id, secret, Inventory("131.0", true));
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();

        (await SendInventory(id, secret, Inventory("131.0", true))).EnsureSuccessStatusCode();
        var row = (await admin.GetFromJsonAsync<JsonElement>("/api/clients"))[0].GetProperty("inventory");
        var whole = (await admin.GetFromJsonAsync<JsonElement>($"/api/clients/{id}/inventory")).GetProperty("inventory");

        Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        Assert.Equal("OptiPlex 7090", row.GetProperty("model").GetString());
        Assert.Equal(40, row.GetProperty("disk").GetInt32());
        Assert.Equal(1, row.GetProperty("missing").GetInt32());
        Assert.True(row.GetProperty("restartNeeded").GetBoolean());
        Assert.False(row.GetProperty("antivirus").GetBoolean());
        Assert.True(row.GetProperty("bitLocker").GetBoolean());
        Assert.Equal(2, row.GetProperty("software").GetInt32());
        Assert.Equal(2, whole.GetProperty("software").GetArrayLength());
        Assert.Equal("KB5046617", whole.GetProperty("missing")[0].GetProperty("kb").GetString());
        Assert.True(File.Exists(Path.Combine(data, "Inventory", id + ".json")));

        // Windows Update history by name, then a restarted client that hasn't scanned yet: the last answer and history stay.
        (await SendInventory(id, secret, new { model = "OptiPlex 7090", missing = new[] { new { kb = "KB5046617", title = "2026-11 Cumulative Update" } }, missingChecked = DateTime.UtcNow,
            history = new[] { new { title = "2026-11 Cumulative Update for Windows 11 (KB5132688)", kb = "KB5132688", date = DateTime.UtcNow.AddDays(-4), result = "installed" } } })).EnsureSuccessStatusCode();
        (await SendInventory(id, secret, new { model = "OptiPlex 7090", disks = Array.Empty<object>() })).EnsureSuccessStatusCode();
        var kept = (await admin.GetFromJsonAsync<JsonElement>($"/api/clients/{id}/inventory")).GetProperty("inventory");
        Assert.Equal("KB5132688", kept.GetProperty("history")[0].GetProperty("kb").GetString());
        var after = (await admin.GetFromJsonAsync<JsonElement>("/api/clients"))[0].GetProperty("inventory");
        Assert.Equal(1, after.GetProperty("missing").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, after.GetProperty("missingChecked").ValueKind);
    }

    [Fact]
    public async Task Group_Policy_results_come_with_the_inventory_are_cut_to_size_and_stay_when_a_report_comes_without_them()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        var gpo = (int n, string? why) => new { id = $"{{{n:D8}-0000-0000-0000-000000000000}}", name = $"GPO {n}", link = "amw.com/Workstations", why };
        (await SendInventory(id, secret, new
        {
            model = "OptiPlex 7090",
            groupPolicy = new
            {
                @checked = DateTime.UtcNow,
                computer = new { who = @"AMW\AMW-LT-022$", som = "amw.com/Workstations", refreshed = DateTime.UtcNow.AddMinutes(-5), took = 2.4, applied = Enumerable.Range(1, 80).Select(n => gpo(n, null)), denied = new[] { gpo(90, "made up") } },
                user = new { who = @"AMW\mwiles", applied = new[] { gpo(91, null) }, denied = Array.Empty<object>() },
                errors = new[] { new { when = DateTime.UtcNow, source = "Drive Maps", text = new string('x', 900), warning = false }, new { when = DateTime.UtcNow, source = "Registry", text = "slow", warning = true } },
                local = new { minLength = 14, firewall = "On", rdp = "Off", lockout = -3 },
            },
        })).EnsureSuccessStatusCode();
        (await SendInventory(id, secret, new { model = "OptiPlex 7090" })).EnsureSuccessStatusCode();

        var gp = (await admin.GetFromJsonAsync<JsonElement>($"/api/clients/{id}/inventory")).GetProperty("inventory").GetProperty("groupPolicy");
        var row = (await admin.GetFromJsonAsync<JsonElement>("/api/clients"))[0].GetProperty("inventory").GetProperty("gp");
        Assert.Equal(Inventories.MaxGpos, gp.GetProperty("computer").GetProperty("applied").GetArrayLength());
        Assert.Equal("empty", gp.GetProperty("computer").GetProperty("denied")[0].GetProperty("why").GetString());
        Assert.Equal(400, gp.GetProperty("errors")[0].GetProperty("text").GetString()!.Length);
        Assert.Equal(JsonValueKind.Null, gp.GetProperty("local").GetProperty("lockout").ValueKind);
        Assert.Equal(Inventories.MaxGpos, row.GetProperty("computer").GetInt32());
        Assert.Equal(1, row.GetProperty("user").GetInt32());
        Assert.Equal(1, row.GetProperty("errors").GetInt32());
        Assert.Equal(1, row.GetProperty("warnings").GetInt32());
        Assert.Equal("amw.com/Workstations", row.GetProperty("som").GetString());
        Assert.Contains(row.GetProperty("gpos").EnumerateArray(), g => g.GetString() == "{00000091-0000-0000-0000-000000000000}");
    }

    [Fact]
    public async Task Software_and_updates_are_listed_across_computers_and_go_when_a_computer_is_removed()
    {
        var admin = await app.SignedIn();
        var (one, oneSecret, _) = await Join();
        var (two, twoSecret, _) = await Join("AMW-LT-023");
        (await admin.PostAsync($"/api/clients/{one}/approve", null)).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/clients/{two}/approve", null)).EnsureSuccessStatusCode();
        (await SendInventory(one, oneSecret, Inventory("131.0", true))).EnsureSuccessStatusCode();
        (await SendInventory(two, twoSecret, Inventory("130.2", false))).EnsureSuccessStatusCode();

        var software = await admin.GetFromJsonAsync<JsonElement>("/api/devices/software");
        var updates = await admin.GetFromJsonAsync<JsonElement>("/api/devices/updates");
        (await admin.PostAsync($"/api/clients/{two}/remove", null)).EnsureSuccessStatusCode();
        var after = await admin.GetFromJsonAsync<JsonElement>("/api/devices/software");

        var chrome = software.EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Google Chrome");
        Assert.Equal(2, software.GetArrayLength());
        Assert.Equal(2, chrome.GetProperty("computers").GetArrayLength());
        Assert.Equal(["130.2", "131.0"], chrome.GetProperty("versions").EnumerateArray().Select(v => v.GetString()));
        var cumulative = updates.EnumerateArray().Single(u => u.GetProperty("kb").GetString() == "KB5046617");
        Assert.Equal(1, cumulative.GetProperty("missing").GetArrayLength());
        Assert.Equal(2, updates.EnumerateArray().Single(u => u.GetProperty("kb").GetString() == "KB5045935").GetProperty("installed").GetArrayLength());
        Assert.Equal(1, after.EnumerateArray().Single(s => s.GetProperty("name").GetString() == "Google Chrome").GetProperty("computers").GetArrayLength());
        Assert.False(File.Exists(Path.Combine(data, "Inventory", two + ".json")));
    }

    [Fact]
    public async Task Inventory_is_cut_to_size_and_only_for_people_who_may_see_computers()
    {
        var admin = await app.SignedIn();
        var (id, secret, _) = await Join();
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        app.Services.GetRequiredService<Accounts>().Add("mlopez", "user password", Roles.User);
        var user = app.Page();
        (await user.PostAsJsonAsync("/api/signin", new { username = "mlopez", password = "user password" })).EnsureSuccessStatusCode();

        (await SendInventory(id, secret, new { model = new string('m', 5000), software = new[] { new { name = new string('n', 5000) }, new { name = " " } } })).EnsureSuccessStatusCode();
        var whole = (await admin.GetFromJsonAsync<JsonElement>($"/api/clients/{id}/inventory")).GetProperty("inventory");

        Assert.Equal(Inventories.MaxText, whole.GetProperty("model").GetString()!.Length);
        Assert.Equal(1, whole.GetProperty("software").GetArrayLength());
        Assert.Equal(Inventories.MaxText, whole.GetProperty("software")[0].GetProperty("name").GetString()!.Length);
        Assert.Equal(JsonValueKind.Null, (await admin.GetFromJsonAsync<JsonElement>("/api/clients"))[0].GetProperty("inventory").GetProperty("missing").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync($"/api/clients/{id}/inventory")).StatusCode); // no level in its group: not there for them
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/devices/software")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/devices/updates")).StatusCode);
    }
}
