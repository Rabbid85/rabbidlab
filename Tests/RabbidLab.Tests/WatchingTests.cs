using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class WatchingTests : AppTests
{
    private const string Third = "LaZagne";

    [Fact]
    public void Nothing_Rabbid_Lab_ships_holds_a_text_its_starting_list_looks_for()
    {
        // If a client found one of these texts in the server, or in the installer that carries the server and console files, it would flag Rabbid Lab as one of the listed tools and kill the installer as it starts.
        var texts = App.Services
            .GetRequiredService<Watching>()
            .All()
            .SelectMany(p => p.Matches)
            .Where(m => m.By == WatchBy.Text)
            .Select(m => m.Value.ToLowerInvariant())
            .Distinct()
            .Order()
            .ToArray();
        RabbidLab.Client.FileFacts? Looked(string file) =>
            RabbidLab.Client.WatchFiles.Of(file, new RabbidLab.Client.FileNeed { Texts = texts, TextsKey = string.Join("\n", texts) });
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "RabbidLab.slnx")))
        {
            root = root.Parent;
        }

        // The console's files and the notes ship as they are, so they are read as plain text whatever their type.
        var carried = Directory.EnumerateFiles(
            Path.Combine(root!.FullName, "Src", "RabbidLab.Server", "wwwroot"),
            "*",
            SearchOption.AllDirectories)
            .Append(Path.Combine(root.FullName, "CHANGELOG.md"))
            .Append(Path.Combine(root.FullName, "README.md"))
            .Where(f => Path.GetExtension(f) is ".js" or ".css" or ".html" or ".md" or ".json" or ".svg" or ".txt")
            .Where(f => File.ReadAllText(f).ToLowerInvariant() is var all && texts.Any(all.Contains))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Equal(4, texts.Length);
        Assert.True(Looked(typeof(Watching).Assembly.Location)!.Whole);
        Assert.Empty(Looked(typeof(Watching).Assembly.Location)!.Texts!);
        Assert.Empty(Looked(typeof(WatchingTests).Assembly.Location)!.Texts!);
        Assert.Empty(carried);
    }

    // A computer that joined and was approved, as its client: PC-SHOP, a workstation, unless told otherwise.
    private async Task<(HttpClient Client, string Id)> Computer(HttpClient admin, string computer = "PC-SHOP", string os = "Windows 11 Pro")
    {
        var joined = await App.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.505" }).Json();
        var id = joined.Text("id");
        await admin.PostAsync($"/api/clients/{id}/approve", null).Ok();
        var client = App.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{joined.Text("secret")}");
        return (client, id);
    }

    private static async Task<JsonElement> CheckIn(HttpClient client, string computer = "PC-SHOP", string os = "Windows 11 Pro") =>
        await client.PostAsJsonAsync("/api/clients/checkin", new { computer, os, version = "1.1.505", user = @"CONTOSO\shop" }).Json();

    private static JsonElement Program(JsonElement view, string name) => view.Items("programs").Single(p => p.Text("name") == name);

    [Fact]
    public async Task The_list_starts_with_three_tools_each_matched_several_ways_and_an_alert_on_the_console_banner()
    {
        var admin = await App.SignedIn();

        var view = await admin.GetJson("/api/devices/watch");
        var rules = (await admin.GetJson("/api/event-alerts")).Items("rules").Where(r => r.Text("event") == "dev.program").ToList();
        var mimikatz = Program(view, "Mimikatz");

        Assert.Equal(["Mimikatz", "Rubeus", Third], view.Items("programs").Select(p => p.Text("name")));
        Assert.True(mimikatz.Is("builtIn"));
        Assert.True(mimikatz.Is("end"));
        Assert.Contains(mimikatz.Items("matches"), m => m.Text("by") == "inside" && m.Text("value") == "mimikatz*");
        Assert.Contains(mimikatz.Items("matches"), m => m.Text("by") == "text");
        Assert.Contains(mimikatz.Items("matches"), m => m.Text("by") == "cmd");
        Assert.Contains("Console banner", mimikatz.Items("sendTo").Select(x => x.GetString()));
        Assert.True(mimikatz.Is("loud"));

        var rule = Assert.Single(rules);
        Assert.Equal(("p-program", "critical", true), (rule.Text("id"), rule.Text("severity"), rule.Is("quiet")));
    }

    [Fact]
    public async Task A_program_is_added_changed_switched_off_and_deleted_and_a_value_too_loose_to_tell_programs_apart_is_refused()
    {
        var admin = await App.SignedIn();
        async Task<(HttpStatusCode Status, string Body)> Save(object form)
        {
            var response = await admin.PostAsJsonAsync("/api/devices/watch", form);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        static object One(string by, string value, string name = "ngrok") => new { name, matches = new[] { new { by, value } } };

        var loose = await Save(One("name", "*.exe"));
        var path = await Save(One("name", @"C:\Tools\ngrok.exe"));
        var shortText = await Save(One("text", "ngrok"));
        var badHash = await Save(One("hash", "abc123"));
        var none = await Save(new { name = "ngrok", matches = Array.Empty<object>() });
        var never = await Save(new
        {
            name = "ngrok",
            matches = new[] { new { by = "name", value = "ngrok*.exe" } },
            start = false,
            install = false,
            arrive = false,
        });
        var twice = await Save(One("name", "mimi*.exe", "mimikatz"));
        var made = await Save(new
        {
            name = "ngrok",
            matches = new[] { new { by = "name", value = "ngrok*.exe" }, new { by = "hash", value = new string('a', 64) } },
            group = "workstations",
            end = true,
        });
        var id = JsonDocument.Parse(made.Body).RootElement.Text("id");
        var added = Program(await admin.GetJson("/api/devices/watch"), "ngrok");
        var changed = await Save(new
        {
            id,
            name = "ngrok tunnel",
            matches = new[] { new { by = "publisher", value = "ngrok, Inc." } },
            end = false,
        });
        await admin.PostAsJsonAsync($"/api/devices/watch/{id}/on", new { on = false }).Ok();
        var after = Program(await admin.GetJson("/api/devices/watch"), "ngrok tunnel");
        await admin.PostAsync($"/api/devices/watch/{id}/delete", null).Ok();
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
        Assert.Equal(("workstations", true, true, false), (added.Text("group"), added.Is("end"), added.Is("on"), added.Is("builtIn")));
        Assert.Equal(HttpStatusCode.OK, changed.Status);
        Assert.Equal(JsonValueKind.Null, after.GetProperty("group").ValueKind);
        Assert.False(after.Is("on"));
        Assert.False(after.Is("end"));
        Assert.Equal("publisher", Assert.Single(after.Items("matches")).Text("by"));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Contains("Added the watched program ngrok", log);
        Assert.Contains("Deleted the watched program ngrok tunnel", log);
    }

    [Fact]
    public async Task A_client_is_told_the_programs_that_are_on_and_reach_its_group_with_a_stamp_that_changes_with_them()
    {
        var admin = await App.SignedIn();
        var (pc, _) = await Computer(admin);
        var (server, _) = await Computer(admin, "DC01", "Windows Server 2022 Standard");
        await admin.PostAsJsonAsync("/api/devices/watch", new
        {
            name = "AnyDesk",
            matches = new[] { new { by = "publisher", value = "AnyDesk Software GmbH" } },
            group = "servers",
            start = false,
        }).Ok();
        var rubeus = Program(await admin.GetJson("/api/devices/watch"), "Rubeus").Text("id");

        var onPc = (await CheckIn(pc)).GetProperty("watch");
        var onServer = (await CheckIn(server, "DC01", "Windows Server 2022 Standard")).GetProperty("watch");
        await admin.PostAsJsonAsync($"/api/devices/watch/{rubeus}/on", new { on = false }).Ok();
        var later = (await CheckIn(pc)).GetProperty("watch");
        var same = (await CheckIn(pc)).GetProperty("watch");
        static string[] Names(JsonElement watch) => [.. watch.Items("programs").Select(p => p.Text("name"))];
        var anydesk = onServer.Items("programs").Single(p => p.Text("name") == "AnyDesk");

        Assert.Equal(["Mimikatz", "Rubeus", Third], Names(onPc));
        Assert.Equal(["Mimikatz", "Rubeus", Third, "AnyDesk"], Names(onServer));
        Assert.Equal((false, true, true, false), (anydesk.Is("start"), anydesk.Is("install"), anydesk.Is("arrive"), anydesk.Is("end")));
        Assert.Equal("publisher", anydesk.GetProperty("matches")[0].Text("by"));
        Assert.Equal(["Mimikatz", Third], Names(later));
        Assert.NotEqual(onPc.Text("stamp"), later.Text("stamp"));
        Assert.NotEqual(onPc.Text("stamp"), onServer.Text("stamp"));
        Assert.Equal(later.Text("stamp"), same.Text("stamp"));
    }

    [Fact]
    public async Task A_sighting_is_written_on_the_computer_raises_the_banner_and_seen_again_at_once_is_counted_not_alerted_again()
    {
        var admin = await App.SignedIn();
        var (pc, id) = await Computer(admin);
        var mimikatz = Program(await admin.GetJson("/api/devices/watch"), "Mimikatz").Text("id");
        var banners = App.Services.GetRequiredService<Banners>();
        object Seen(string how = "started") => new
        {
            program = mimikatz,
            how,
            path = @"C:\Users\shop\Downloads\svch0st.exe",
            user = @"CONTOSO\shop",
            command = "svch0st.exe privilege::debug",
            by = "inside",
            value = "mimikatz*",
            ended = true,
        };

        var first = await pc.PostAsJsonAsync("/api/clients/seen", Seen());
        var again = await pc.PostAsJsonAsync("/api/clients/seen", Seen());
        var raised = banners.Open();
        App.Clock.Advance(TimeSpan.FromMinutes(3));
        await pc.PostAsJsonAsync("/api/clients/seen", Seen()).Ok();
        var view = await admin.GetJson("/api/devices/watch");
        var activity = await admin.GetStringAsync($"/api/clients/{id}/activity");
        var fired = (await admin.GetJson("/api/event-alerts")).Items("fired");
        var seen = view.Items("seen");

        Assert.True(first.IsSuccessStatusCode);
        Assert.True(again.IsSuccessStatusCode);

        var banner = Assert.Single(raised);
        Assert.Equal("Mimikatz was started on PC-SHOP", banner.Title);
        Assert.Contains(@"C:\Users\shop\Downloads\svch0st.exe", banner.Text);
        Assert.Contains("Matched by name stored in the file: mimikatz*", banner.Text);
        Assert.Contains("The client ended it.", banner.Text);
        Assert.Equal(2, banners.Open().Count);
        Assert.Equal(2, seen.Count);
        Assert.Equal([1, 2], seen.Select(s => s.Number("times")));
        Assert.Equal(3, Program(view, "Mimikatz").Number("seen"));
        Assert.Equal("PC-SHOP", Program(view, "Mimikatz").Text("lastOn"));
        Assert.Contains("Mimikatz was started on PC-SHOP", activity);
        Assert.Equal(2, fired.Count);
        Assert.All(fired, f => Assert.Equal(("critical", "shop"), (f.Text("severity"), f.Text("subject"))));
    }

    [Fact]
    public async Task A_computer_sending_many_new_sightings_in_an_hour_is_counted_after_twenty_not_alerted_on_each()
    {
        var admin = await App.SignedIn();
        var (pc, _) = await Computer(admin);
        var mimikatz = Program(await admin.GetJson("/api/devices/watch"), "Mimikatz").Text("id");

        for (var i = 0; i < Watching.MostAnHour + 5; i++)
        {
            await pc.PostAsJsonAsync("/api/clients/seen", new
            {
                program = mimikatz,
                how = "started",
                path = $@"C:\Users\shop\Downloads\m{i}.exe",
                by = "inside",
                value = "mimikatz*",
            }).Ok();
        }

        var seen = (await admin.GetJson("/api/devices/watch")).Items("seen");
        var fired = (await admin.GetJson("/api/event-alerts")).Items("fired");
        App.Clock.Advance(TimeSpan.FromMinutes(61));
        await pc.PostAsJsonAsync("/api/clients/seen", new
        {
            program = mimikatz,
            how = "started",
            path = @"C:\Users\shop\Downloads\later.exe",
            by = "inside",
            value = "mimikatz*",
        }).Ok();
        admin = await App.SignedIn(); // signed out after half an hour idle
        var after = (await admin.GetJson("/api/devices/watch")).Items("seen");

        Assert.Equal(Watching.MostAnHour, seen.Count);
        Assert.Equal(6, seen.Max(s => s.Number("times"))); // the last new one, and the five after it
        Assert.InRange(fired.Count, 1, Watching.MostAnHour);
        Assert.Equal(Watching.MostAnHour + 1, after.Count);
    }

    [Fact]
    public async Task An_alert_that_names_a_program_takes_the_place_of_the_one_for_any_program()
    {
        var admin = await App.SignedIn();
        var (pc, _) = await Computer(admin);
        var me = await admin.AddMail("IT team");
        await admin.PostAsJsonAsync("/api/devices/watch", new
        {
            name = "AnyDesk",
            matches = new[] { new { by = "publisher", value = "AnyDesk Software GmbH" } },
        }).Ok();
        await admin.PostAsJsonAsync("/api/event-alerts/rules", new
        {
            @event = "dev.program",
            name = "AnyDesk seen",
            severity = "info",
            to = new[] { me },
            conditions = new[]
            {
                new { field = "program", op = "is", value = "anydesk" },
                new { field = "seen", op = "is", value = "installed" },
            },
        }).Ok();
        var view = await admin.GetJson("/api/devices/watch");
        var anydesk = Program(view, "AnyDesk");
        var banners = App.Services.GetRequiredService<Banners>();

        await pc.PostAsJsonAsync("/api/clients/seen", new
        {
            program = anydesk.Text("id"),
            how = "installed",
            path = "AnyDesk",
            by = "publisher",
            value = "AnyDesk Software GmbH",
        }).Ok();
        var quiet = banners.Open().Count;
        await pc.PostAsJsonAsync("/api/clients/seen", new
        {
            program = Program(view, "Rubeus").Text("id"),
            how = "arrived",
            path = @"C:\Windows\Temp\r.exe",
            user = @"BUILTIN\Administrators",
            source = "https://example.com/r.exe",
            by = "text",
            value = "some text inside",
        }).Ok();
        var loud = banners.Open();
        var fired = (await admin.GetJson("/api/event-alerts")).Items("fired").OrderBy(f => f.GetProperty("at").GetDateTime()).ToList();

        Assert.Equal(["IT team"], anydesk.Items("sendTo").Select(x => x.GetString()));
        Assert.False(anydesk.Is("loud"));
        Assert.True(Program(view, "Rubeus").Is("loud"));
        Assert.Equal(0, quiet);
        Assert.Equal("A file of Rubeus arrived on PC-SHOP", Assert.Single(loud).Title);
        Assert.Contains("Came from https://example.com/r.exe.", loud[0].Text);
        Assert.Contains(@"The file belongs to BUILTIN\Administrators.", loud[0].Text);
        Assert.Equal(2, fired.Count);
        Assert.Contains(fired, f => f.Text("title") == "AnyDesk was installed on PC-SHOP" && f.Text("severity") == "info");
        Assert.Single(App.Mail.Sent);
    }

    [Fact]
    public async Task Only_an_approved_client_reports_a_sighting_and_only_a_role_that_may_change_the_list_does()
    {
        var admin = await App.SignedIn();
        var (pc, _) = await Computer(admin);
        var waiting = await App.CreateClient().PostAsJsonAsync("/api/clients/join", new
        {
            computer = "PC-NEW",
            os = "Windows 11 Pro",
            version = "1.1.505",
        }).Json();
        var pending = App.CreateClient();
        pending.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "RabbidLab-Client", $"{waiting.Text("id")}:{waiting.Text("secret")}");
        var mimikatz = Program(await admin.GetJson("/api/devices/watch"), "Mimikatz").Text("id");
        var role = await admin.PostAsJsonAsync("/api/roles", new { name = "Help desk", color = "#5FD4A0" }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new
        {
            name = "Help desk",
            color = "#5FD4A0",
            permissions = new[] { "seats.view" },
        }).Ok();
        await admin.PostAsJsonAsync("/api/accounts", new { username = "desk1", password = "user password", roles = new[] { role } }).Ok();
        var desk = await App.SignedIn("desk1", "user password");

        var stranger = await App.CreateClient().PostAsJsonAsync("/api/clients/seen", new { program = mimikatz, how = "started" });
        var notYet = await pending.PostAsJsonAsync("/api/clients/seen", new { program = mimikatz, how = "started" });
        var unknown = await pc.PostAsJsonAsync("/api/clients/seen", new { program = "nothing", how = "started" }).Json();
        var odd = await pc.PostAsJsonAsync("/api/clients/seen", new { program = mimikatz, how = "dreamt" }).Json();
        var told = (await CheckIn(pending, "PC-NEW")).GetProperty("watch").ValueKind;
        var reads = await desk.GetAsync("/api/devices/watch");
        var adds = await desk.PostAsJsonAsync("/api/devices/watch", new
        {
            name = "ngrok",
            matches = new[] { new { by = "name", value = "ngrok*.exe" } },
        });
        var deletes = await desk.PostAsync($"/api/devices/watch/{mimikatz}/delete", null);

        Assert.Equal(HttpStatusCode.Unauthorized, stranger.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, notYet.StatusCode);
        Assert.False(unknown.Is("known"));
        Assert.False(odd.Is("known"));
        Assert.Equal(JsonValueKind.Null, told);
        Assert.Empty(App.Services.GetRequiredService<Watching>().Seen());
        Assert.Empty(App.Services.GetRequiredService<Banners>().Open());
        Assert.Equal(HttpStatusCode.OK, reads.StatusCode);
        Assert.False((await reads.Json()).Is("canAlerts"));
        Assert.Equal(HttpStatusCode.Forbidden, adds.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deletes.StatusCode);
    }
}
