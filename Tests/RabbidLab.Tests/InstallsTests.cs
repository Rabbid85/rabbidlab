using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Imaging;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Installing Windows from an image: approving a new computer, a job that reimages computers, a workflow that runs a job, and what the imaging tool would do to a disk.</summary>
public sealed class InstallsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-installs-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] image = RandomNumberGenerator.GetBytes(200_000);
    private readonly TestApp app;

    public InstallsTests()
    {
        Directory.CreateDirectory(data);
        var file = Path.Combine(data, "Office PC.wim");
        File.WriteAllBytes(file, image);
        File.WriteAllText(Path.Combine(data, "images.json"), JsonSerializer.Serialize(new
        {
            images = new[] { new { id = "img1", name = "Office PC", os = "Windows 11 Pro", from = "REF-VM", file, size = image.Length, hash = Convert.ToHexString(SHA256.HashData(image)) } },
        }));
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

    private JobRunner Engine => app.Services.GetRequiredService<JobRunner>();

    private Installs All => app.Services.GetRequiredService<Installs>();

    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<string> Error(HttpResponseMessage r) => (await Json(r)).GetProperty("error").GetString()!;

    private static async Task<string> Saved(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    private async Task<HttpClient> Admin(bool media = true)
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        if (media)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync("/api/imaging/boot/make", null)).StatusCode);
            for (var i = 0; i < 500 && !(await admin.GetFromJsonAsync<JsonElement>("/api/imaging/boot")).GetProperty("ready").GetBoolean(); i++)
            {
                await Task.Delay(20);
            }
        }
        return admin;
    }

    private static Task<string> Setup(HttpClient admin, string name = "Front office", string? image = "img1") => Setup(admin, name, image, new { kind = "message", pick = $"{name} is ready" });

    private static async Task<string> Setup(HttpClient admin, string name, string? image, params object[] steps) =>
        await Saved(await admin.PostAsJsonAsync("/api/imaging/setups", new { name, image, blocks = new[] { new { name = $"{name} steps", steps } } }));

    private async Task<(string Id, HttpClient Client)> Computer(string computer, string os = "Windows 11 Pro", string? serial = null)
    {
        var (id, client, _) = await Join(computer, os, null);
        if (serial is not null)
        {
            (await client.PostAsJsonAsync("/api/clients/inventory", new { serial })).EnsureSuccessStatusCode();
        }
        return (id, client);
    }

    private async Task<(string Id, HttpClient Client, bool Approved)> Join(string computer, string os, string? ticket)
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.577", ticket }));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{j.GetProperty("id").GetString()}:{j.GetProperty("secret").GetString()}");
        return (j.GetProperty("id").GetString()!, client, j.GetProperty("approved").GetBoolean());
    }

    private static async Task<JsonElement> Taken(HttpClient client) => Assert.Single((await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray());

    private static async Task<int> Waiting(HttpClient client) => (await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").GetArrayLength();

    private static Task<HttpResponseMessage> Report(HttpClient client, JsonElement taken, int exit = 0, string output = "Done.") =>
        client.PostAsJsonAsync("/api/clients/jobs/done", new { id = taken.GetProperty("id").GetString(), steps = taken.GetProperty("steps").EnumerateArray().Select(_ => new { exit, output, seconds = 1 }) });

    private static string Text(JsonElement taken) => taken.GetProperty("steps")[0].GetProperty("text").GetString()!;

    private static Task<HttpResponseMessage> Tool(HttpClient pc, string what, object say) => pc.PostAsJsonAsync($"/api/imaging/start/install/{what}", say);

    private static async Task<(string Id, string Secret)> Hello(HttpClient pc, string serial, params object[] disks)
    {
        var hello = await Json(await pc.PostAsJsonAsync("/api/imaging/start/hello", new { serial, maker = "Dell", model = "OptiPlex 7010", mac = "B4:2E:99:0A:51:C3", via = "usb", disks }));
        return (hello.GetProperty("id").GetString()!, hello.GetProperty("secret").GetString()!);
    }

    private static object Disk(int number = 0, long gb = 256) => new { number, name = "NVMe disk", size = gb << 30 };

    private static async Task<JsonElement> Still(HttpClient pc, (string Id, string Secret) me) => await Json(await pc.PostAsJsonAsync("/api/imaging/start/still", new { id = me.Id, secret = me.Secret }));

    private static Task<HttpResponseMessage> Approve(HttpClient admin, string id, string setup, string name, int? disk = null) => admin.PostAsJsonAsync($"/api/imaging/new/{id}/approve", new { setup, name, disk });

    private static Task<JsonElement> New(HttpClient admin) => admin.GetFromJsonAsync<JsonElement>("/api/imaging/new");

    private static object Reimage(string setup, string signedin = "warn") => new { kind = "reimage", pick = setup, set = new Dictionary<string, string[]> { ["signedin"] = [signedin] } };

    private static async Task<JsonElement> Run(HttpClient admin, string job) => (await admin.GetFromJsonAsync<JsonElement>($"/api/jobs/{job}/runs"))[0];

    private static string State(JsonElement run) => run.GetProperty("brief").GetProperty("state").GetString()!;

    private static List<string> Steps(JsonElement run) => [.. run.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("state").GetString()!)];

    // Moves the clock on with the page open, so its session stays alive.
    private async Task Later(HttpClient page, int minutes)
    {
        for (; minutes > 0; minutes -= 2)
        {
            app.Clock.Advance(TimeSpan.FromMinutes(Math.Min(2, minutes)));
            (await page.GetAsync("/api/confirm")).EnsureSuccessStatusCode();
        }
    }

    // The imaging tool's part, from the token to a restart into the new Windows.
    private async Task Installed(string token)
    {
        var pc = app.CreateClient();
        (await Tool(pc, "begin", new { token })).EnsureSuccessStatusCode();
        (await Tool(pc, "say", new { token, state = "erasing" })).EnsureSuccessStatusCode();
        (await Tool(pc, "say", new { token, state = "starting", percent = 100 })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_new_computer_is_approved_installed_and_set_up()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var pc = app.CreateClient();
        var me = await Hello(pc, "7XK2Q3", Disk());
        Assert.Equal("waiting", (await Still(pc, me)).GetProperty("state").GetString());
        Assert.Equal(256L << 30, (await New(admin)).GetProperty("waiting")[0].GetProperty("disks")[0].GetProperty("size").GetInt64());

        (await Approve(admin, me.Id, setup, "pc-0404")).EnsureSuccessStatusCode();
        Assert.Contains("already approved", await Error(await Approve(admin, me.Id, setup, "PC-0404")));
        var first = await Still(pc, me);
        Assert.Equal("install", first.GetProperty("state").GetString());
        var token = (await Still(pc, me)).GetProperty("token").GetString()!;
        Assert.Equal(HttpStatusCode.NotFound, (await Tool(pc, "begin", new { token = first.GetProperty("token").GetString() })).StatusCode); // only the newest one
        Assert.DoesNotContain(token, await File.ReadAllTextAsync(Path.Combine(data, "installs.json")));

        var start = await Json(await Tool(pc, "begin", new { token }));
        Assert.Equal(("PC-0404", image.Length, 0, 256L << 30), (start.GetProperty("computer").GetString(), start.GetProperty("size").GetInt32(), start.GetProperty("disk").GetInt32(), start.GetProperty("diskSize").GetInt64()));
        Assert.Equal("Pending approval", await Joining(token)); // before the tool has done anything, its token lets nobody in
        (await Tool(pc, "say", new { token, state = "downloading", percent = 40 })).EnsureSuccessStatusCode();
        var row = (await New(admin)).GetProperty("installs")[0];
        Assert.Equal(("downloading", 40, "PC-0404"), (row.GetProperty("state").GetString(), row.GetProperty("percent").GetInt32(), row.GetProperty("computer").GetString()));
        Assert.Empty((await New(admin)).GetProperty("waiting").EnumerateArray());
        var ask = new HttpRequestMessage(HttpMethod.Get, "/api/imaging/start/install/image") { Headers = { Range = new RangeHeaderValue(150_000, null) } };
        ask.Headers.Add("X-Install", token);
        var rest = await pc.SendAsync(ask);
        Assert.Equal((HttpStatusCode.PartialContent, 150_000L), (rest.StatusCode, rest.Content.Headers.ContentRange!.From));
        Assert.Equal(image[150_000..], await rest.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await pc.GetAsync("/api/imaging/start/install/image")).StatusCode);
        (await Tool(pc, "say", new { token, state = "starting" })).EnsureSuccessStatusCode();

        // The new Windows' client is let in, and gets the setup's steps.
        var (id, client, approved) = await Join("WIN-TEMP", "Windows 11 Pro", token);
        Assert.True(approved);
        Assert.Equal("PC-0404", app.Services.GetRequiredService<Clients>().Find(id)!.Computer);
        Assert.Contains("Front office is ready", Text(await Taken(client)));
        Assert.Equal("done", (await New(admin)).GetProperty("installs")[0].GetProperty("state").GetString());
        Assert.Equal(id, (await Join("PC-0404", "Windows 11 Pro", token)).Id); // the answer got lost: the same computer again
        Assert.Equal(HttpStatusCode.NotFound, (await Tool(pc, "begin", new { token })).StatusCode);
        (await admin.PostAsync($"/api/imaging/installs/{row.GetProperty("id").GetString()}/remove", null)).EnsureSuccessStatusCode();
        Assert.Empty((await New(admin)).GetProperty("installs").EnumerateArray());
    }

    // Joins with a token while computers wait for approval, and removes what came of it.
    private async Task<string> Joining(string token)
    {
        var clients = app.Services.GetRequiredService<Clients>();
        clients.SetApprove(true);
        var (id, _, approved) = await Join("SOMEONE", "Windows 11 Pro", token);
        clients.Remove(id);
        clients.SetApprove(false);
        return approved ? "Approved" : "Pending approval";
    }

    [Fact]
    public async Task A_new_computer_is_approved_only_with_a_name_a_disk_and_an_image_that_fit()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        await Computer("PC-0001", serial: "OTHER");
        var (known, _) = await Computer("PC-0002", serial: "7XK2Q3");
        var pc = app.CreateClient();
        var me = await Hello(pc, "7XK2Q3", Disk(0), Disk(1, 512));
        Assert.Contains("Select the disk", await Error(await Approve(admin, me.Id, setup, "PC-0404")));
        Assert.Contains("Select the disk", await Error(await Approve(admin, me.Id, setup, "PC-0404", 7)));
        Assert.Contains("up to 15", await Error(await Approve(admin, me.Id, setup, "A-NAME-THAT-IS-TOO-LONG", 0)));
        Assert.Contains("letters, digits", await Error(await Approve(admin, me.Id, setup, "-PC", 0)));
        Assert.Contains("another computer", await Error(await Approve(admin, me.Id, setup, "pc-0001", 0)));
        Assert.Contains("no image", await Error(await Approve(admin, me.Id, await Setup(admin, "Bare", null), "PC-0404", 0)));

        // The same computer, by its serial number, comes back as itself.
        (await Approve(admin, me.Id, setup, "PC-0002", 1)).EnsureSuccessStatusCode();
        Assert.Equal(known, All.All()[0].Client);

        Assert.Contains("older version", await Error(await Approve(admin, (await Json(await pc.PostAsJsonAsync("/api/imaging/start/hello", new { serial = "OLD" }))).GetProperty("id").GetString()!, setup, "PC-0404")));
        Assert.Contains("found no disk", await Error(await Approve(admin, (await Hello(pc, "NONE")).Id, setup, "PC-0404")));
        Assert.Contains("needs a disk of", await Error(await Approve(admin, (await Hello(pc, "SMALL", Disk(0, 8))).Id, setup, "PC-0404")));
        var gone = await Hello(pc, "GONE", Disk());
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Contains("stopped responding", await Error(await Approve(admin, gone.Id, setup, "PC-0404")));
    }

    [Fact]
    public async Task A_new_computer_that_failed_waits_again_and_shows_why()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var pc = app.CreateClient();
        var me = await Hello(pc, "7XK2Q3", Disk());
        (await Approve(admin, me.Id, setup, "PC-0404")).EnsureSuccessStatusCode();
        var token = (await Still(pc, me)).GetProperty("token").GetString()!;
        await Installed(token);
        (await Tool(pc, "failed", new { token, why = "DISM could not apply the image: Error 5" })).EnsureSuccessStatusCode();
        await Hello(pc, "7XK2Q3", Disk());
        var list = await New(admin);
        Assert.Equal("DISM could not apply the image: Error 5", Assert.Single(list.GetProperty("waiting").EnumerateArray()).GetProperty("problem").GetString());
        Assert.Empty(list.GetProperty("installs").EnumerateArray());

        // Nothing came from it for an hour: given up on, and in the activity log.
        me = await Hello(pc, "QUIET", Disk());
        (await Approve(admin, me.Id, setup, "PC-0405")).EnsureSuccessStatusCode();
        app.Clock.Advance(TimeSpan.FromMinutes(61));
        Engine.Tick();
        Assert.Equal(Installs.Failed, All.All().Single(i => i.Computer == "PC-0405").State);
    }

    [Fact]
    public async Task Why_the_imaging_tool_stopped_is_cut_and_cleaned_for_the_list_and_the_activity_log()
    {
        var admin = await Admin();
        var setup = await Setup(admin);

        async Task<string> Fail(string serial, string name, string why)
        {
            var pc = app.CreateClient();
            var me = await Hello(pc, serial, Disk());
            (await Approve(admin, me.Id, setup, name)).EnsureSuccessStatusCode();
            var token = (await Still(pc, me)).GetProperty("token").GetString()!;
            (await Tool(pc, "failed", new { token, why })).EnsureSuccessStatusCode();
            return All.All().Single(install => install.Computer == name).Problem!;
        }

        var longest = await Fail("7XK2Q3", "PC-0406", new string('x', 5000));
        var empty = await Fail("7XK2Q4", "PC-0407", "\u0001\u0002");

        Assert.Equal(500, longest.Length);
        Assert.Equal("The imaging tool stopped.", empty);
        var log = await admin.GetStringAsync("/api/activity");
        Assert.Contains(longest, log);
        Assert.DoesNotContain(longest + "x", log);
    }

    [Fact]
    public async Task A_job_reimages_its_computers_and_goes_on_with_the_setup_on_the_ones_that_came_back()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var (one, first) = await Computer("PC-0001");
        var (two, second) = await Computer("PC-0002");
        var (server, _) = await Computer("FS01", "Windows Server 2022 Standard");
        var job = await Saved(await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Reimage the front office", steps = new[] { Reimage(setup, "skip"), new { kind = "message", pick = "After it" } }, clients = new[] { one, two, server }, when = "now", retry = 3,
        }));
        var listed = (await admin.GetFromJsonAsync<JsonElement>("/api/jobs")).GetProperty("jobs")[0];
        Assert.Equal((0, "PC-0001, PC-0002, FS01", 2), (listed.GetProperty("retry").GetInt32(), string.Join(", ", listed.GetProperty("where").GetString()!.Replace(" and ", ", ").Split(", ").OrderBy(x => x == "FS01" ? 1 : 0)), listed.GetProperty("erases").GetInt32()));

        var a = await Taken(first);
        var b = await Taken(second);
        var token = Text(a).Split("{\"token\":\"")[1].Split('"')[0];
        Assert.Equal(64, token.Length);
        Assert.NotEqual(token, Text(b).Split("{\"token\":\"")[1].Split('"')[0]);
        var page = await admin.GetStringAsync($"/api/devices/jobs/{a.GetProperty("id").GetString()}");
        Assert.DoesNotContain(token, page);
        Assert.Contains(DeviceJobs.SecretMark, page);
        foreach (var kept in Directory.GetFiles(data, "*.json", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(token, await File.ReadAllTextAsync(kept));
        }
        Assert.Equal("the wim", await app.CreateClient().GetStringAsync("/api/imaging/start/image/" + Text(a).Split("/api/imaging/start/image/")[1].Split('"')[0]));
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync($"/api/clients/{one}/remove", null)).StatusCode);

        await Report(first, a, output: "Restarting into Rabbid Lab imaging.");
        await Report(second, b, ReimageStep.WasSignedIn, "dana is signed in, so it was skipped. Nothing was changed.");
        Engine.Tick();
        Assert.Contains("restarting into the imaging tool", (await Run(admin, job)).GetProperty("steps")[0].GetProperty("note").GetString());
        await Installed(token);
        Engine.Tick();
        Assert.Contains("starting Windows for the first time", (await Run(admin, job)).GetProperty("steps")[0].GetProperty("note").GetString());

        var (id, client, approved) = await Join("PC-0001", "Windows 11 Pro", token);
        Assert.Equal((one, true), (id, approved));
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.PostAsync("/api/clients/jobs/take", null)).StatusCode); // the old Windows is no one now
        Engine.Tick();
        var rest = await Taken(client);
        Assert.Equal(2, rest.GetProperty("steps").GetArrayLength());
        Assert.Contains("Front office is ready", Text(rest));
        Assert.Equal(0, await Waiting(second));
        await Report(client, rest);
        Engine.Tick();
        var run = await Run(admin, job);
        Assert.Equal(["done", "done", "done"], Steps(run));
        Assert.Equal((JobRunner.Done, 1, 2), (State(run), run.GetProperty("brief").GetProperty("done").GetInt32(), run.GetProperty("brief").GetProperty("off").GetInt32()));
        var note = run.GetProperty("steps")[0].GetProperty("note").GetString();
        Assert.StartsWith("Windows was installed on 1 of 2.", note);
        Assert.Contains("dana is signed in", note);
        Assert.Contains("FS01 is a server", run.GetProperty("brief").GetProperty("problem").GetString());
    }

    [Fact]
    public async Task A_computer_that_could_not_be_reimaged_gets_no_more_steps()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var (one, first) = await Computer("PC-0001");
        var (two, second) = await Computer("PC-0002");
        var job = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Reimage", steps = new[] { Reimage(setup) }, clients = new[] { one, two }, when = "now", fails = "goon" }));
        await Report(first, await Taken(first), 1, "Checked.\nIt is running on its battery. Plug it in. Nothing was changed.");
        await Report(second, await Taken(second));
        Engine.Tick();
        await Later(admin, 6);
        (await second.PostAsJsonAsync("/api/clients/checkin", new { computer = "PC-0002", os = "Windows 11 Pro", version = "1.1.577" })).EnsureSuccessStatusCode(); // its old Windows is still there
        Engine.Tick();
        var run = await Run(admin, job);
        Assert.Equal((JobRunner.Failed, "failed", "skipped"), (State(run), Steps(run)[0], Steps(run)[1]));
        var note = run.GetProperty("steps")[0].GetProperty("note").GetString();
        Assert.Contains("PC-0001: It is running on its battery. Plug it in. Nothing was changed.", note);
        Assert.Contains("PC-0002: It started its old Windows again", note);
        Assert.Equal((0, 0), (await Waiting(first), await Waiting(second)));
    }

    [Fact]
    public async Task A_job_that_reimages_names_its_computers_and_what_it_uses_cannot_be_deleted()
    {
        var admin = await Admin(media: false);
        var setup = await Setup(admin);
        var (one, _) = await Computer("PC-0001");
        Task<HttpResponseMessage> Save(object steps, object? more = null, string when = "day") =>
            admin.PostAsJsonAsync("/api/jobs", new { name = "Reimage", steps, all = more is null, clients = more, when, at = "02:00" });
        Assert.Contains("cannot run on every computer", await Error(await Save(new[] { Reimage(setup) })));
        Assert.Contains("one Reimage step", await Error(await Save(new[] { Reimage(setup), Reimage(setup) }, new[] { one })));
        Assert.Contains("no image", await Error(await Save(new[] { Reimage(await Setup(admin, "Bare", null)) }, new[] { one })));
        // Copying user files with no folder typed is not the same as erasing them.
        Assert.Contains("shared folder", await Error(await Save(new[] { new { kind = "reimage", pick = setup, set = new { files = new[] { "" } } } }, new[] { one })));
        Assert.Contains("Add at least one computer", await Error(await Save(new[] { Reimage(setup) }, Array.Empty<string>())));
        Assert.Contains("cannot reimage", await Error(await admin.PostAsJsonAsync("/api/imaging/setups", new { name = "Again", blocks = new[] { new { name = "Again", steps = new[] { Reimage(setup) } } } })));

        var job = await Saved(await Save(new[] { Reimage(setup) }, new[] { one }));
        Assert.Contains("The job Reimage", await Error(await admin.PostAsync($"/api/imaging/setups/{setup}/delete", null)));
        Assert.Contains("The setup Front office", await Error(await admin.PostAsync("/api/imaging/images/img1/delete", null)));
        // With no boot image it stops before it reaches a computer.
        (await admin.PostAsJsonAsync($"/api/jobs/{job}/run", new { })).EnsureSuccessStatusCode();
        Assert.Contains("boot image has not been made", (await Run(admin, job)).GetProperty("steps")[0].GetProperty("note").GetString());

        // More than ten at once takes typing how many.
        List<string> many = [one];
        for (var i = 2; i < 13; i++)
        {
            many.Add((await Computer($"PC-{i:0000}")).Id);
        }
        Assert.Contains("erases 12 computers", await Error(await Save(new[] { Reimage(setup) }, many)));
        // Saved turned off it asks for nothing, so turning it on does.
        var off = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Later", steps = new[] { Reimage(setup) }, clients = many, on = false, when = "day", at = "02:00" }));
        Assert.Contains("erases 12 computers", await Error(await admin.PostAsJsonAsync($"/api/jobs/{off}/on", new { on = true })));
        (await admin.PostAsJsonAsync($"/api/jobs/{off}/on", new { on = true, count = 12 })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task A_workflow_runs_a_job_with_all_its_steps_and_one_that_reimages_starts_only_on_purpose()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var (one, pc) = await Computer("PC-0001");
        var plain = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Get it ready", steps = new object[] { new { kind = "message", pick = "First" }, new { kind = "restart", pick = "always" }, new { kind = "message", pick = "Second" } }, all = true, when = "hand" }));
        var erase = await Saved(await admin.PostAsJsonAsync("/api/jobs", new { name = "Start over", steps = new[] { Reimage(setup) }, clients = new[] { one }, when = "hand" }));
        Task<HttpResponseMessage> Flow(string name, string job, string when) => admin.PostAsJsonAsync("/api/devices/workflows", new { name, on = true, when, publish = true, all = true, jobs = new[] { job } });

        // Its steps go out up to the restart, and the rest after it.
        var flow = await Saved(await Flow("New hires", plain, "approved"));
        (await admin.PostAsync($"/api/devices/workflows/{flow}/run", null)).EnsureSuccessStatusCode();
        var taken = await Taken(pc);
        Assert.Equal(2, taken.GetProperty("steps").GetArrayLength());
        await Report(pc, taken);
        Engine.Tick();
        Assert.Equal(0, await Waiting(pc));
        await Later(admin, 8);
        Engine.Tick();
        Assert.Contains("Second", Text(await Taken(pc)));
        var listed = (await admin.GetFromJsonAsync<JsonElement>("/api/devices/workflows"))[0];
        Assert.Equal((JsonValueKind.String, plain), (listed.GetProperty("lastJobRun").ValueKind, listed.GetProperty("jobs")[0].GetProperty("id").GetString()));

        await TestApp.Confirm(admin, "correct horse");
        Assert.Contains("The workflow New hires", await Error(await admin.PostAsJsonAsync("/api/jobs/delete", new { ids = new[] { plain } })));
        Assert.Contains("only start when a computer is approved", await Error(await Flow("Erase", erase, "online")));
        await Saved(await Flow("Erase", erase, "approved"));

        // A job in a workflow that starts on anything else can't be made to reimage.
        await Saved(await Flow("Back online", plain, "online"));
        Assert.Contains("The workflow Back online runs this job", await Error(await admin.PostAsJsonAsync("/api/jobs", new { id = plain, name = "Get it ready", steps = new[] { Reimage(setup) }, clients = new[] { one }, when = "hand" })));
    }

    [Fact]
    public async Task The_script_a_reimaged_computer_runs_is_PowerShell_whatever_is_chosen()
    {
        foreach (var signedIn in new[] { "warn", "skip", "now" })
        {
            var settings = new Dictionary<string, List<string>> { ["signedin"] = [signedIn], ["files"] = [@"\\FS01\UserFiles"] };
            var step = ReimageStep.Make(new ReimageOrder("Front office", 5L << 30, ["https://lab.contoso.com:8421"], Installs.NewTicket(), new string('A', 64), settings));
            Assert.Equal("", await ParseErrors(step.Text));
            Assert.True(step.Text.IndexOf("Stop-Here 'It is running on its battery", StringComparison.Ordinal) < step.Text.IndexOf("New-Item -ItemType Directory -Force $folder", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Only_the_approved_disk_inside_the_computer_is_erased()
    {
        const long Room = 20L << 30, Size = 256L << 30;
        Assert.Null(InstallPlan.Problem(0, Size, Room, 17, Size));
        Assert.Null(InstallPlan.Problem(0, null, Room, 11, Size));
        Assert.Contains("no longer", InstallPlan.Problem(0, Size, Room, null, 0));
        Assert.Contains("size is different", InstallPlan.Problem(0, Size, Room, 17, Size * 2));
        Assert.Contains("needs 20 GB", InstallPlan.Problem(0, null, Room, 17, 8L << 30));
        foreach (var outside in new[] { 0, 2, 4, 5, 6, 7, 9, 12, 15, 16 }) // unknown, tape, FireWire, SSA, Fibre Channel, USB, iSCSI, SD, a file, Storage Spaces
        {
            Assert.Contains("not a disk inside", InstallPlan.Problem(0, Size, Room, outside, Size));
        }
        Assert.Equal(('S', 'W', 'R'), InstallPlan.Letters("XC"));
        Assert.Equal(('W', 'T', 'U'), InstallPlan.Letters("sr"));
        Assert.Throws<InvalidOperationException>(() => InstallPlan.Letters("DEFGHIJKLMNOPQRSTUVW"));
        var uefi = InstallPlan.DiskPart(3, true, ('S', 'W', 'R'));
        Assert.StartsWith("select disk 3\r\nclean\r\nconvert gpt\r\n", uefi);
        Assert.Contains("format quick fs=ntfs label=\"Windows\"\r\nassign letter=W", uefi);
        Assert.Contains("active", InstallPlan.DiskPart(0, false, ('S', 'W', 'R')));
        XNamespace ns = "urn:schemas-microsoft-com:unattend";
        Assert.Equal("PC-0404", XDocument.Parse(InstallPlan.Unattend("PC-0404")).Descendants(ns + "ComputerName").Single().Value);
    }

    private async Task<string> ParseErrors(string script)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "";
        }
        var file = Path.Combine(data, "reimage.ps1");
        await File.WriteAllTextAsync(file, script);
        using var p = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -NonInteractive -Command \"$e = $null; [void][Management.Automation.Language.Parser]::ParseFile('{file}', [ref]$null, [ref]$e); $e | ForEach-Object Message\"")
        {
            RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
        })!;
        var said = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        return said.Trim();
    }
}
