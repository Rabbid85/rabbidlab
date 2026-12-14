using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Access for a set time: a role given for minutes ends by the server's clock, time is added or it is ended early, its end goes in the activity log once, nobody gives themselves more while their own access is for a time,
/// and a job still waiting for a computer is taken back when whoever started it no longer may.</summary>
public sealed class TimedAccessTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-timed-" + Guid.NewGuid().ToString("N"));
    private TestApp app;

    public TimedAccessTests()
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

    /// <summary>A role in tier 2 with these levels in the groups of computers and these permissions. Its id.</summary>
    private static async Task<string> Role(HttpClient admin, string name, Dictionary<string, int> levels, params string[] permissions)
    {
        var role = (await Json(await admin.PostAsJsonAsync("/api/roles", new { name, color = "#5FD4A0" }))).GetProperty("id").GetString()!;
        (await admin.PostAsJsonAsync($"/api/roles/{role}", new { name, color = "#5FD4A0", tier = 2, permissions, levels })).EnsureSuccessStatusCode();
        return role;
    }

    /// <summary>A local account, signed in, that has just confirmed who it is.</summary>
    private async Task<HttpClient> Person(string name)
    {
        app.Services.GetRequiredService<Accounts>().Add(name, $"{name} password", Roles.User);
        var page = app.Page();
        (await page.PostAsJsonAsync("/api/signin", new { username = name, password = $"{name} password" })).EnsureSuccessStatusCode();
        await TestApp.Confirm(page, $"{name} password");
        return page;
    }

    /// <summary>The clock moves on, with every open page asking the server something every two minutes as a real one does, so its session stays.</summary>
    private async Task Pass(TimeSpan time, params HttpClient[] pages)
    {
        for (var left = time; left > TimeSpan.Zero; left -= TimeSpan.FromMinutes(2))
        {
            app.Clock.Advance(left < TimeSpan.FromMinutes(2) ? left : TimeSpan.FromMinutes(2));
            foreach (var page in pages)
            {
                (await page.GetAsync("/api/signin")).EnsureSuccessStatusCode();
            }
        }
    }

    private static Task<HttpResponseMessage> Give(HttpClient by, string role, string name, int? minutes = null, string? reason = null) =>
        by.PostAsJsonAsync($"/api/roles/{role}/members", new { kind = "local", name, minutes, reason });

    private static Task<HttpResponseMessage> More(HttpClient by, string role, string name, int minutes) => by.PostAsJsonAsync($"/api/roles/{role}/members/time", new { kind = "local", name, minutes });

    private static Task<HttpResponseMessage> End(HttpClient by, string role, string name) => by.PostAsJsonAsync($"/api/roles/{role}/members/end", new { kind = "local", name });

    private static async Task<JsonElement> Member(HttpClient admin, string role, string name) =>
        (await admin.GetFromJsonAsync<JsonElement>("/api/roles")).GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("id").GetString() == role)
            .GetProperty("members").EnumerateArray().Single(m => m.GetProperty("name").GetString() == name);

    private static async Task<JsonElement> Me(HttpClient page) => (await page.GetFromJsonAsync<JsonElement>("/api/signin")).GetProperty("user");

    private static async Task<List<JsonElement>> Logged(HttpClient admin, string action) =>
        [.. (await admin.GetFromJsonAsync<JsonElement>("/api/activity?count=1000")).EnumerateArray().Where(e => e.GetProperty("action").GetString() == action)];

    private async Task<(string Id, string Secret)> Joined(string computer, string os)
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.541" }));
        return (j.GetProperty("id").GetString()!, j.GetProperty("secret").GetString()!);
    }

    private HttpClient As((string Id, string Secret) computer)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{computer.Id}:{computer.Secret}");
        return client;
    }

    private static async Task<List<JsonElement>> Take(HttpClient computer) => [.. (await Json(await computer.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray()];

    private static async Task<JsonElement> Target(HttpClient admin, string job) => (await admin.GetFromJsonAsync<JsonElement>($"/api/devices/jobs/{job}")).GetProperty("targets")[0];

    private static async Task<string> Restart(HttpClient by, string computer) =>
        (await Json((await by.PostAsJsonAsync("/api/devices/run", new { kind = "restart", clients = new[] { computer } })).EnsureSuccessStatusCode())).GetProperty("id").GetString()!;

    [Fact]
    public async Task A_role_given_for_minutes_ends_by_the_servers_clock_and_is_refused_from_then_on()
    {
        var admin = await app.SignedIn();
        var role = await Role(admin, "Log reader", new(), Permissions.ActivityView);
        var dana = await Person("dana");
        Assert.Equal(HttpStatusCode.Forbidden, (await dana.GetAsync("/api/activity")).StatusCode);
        var before = (await dana.GetAsync("/api/signin")).Headers.GetValues("X-Access").Single();

        // Shorter than five minutes, or past five years, is not a time a role is given for.
        Assert.Equal("Select a length of time from 5 minutes to five years.", await Error(await Give(admin, role, "dana", 4)));
        Assert.Equal("Select a length of time from 5 minutes to five years.", await Error(await Give(admin, role, "dana", 6 * 366 * 1440)));

        var given = app.Clock.GetUtcNow().UtcDateTime;
        (await Give(admin, role, "dana", 10, "Read the log")).EnsureSuccessStatusCode();
        var m = await Member(admin, role, "dana");
        Assert.Equal(10, m.GetProperty("minutes").GetInt32());
        Assert.Equal(given.AddMinutes(10), m.GetProperty("ends").GetDateTime().ToUniversalTime(), TimeSpan.FromSeconds(1));

        // Their open page is told: every answer carries a number that has moved, and what they are told about themselves has the role and its end.
        Assert.NotEqual(before, (await dana.GetAsync("/api/signin")).Headers.GetValues("X-Access").Single());
        Assert.Equal(HttpStatusCode.OK, (await dana.GetAsync("/api/activity")).StatusCode);
        var ends = (await Me(dana)).GetProperty("ends").EnumerateArray().Single();
        Assert.Equal((role, "Log reader"), (ends.GetProperty("id").GetString(), ends.GetProperty("name").GetString()));
        Assert.Equal(given.AddMinutes(10), ends.GetProperty("ends").GetDateTime().ToUniversalTime(), TimeSpan.FromSeconds(1));
        // Someone signed out is told nothing.
        Assert.False((await app.Page().GetAsync("/api/signin")).Headers.Contains("X-Access"));

        // To the second, with nothing but the clock moving.
        await Pass(TimeSpan.FromSeconds(9 * 60 + 58), dana, admin);
        Assert.Equal(HttpStatusCode.OK, (await dana.GetAsync("/api/activity")).StatusCode);
        app.Clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(HttpStatusCode.Forbidden, (await dana.GetAsync("/api/activity")).StatusCode);
        Assert.Empty((await Me(dana)).GetProperty("ends").EnumerateArray());
        Assert.DoesNotContain(role, (await Me(dana)).GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("id").GetString()));

        // A role with no end is not one that ends.
        await TestApp.Confirm(admin, "correct horse");
        (await Give(admin, role, "dana")).EnsureSuccessStatusCode();
        Assert.Empty((await Me(dana)).GetProperty("ends").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, (await Member(admin, role, "dana")).GetProperty("ends").ValueKind);
    }

    [Fact]
    public async Task Time_is_added_or_it_is_ended_early_and_its_end_goes_in_the_activity_log_once()
    {
        var admin = await app.SignedIn();
        var clock = app.Services.GetRequiredService<RoleClock>();
        var role = await Role(admin, "Log reader", new(), Permissions.ActivityView);
        var dana = await Person("dana");
        (await Give(admin, role, "dana", 10, "Read the log")).EnsureSuccessStatusCode();
        var add = (await Logged(admin, "role.member.add")).Single();
        Assert.Equal("Gave Log reader to the local account dana for 10 minutes", add.GetProperty("title").GetString());
        Assert.Contains("10 minutes after it was given. Reason: Read the log", add.GetProperty("detail").GetString());

        // More time gives access for longer, so it is asked for again who you are; less than five minutes more is not added.
        var unsure = app.Page();
        (await unsure.PostAsJsonAsync("/api/signin", new { username = "admin", password = "correct horse" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await More(unsure, role, "dana", 30)).StatusCode);
        Assert.Equal("Add from 5 minutes up to five years from now.", await Error(await More(admin, role, "dana", 3)));
        var was = (await Member(admin, role, "dana")).GetProperty("ends").GetDateTime();
        (await More(admin, role, "dana", 30)).EnsureSuccessStatusCode();
        var m = await Member(admin, role, "dana");
        Assert.Equal((was.AddMinutes(30), 40), (m.GetProperty("ends").GetDateTime(), m.GetProperty("minutes").GetInt32()));
        Assert.Equal("Added 30 minutes to the local account dana's Log reader assignment", (await Logged(admin, "role.member.time")).Single().GetProperty("title").GetString());
        await Pass(TimeSpan.FromMinutes(11), dana, admin);
        await TestApp.Confirm(admin, "correct horse");
        Assert.Equal(HttpStatusCode.OK, (await dana.GetAsync("/api/activity")).StatusCode);

        // Where it works or why changes without its end moving: the end comes back as it was sent.
        (await admin.PostAsJsonAsync($"/api/roles/{role}/members/edit", new { kind = "local", name = "dana", ends = m.GetProperty("ends").GetString(), reason = "The log and the report" })).EnsureSuccessStatusCode();
        m = await Member(admin, role, "dana");
        Assert.Equal((was.AddMinutes(30), 40, "The log and the report"), (m.GetProperty("ends").GetDateTime(), m.GetProperty("minutes").GetInt32(), m.GetProperty("reason").GetString()));

        // Ended now, it is refused at once, stays listed as ended, and the clock does not write it down a second time as ending by itself.
        (await End(admin, role, "dana")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await dana.GetAsync("/api/activity")).StatusCode);
        Assert.Equal("Ended the local account dana's Log reader assignment", (await Logged(admin, "role.member.end")).Single().GetProperty("title").GetString());
        Assert.Equal("This assignment has already ended.", await Error(await End(admin, role, "dana")));
        Assert.Equal("This assignment has ended. Give the role again.", await Error(await More(admin, role, "dana", 30)));
        clock.Look();
        Assert.Empty(await Logged(admin, "role.member.ended"));

        // Given again, it takes the ended one's place. When its time is up the log is told once, however often the clock looks.
        (await Give(admin, role, "dana", 5)).EnsureSuccessStatusCode();
        Assert.Equal(5, (await Member(admin, role, "dana")).GetProperty("minutes").GetInt32());
        Assert.Equal("The local account dana is already a member of Log reader.", await Error(await Give(admin, role, "dana", 5)));
        clock.Look();
        Assert.Empty(await Logged(admin, "role.member.ended"));
        await Pass(TimeSpan.FromMinutes(6), admin);
        await TestApp.Confirm(admin, "correct horse");
        clock.Look();
        clock.Look();
        var ended = (await Logged(admin, "role.member.ended")).Single();
        Assert.Equal(("The local account dana no longer has Log reader", "It was given for 5 minutes and ended by itself."), (ended.GetProperty("title").GetString(), ended.GetProperty("detail").GetString()));

        // One with no end has no time to add to, and the last administrator with no end cannot be ended.
        (await Give(admin, role, "dana")).EnsureSuccessStatusCode();
        Assert.Equal("This assignment has no end, so there is no time to add.", await Error(await More(admin, role, "dana", 30)));
        Assert.Equal("The Administrator role must keep someone without an end date.", await Error(await End(admin, Roles.Admin, "admin")));
    }

    [Fact]
    public async Task Someone_whose_own_access_is_for_a_set_time_cannot_give_themselves_a_role_or_more_time()
    {
        var admin = await app.SignedIn();
        var role = await Role(admin, "Log reader", new(), Permissions.ActivityView);
        var dana = await Person("dana");
        await Person("sam");
        (await Give(admin, Roles.Admin, "dana", 60)).EnsureSuccessStatusCode();
        const string own = "Your own access is for a set time, so you can't give yourself a role or more time. Someone else who manages roles has to.";

        // More time, no end at all, or another role for themselves: each is refused while Administrator is theirs only for the hour.
        Assert.Equal(own, await Error(await More(dana, Roles.Admin, "dana", 60)));
        Assert.Equal(own, await Error(await dana.PostAsJsonAsync($"/api/roles/{Roles.Admin}/members/edit", new { kind = "local", name = "dana" })));
        Assert.Equal(own, await Error(await dana.PostAsJsonAsync($"/api/roles/{Roles.Admin}/members/edit", new { kind = "local", name = "dana", minutes = 600 })));
        Assert.Equal(own, await Error(await Give(dana, role, "dana")));
        // Giving a role to someone else is what the hour is for, and ending their own early is always theirs to do.
        (await Give(dana, role, "sam", 30)).EnsureSuccessStatusCode();
        // An administrator with no end adds time to hers.
        (await More(admin, Roles.Admin, "dana", 60)).EnsureSuccessStatusCode();
        Assert.Equal(120, (await Member(admin, Roles.Admin, "dana")).GetProperty("minutes").GetInt32());
        (await End(dana, Roles.Admin, "dana")).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await Give(dana, role, "sam")).StatusCode);

        // Someone who has Administrator with no end is on no clock: they may give themselves another role, as before.
        (await Give(admin, role, "admin", 30)).EnsureSuccessStatusCode();
        (await More(admin, role, "admin", 30)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_job_still_waiting_is_taken_back_when_whoever_started_it_no_longer_may_and_a_running_one_finishes()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        var clock = app.Services.GetRequiredService<RoleClock>();
        var fs = await Joined("FS01", "Windows Server 2022 Standard");
        var pc = await Joined("SHOP-PC", "Windows 11 Pro");
        var servers = await Role(admin, "Server team", new() { ["servers"] = DeviceGroups.Run }, Permissions.SeatsView, Permissions.SeatsActions);
        var desk = await Role(admin, "Help desk", new() { ["workstations"] = DeviceGroups.Run }, Permissions.SeatsView, Permissions.SeatsActions);
        var dana = await Person("dana");
        (await Give(admin, desk, "dana")).EnsureSuccessStatusCode();
        (await Give(admin, servers, "dana", 10)).EnsureSuccessStatusCode();

        // Three restarts while she has both: the file server takes the first, the second still waits for it, and the third waits for a workstation her other role reaches.
        var running = await Restart(dana, fs.Id);
        Assert.Equal(running, (await Take(As(fs))).Single().GetProperty("id").GetString());
        var waiting = await Restart(dana, fs.Id);
        var hers = await Restart(dana, pc.Id);

        await Pass(TimeSpan.FromMinutes(11), dana, admin);
        await TestApp.Confirm(admin, "correct horse");
        clock.Look();
        var gone = await Target(admin, waiting);
        Assert.Equal(("cancelled", "Not run: dana no longer has access to do this on FS01."), (gone.GetProperty("state").GetString(), gone.GetProperty("problem").GetString()));
        Assert.Equal("waiting", (await Target(admin, hers)).GetProperty("state").GetString());
        Assert.Equal("running", (await Target(admin, running)).GetProperty("state").GetString());
        // What had started finishes, and the workstation still gets its restart.
        (await As(fs).PostAsJsonAsync("/api/clients/jobs/done", new { id = running, steps = new[] { new { exit = 0, output = "", seconds = 1.0 } } })).EnsureSuccessStatusCode();
        Assert.Equal("done", (await Target(admin, running)).GetProperty("state").GetString());
        Assert.Equal(hers, (await Take(As(pc))).Single().GetProperty("id").GetString());

        // Whatever took the access away, a computer that comes back is handed nothing its starter may no longer do there: here the role is ended by hand and the clock has not looked.
        (await Give(admin, servers, "dana", 10)).EnsureSuccessStatusCode();
        await TestApp.Confirm(dana, "dana password");
        var late = await Restart(dana, fs.Id);
        (await End(admin, servers, "dana")).EnsureSuccessStatusCode();
        Assert.Empty(await Take(As(fs)));
        Assert.Equal("cancelled", (await Target(admin, late)).GetProperty("state").GetString());

        // An administrator's own job is never in doubt.
        var mine = await Restart(admin, fs.Id);
        clock.Look();
        Assert.Equal(mine, (await Take(As(fs))).Single().GetProperty("id").GetString());
    }

    [Fact]
    public async Task Assignments_that_ended_before_this_version_are_not_written_in_the_log_again()
    {
        var admin = await app.SignedIn();
        var role = await Role(admin, "Log reader", new(), Permissions.ActivityView);
        await Person("dana");
        (await Give(admin, role, "dana", 5)).EnsureSuccessStatusCode();
        app.Clock.Advance(TimeSpan.FromMinutes(6));
        app.Dispose();

        // The file as 1.1.540 wrote it: version 10, and nothing that says an end was noted.
        var path = Path.Combine(data, "roles.json");
        var f = JsonNode.Parse(File.ReadAllText(path))!;
        f["version"] = 10;
        foreach (var m in f["roles"]!.AsArray().SelectMany(r => r!["members"]!.AsArray()))
        {
            m!.AsObject().Remove("closed");
            m.AsObject().Remove("minutes");
            if (m["name"]!.GetValue<string>() == "dana")
            {
                m["ends"] = DateTime.UtcNow.AddDays(-3);
            }
        }
        File.WriteAllText(path, f.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Delete(path + ".bak");
        app = new TestApp(data);
        admin = await app.SignedIn();

        app.Services.GetRequiredService<RoleClock>().Look();
        Assert.Empty(await Logged(admin, "role.member.ended"));
        Assert.Equal(11, JsonNode.Parse(File.ReadAllText(path))!["version"]!.GetValue<int>());
        // It is still listed, as ended, and can be given again.
        Assert.True((await Member(admin, role, "dana")).GetProperty("ends").GetDateTime() < DateTime.UtcNow);
        (await Give(admin, role, "dana", 5)).EnsureSuccessStatusCode();
    }
}
