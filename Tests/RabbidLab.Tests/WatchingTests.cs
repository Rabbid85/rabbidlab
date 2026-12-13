using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Watched programs: the list, what a client is told to look for, and a sighting reaching the computer's activity, the alerts and the console banner.</summary>
public sealed class WatchingTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-watch-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public WatchingTests()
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

    private const string Third = "LaZagne";

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public void Nothing_Rabbid_Lab_ships_holds_a_text_its_starting_list_looks_for()
    {
        // If a client found one of these texts in the server, or in the installer that carries the server and console files, it would flag Rabbid Lab as one of the listed tools and kill the installer as it starts.
        var texts = app.Services.GetRequiredService<Watching>().All().SelectMany(p => p.Matches).Where(m => m.By == WatchBy.Text).Select(m => m.Value.ToLowerInvariant()).Distinct().Order().ToArray();
        RabbidLab.Client.FileFacts? Looked(string file) => RabbidLab.Client.WatchFiles.Of(file, new RabbidLab.Client.FileNeed { Texts = texts, TextsKey = string.Join("\n", texts) });
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "RabbidLab.slnx")))
        {
            root = root.Parent;
        }
        // The console's files and the notes ship as they are, so they are read as plain text whatever their type.
        var carried = Directory.EnumerateFiles(Path.Combine(root!.FullName, "Src", "RabbidLab.Server", "wwwroot"), "*", SearchOption.AllDirectories)
            .Append(Path.Combine(root.FullName, "CHANGELOG.md")).Append(Path.Combine(root.FullName, "README.md"))
            .Where(f => Path.GetExtension(f) is ".js" or ".css" or ".html" or ".md" or ".json" or ".svg" or ".txt")
            .Where(f => File.ReadAllText(f).ToLowerInvariant() is var all && texts.Any(all.Contains)).Select(Path.GetFileName).ToList();

        Assert.Equal(4, texts.Length);
        Assert.True(Looked(typeof(Watching).Assembly.Location)!.Whole);
        Assert.Empty(Looked(typeof(Watching).Assembly.Location)!.Texts!);
        Assert.Empty(Looked(typeof(WatchingTests).Assembly.Location)!.Texts!);
        Assert.Empty(carried);
    }

    // A computer that joined and was approved, as its client: PC-SHOP, a workstation, unless told otherwise.
    private async Task<(HttpClient Client, string Id)> Computer(HttpClient admin, string computer = "PC-SHOP", string os = "Windows 11 Pro")
    {
        var joined = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.505" }));
        var id = joined.GetProperty("id").GetString()!;
        (await admin.PostAsync($"/api/clients/{id}/approve", null)).EnsureSuccessStatusCode();
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{joined.GetProperty("secret").GetString()}");
        return (client, id);
    }

    private static async Task<JsonElement> CheckIn(HttpClient client, string computer = "PC-SHOP", string os = "Windows 11 Pro") =>
        await Json(await client.PostAsJsonAsync("/api/clients/checkin", new { computer, os, version = "1.1.505", user = @"AMW\shop" }));

    private static JsonElement Program(JsonElement view, string name) => view.GetProperty("programs").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);

    [Fact]
    public async Task The_list_starts_with_three_tools_each_matched_several_ways_and_an_alert_on_the_console_banner()
    {
        var admin = await app.SignedIn();

        var view = await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch");
        var rules = (await admin.GetFromJsonAsync<JsonElement>("/api/event-alerts")).GetProperty("rules").EnumerateArray().Where(r => r.GetProperty("event").GetString() == "dev.program").ToList();
        var mimikatz = Program(view, "Mimikatz");

        Assert.Equal(["Mimikatz", "Rubeus", Third], view.GetProperty("programs").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.True(mimikatz.GetProperty("builtIn").GetBoolean());
        Assert.True(mimikatz.GetProperty("end").GetBoolean());
        Assert.Contains(mimikatz.GetProperty("matches").EnumerateArray(), m => m.GetProperty("by").GetString() == "inside" && m.GetProperty("value").GetString() == "mimikatz*");
        Assert.Contains(mimikatz.GetProperty("matches").EnumerateArray(), m => m.GetProperty("by").GetString() == "text");
        Assert.Contains(mimikatz.GetProperty("matches").EnumerateArray(), m => m.GetProperty("by").GetString() == "cmd");
        Assert.Contains("Console banner", mimikatz.GetProperty("sendTo").EnumerateArray().Select(x => x.GetString()));
        Assert.True(mimikatz.GetProperty("loud").GetBoolean());
        var rule = Assert.Single(rules);
        Assert.Equal(("p-program", "critical", true), (rule.GetProperty("id").GetString(), rule.GetProperty("severity").GetString(), rule.GetProperty("quiet").GetBoolean()));
    }

    [Fact]
    public async Task A_program_is_added_changed_switched_off_and_deleted_and_a_value_too_loose_to_tell_programs_apart_is_refused()
    {
        var admin = await app.SignedIn();
        async Task<(HttpStatusCode Status, string Body)> Save(object form)
        {
            var r = await admin.PostAsJsonAsync("/api/devices/watch", form);
            return (r.StatusCode, await r.Content.ReadAsStringAsync());
        }
        static object One(string by, string value, string name = "ngrok") => new { name, matches = new[] { new { by, value } } };

        var loose = await Save(One("name", "*.exe"));
        var path = await Save(One("name", @"C:\Tools\ngrok.exe"));
        var shortText = await Save(One("text", "ngrok"));
        var badHash = await Save(One("hash", "abc123"));
        var none = await Save(new { name = "ngrok", matches = Array.Empty<object>() });
        var never = await Save(new { name = "ngrok", matches = new[] { new { by = "name", value = "ngrok*.exe" } }, start = false, install = false, arrive = false });
        var twice = await Save(One("name", "mimi*.exe", "mimikatz"));
        var made = await Save(new { name = "ngrok", matches = new[] { new { by = "name", value = "ngrok*.exe" }, new { by = "hash", value = new string('a', 64) } }, group = "workstations", end = true });
        var id = JsonDocument.Parse(made.Body).RootElement.GetProperty("id").GetString();
        var added = Program(await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch"), "ngrok");
        var changed = await Save(new { id, name = "ngrok tunnel", matches = new[] { new { by = "publisher", value = "ngrok, Inc." } }, end = false });
        (await admin.PostAsJsonAsync($"/api/devices/watch/{id}/on", new { on = false })).EnsureSuccessStatusCode();
        var after = Program(await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch"), "ngrok tunnel");
        (await admin.PostAsync($"/api/devices/watch/{id}/delete", null)).EnsureSuccessStatusCode();
        var gone = await admin.PostAsync($"/api/devices/watch/{id}/delete", null);
        var log = await admin.GetStringAsync("/api/activity");

        Assert.Equal(HttpStatusCode.BadRequest, loose.Status);
        Assert.Contains("at least 3 characters", loose.Body);
        Assert.Contains("without its folder", path.Body);
        Assert.Contains("at least 6 characters", shortText.Body);
        Assert.Contains("64 characters", badHash.Body);
        Assert.Contains("at least one way", none.Body);
        Assert.Contains("at least one time", never.Body);
        Assert.Contains("already on the list", twice.Body);
        Assert.Equal(HttpStatusCode.OK, made.Status);
        Assert.Equal(("workstations", true, true, false), (added.GetProperty("group").GetString(), added.GetProperty("end").GetBoolean(), added.GetProperty("on").GetBoolean(), added.GetProperty("builtIn").GetBoolean()));
        Assert.Equal(HttpStatusCode.OK, changed.Status);
        Assert.Equal(JsonValueKind.Null, after.GetProperty("group").ValueKind);
        Assert.False(after.GetProperty("on").GetBoolean());
        Assert.False(after.GetProperty("end").GetBoolean());
        Assert.Equal("publisher", Assert.Single(after.GetProperty("matches").EnumerateArray()).GetProperty("by").GetString());
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Contains("Added the watched program ngrok", log);
        Assert.Contains("Deleted the watched program ngrok tunnel", log);
    }

    [Fact]
    public async Task A_client_is_told_the_programs_that_are_on_and_reach_its_group_with_a_stamp_that_changes_with_them()
    {
        var admin = await app.SignedIn();
        var (pc, _) = await Computer(admin);
        var (server, _) = await Computer(admin, "DC01", "Windows Server 2022 Standard");
        (await admin.PostAsJsonAsync("/api/devices/watch", new { name = "AnyDesk", matches = new[] { new { by = "publisher", value = "AnyDesk Software GmbH" } }, group = "servers", start = false })).EnsureSuccessStatusCode();
        var rubeus = Program(await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch"), "Rubeus").GetProperty("id").GetString();

        var onPc = (await CheckIn(pc)).GetProperty("watch");
        var onServer = (await CheckIn(server, "DC01", "Windows Server 2022 Standard")).GetProperty("watch");
        (await admin.PostAsJsonAsync($"/api/devices/watch/{rubeus}/on", new { on = false })).EnsureSuccessStatusCode();
        var later = (await CheckIn(pc)).GetProperty("watch");
        var same = (await CheckIn(pc)).GetProperty("watch");
        static string[] Names(JsonElement w) => [.. w.GetProperty("programs").EnumerateArray().Select(p => p.GetProperty("name").GetString()!)];
        var anydesk = onServer.GetProperty("programs").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "AnyDesk");

        Assert.Equal(["Mimikatz", "Rubeus", Third], Names(onPc));
        Assert.Equal(["Mimikatz", "Rubeus", Third, "AnyDesk"], Names(onServer));
        Assert.Equal((false, true, true, false), (anydesk.GetProperty("start").GetBoolean(), anydesk.GetProperty("install").GetBoolean(), anydesk.GetProperty("arrive").GetBoolean(), anydesk.GetProperty("end").GetBoolean()));
        Assert.Equal("publisher", anydesk.GetProperty("matches")[0].GetProperty("by").GetString());
        Assert.Equal(["Mimikatz", Third], Names(later));
        Assert.NotEqual(onPc.GetProperty("stamp").GetString(), later.GetProperty("stamp").GetString());
        Assert.NotEqual(onPc.GetProperty("stamp").GetString(), onServer.GetProperty("stamp").GetString());
        Assert.Equal(later.GetProperty("stamp").GetString(), same.GetProperty("stamp").GetString());
    }

    [Fact]
    public async Task A_sighting_is_written_on_the_computer_raises_the_banner_and_seen_again_at_once_is_counted_not_alerted_again()
    {
        var admin = await app.SignedIn();
        var (pc, id) = await Computer(admin);
        var mimikatz = Program(await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch"), "Mimikatz").GetProperty("id").GetString();
        var banners = app.Services.GetRequiredService<Banners>();
        object Seen(string how = "started") => new { program = mimikatz, how, path = @"C:\Users\shop\Downloads\svch0st.exe", user = @"AMW\shop", command = "svch0st.exe privilege::debug", by = "inside", value = "mimikatz*", ended = true };

        var first = await pc.PostAsJsonAsync("/api/clients/seen", Seen());
        var again = await pc.PostAsJsonAsync("/api/clients/seen", Seen());
        var raised = banners.Open();
        app.Clock.Advance(TimeSpan.FromMinutes(3));
        (await pc.PostAsJsonAsync("/api/clients/seen", Seen())).EnsureSuccessStatusCode();
        var view = await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch");
        var activity = await admin.GetStringAsync($"/api/clients/{id}/activity");
        var fired = (await admin.GetFromJsonAsync<JsonElement>("/api/event-alerts")).GetProperty("fired").EnumerateArray().ToList();
        var seen = view.GetProperty("seen").EnumerateArray().ToList();

        Assert.True(first.IsSuccessStatusCode);
        Assert.True(again.IsSuccessStatusCode);
        var banner = Assert.Single(raised);
        Assert.Equal("Mimikatz was started on PC-SHOP", banner.Title);
        Assert.Contains(@"C:\Users\shop\Downloads\svch0st.exe", banner.Text);
        Assert.Contains("Matched by name stored in the file: mimikatz*", banner.Text);
        Assert.Contains("The client ended it.", banner.Text);
        Assert.Equal(2, banners.Open().Count);
        Assert.Equal(2, seen.Count);
        Assert.Equal([1, 2], seen.Select(s => s.GetProperty("times").GetInt32()));
        Assert.Equal(3, Program(view, "Mimikatz").GetProperty("seen").GetInt32());
        Assert.Equal("PC-SHOP", Program(view, "Mimikatz").GetProperty("lastOn").GetString());
        Assert.Contains("Mimikatz was started on PC-SHOP", activity);
        Assert.Equal(2, fired.Count);
        Assert.All(fired, f => Assert.Equal(("critical", "shop"), (f.GetProperty("severity").GetString(), f.GetProperty("subject").GetString())));
    }

    [Fact]
    public async Task A_computer_sending_many_new_sightings_in_an_hour_is_counted_after_twenty_not_alerted_on_each()
    {
        var admin = await app.SignedIn();
        var (pc, _) = await Computer(admin);
        var mimikatz = Program(await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch"), "Mimikatz").GetProperty("id").GetString();

        for (var i = 0; i < Watching.MostAnHour + 5; i++)
        {
            (await pc.PostAsJsonAsync("/api/clients/seen", new { program = mimikatz, how = "started", path = $@"C:\Users\shop\Downloads\m{i}.exe", by = "inside", value = "mimikatz*" })).EnsureSuccessStatusCode();
        }
        var seen = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch")).GetProperty("seen").EnumerateArray().ToList();
        var fired = (await admin.GetFromJsonAsync<JsonElement>("/api/event-alerts")).GetProperty("fired").EnumerateArray().ToList();
        app.Clock.Advance(TimeSpan.FromMinutes(61));
        (await pc.PostAsJsonAsync("/api/clients/seen", new { program = mimikatz, how = "started", path = @"C:\Users\shop\Downloads\later.exe", by = "inside", value = "mimikatz*" })).EnsureSuccessStatusCode();
        admin = await app.SignedIn(); // signed out after half an hour idle
        var after = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch")).GetProperty("seen").EnumerateArray().ToList();

        Assert.Equal(Watching.MostAnHour, seen.Count);
        Assert.Equal(6, seen.Max(s => s.GetProperty("times").GetInt32())); // the last new one, and the five after it
        Assert.InRange(fired.Count, 1, Watching.MostAnHour);
        Assert.Equal(Watching.MostAnHour + 1, after.Count);
    }

    [Fact]
    public async Task An_alert_that_names_a_program_takes_the_place_of_the_one_for_any_program()
    {
        var admin = await app.SignedIn();
        var (pc, _) = await Computer(admin);
        var me = await TestApp.Notification(admin, "IT team");
        (await admin.PostAsJsonAsync("/api/devices/watch", new { name = "AnyDesk", matches = new[] { new { by = "publisher", value = "AnyDesk Software GmbH" } } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/event-alerts/rules", new { @event = "dev.program", name = "AnyDesk seen", severity = "info", to = new[] { me },
            conditions = new[] { new { field = "program", op = "is", value = "anydesk" }, new { field = "seen", op = "is", value = "installed" } } })).EnsureSuccessStatusCode();
        var view = await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch");
        var anydesk = Program(view, "AnyDesk");
        var banners = app.Services.GetRequiredService<Banners>();

        (await pc.PostAsJsonAsync("/api/clients/seen", new { program = anydesk.GetProperty("id").GetString(), how = "installed", path = "AnyDesk", by = "publisher", value = "AnyDesk Software GmbH" })).EnsureSuccessStatusCode();
        var quiet = banners.Open().Count;
        (await pc.PostAsJsonAsync("/api/clients/seen", new { program = Program(view, "Rubeus").GetProperty("id").GetString(), how = "arrived", path = @"C:\Windows\Temp\r.exe", user = @"BUILTIN\Administrators",
            source = "https://example.com/r.exe", by = "text", value = "some text inside" })).EnsureSuccessStatusCode();
        var loud = banners.Open();
        var fired = (await admin.GetFromJsonAsync<JsonElement>("/api/event-alerts")).GetProperty("fired").EnumerateArray().OrderBy(f => f.GetProperty("at").GetDateTime()).ToList();

        Assert.Equal(["IT team"], anydesk.GetProperty("sendTo").EnumerateArray().Select(x => x.GetString()));
        Assert.False(anydesk.GetProperty("loud").GetBoolean());
        Assert.True(Program(view, "Rubeus").GetProperty("loud").GetBoolean());
        Assert.Equal(0, quiet);
        Assert.Equal("A file of Rubeus arrived on PC-SHOP", Assert.Single(loud).Title);
        Assert.Contains("Came from https://example.com/r.exe.", loud[0].Text);
        Assert.Contains(@"The file belongs to BUILTIN\Administrators.", loud[0].Text);
        Assert.Equal(2, fired.Count);
        Assert.Contains(fired, f => f.GetProperty("title").GetString() == "AnyDesk was installed on PC-SHOP" && f.GetProperty("severity").GetString() == "info");
        Assert.Single(app.Mail.Sent);
    }

    [Fact]
    public async Task Only_an_approved_client_reports_a_sighting_and_only_a_role_that_may_change_the_list_does()
    {
        var admin = await app.SignedIn();
        var (pc, _) = await Computer(admin);
        var waiting = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "PC-NEW", os = "Windows 11 Pro", version = "1.1.505" }));
        var pending = app.CreateClient();
        pending.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{waiting.GetProperty("id").GetString()}:{waiting.GetProperty("secret").GetString()}");
        var mimikatz = Program(await admin.GetFromJsonAsync<JsonElement>("/api/devices/watch"), "Mimikatz").GetProperty("id").GetString();
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name = "Help desk", color = "#5FD4A0" }))).GetProperty("id").GetString();
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name = "Help desk", color = "#5FD4A0", permissions = new[] { "seats.view" } })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "desk1", password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();
        var desk = await app.SignedIn("desk1", "user password");

        var stranger = await app.CreateClient().PostAsJsonAsync("/api/clients/seen", new { program = mimikatz, how = "started" });
        var notYet = await pending.PostAsJsonAsync("/api/clients/seen", new { program = mimikatz, how = "started" });
        var unknown = await Json(await pc.PostAsJsonAsync("/api/clients/seen", new { program = "nothing", how = "started" }));
        var odd = await Json(await pc.PostAsJsonAsync("/api/clients/seen", new { program = mimikatz, how = "dreamt" }));
        var told = (await CheckIn(pending, "PC-NEW")).GetProperty("watch").ValueKind;
        var reads = await desk.GetAsync("/api/devices/watch");
        var adds = await desk.PostAsJsonAsync("/api/devices/watch", new { name = "ngrok", matches = new[] { new { by = "name", value = "ngrok*.exe" } } });
        var deletes = await desk.PostAsync($"/api/devices/watch/{mimikatz}/delete", null);

        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, notYet.StatusCode);
        Assert.False(unknown.GetProperty("known").GetBoolean());
        Assert.False(odd.GetProperty("known").GetBoolean());
        Assert.Equal(JsonValueKind.Null, told);
        Assert.Empty(app.Services.GetRequiredService<Watching>().Seen());
        Assert.Empty(app.Services.GetRequiredService<Banners>().Open());
        Assert.Equal(HttpStatusCode.OK, reads.StatusCode);
        Assert.False((await Json(reads)).GetProperty("canAlerts").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, adds.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deletes.StatusCode);
    }
}
