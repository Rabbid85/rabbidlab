using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Imaging;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class InstallsTests : AppTests
{
    private readonly byte[] image = RandomNumberGenerator.GetBytes(200_000);

    public InstallsTests()
    {
        var file = Path.Combine(Data, "Office PC.wim");
        File.WriteAllBytes(file, image);
        File.WriteAllText(Path.Combine(Data, "images.json"), JsonSerializer.Serialize(new
        {
            images = new[]
            {
                new
                {
                    id = "img1",
                    name = "Office PC",
                    os = "Windows 11 Pro",
                    from = "REF-VM",
                    file,
                    size = image.Length,
                    hash = Convert.ToHexString(SHA256.HashData(image)),
                },
            },
        }));
    }

    private JobRunner Engine => App.Services.GetRequiredService<JobRunner>();

    private Installs Installs => App.Services.GetRequiredService<Installs>();

    private async Task<HttpClient> Admin()
    {
        var admin = await App.Admin();
        await admin.MakeBootMedia();
        return admin;
    }

    private static Task<string> Setup(HttpClient admin, string name = "Front office", string? image = "img1") =>
        Setup(admin, name, image, new { kind = "message", pick = $"{name} is ready" });

    private static async Task<string> Setup(HttpClient admin, string name, string? image, params object[] steps) =>
        await admin.PostAsJsonAsync("/api/imaging/setups", new
        {
            name,
            image,
            blocks = new[] { new { name = $"{name} steps", steps } },
        }).Id();

    private async Task<(string Id, HttpClient Client)> Computer(string computer, string os = "Windows 11 Pro", string? serial = null)
    {
        var (id, client, _) = await Join(computer, os, null);
        if (serial is not null)
        {
            await client.PostAsJsonAsync("/api/clients/inventory", new { serial }).Ok();
        }

        return (id, client);
    }

    private async Task<(string Id, HttpClient Client, bool Approved)> Join(string computer, string os, string? ticket)
    {
        var joining = new { computer, os, version = "1.1.577", ticket };
        var joined = await App.CreateClient().PostAsJsonAsync("/api/clients/join", joining).Json();
        var id = joined.Text("id");
        return (id, App.ClientOf(id, joined.Text("secret")), joined.Is("approved"));
    }

    private static async Task<JsonElement> Taken(HttpClient client) => Assert.Single(await client.TakeJobs());

    private static string Text(JsonElement taken) => taken.GetProperty("steps")[0].Text("text");

    private static Task<HttpResponseMessage> Tool(HttpClient pc, string what, object say) =>
        pc.PostAsJsonAsync($"/api/imaging/start/install/{what}", say);

    private static async Task<(string Id, string Secret)> Hello(HttpClient pc, string serial, params object[] disks)
    {
        var hello = await pc.PostAsJsonAsync("/api/imaging/start/hello", new
        {
            serial,
            maker = "Dell",
            model = "OptiPlex 7010",
            mac = "B4:2E:99:0A:51:C3",
            via = "usb",
            disks,
        }).Json();
        return (hello.Text("id"), hello.Text("secret"));
    }

    private static object Disk(int number = 0, long gigabytes = 256) => new { number, name = "NVMe disk", size = gigabytes << 30 };

    private static async Task<JsonElement> Still(HttpClient pc, (string Id, string Secret) computer) =>
        await pc.PostAsJsonAsync("/api/imaging/start/still", new { id = computer.Id, secret = computer.Secret }).Json();

    private static Task<HttpResponseMessage> Approve(HttpClient admin, string id, string setup, string name, int? disk = null) =>
        admin.PostAsJsonAsync($"/api/imaging/new/{id}/approve", new { setup, name, disk });

    private static Task<JsonElement> New(HttpClient admin) => admin.GetJson("/api/imaging/new");

    private static object Reimage(string setup, string signedin = "warn") => new
    {
        kind = "reimage",
        pick = setup,
        set = new Dictionary<string, string[]> { ["signedin"] = [signedin] },
    };

    private static async Task<JsonElement> Run(HttpClient admin, string job) => (await admin.GetJson($"/api/jobs/{job}/runs"))[0];

    private static string State(JsonElement run) => run.GetProperty("brief").Text("state");

    private static List<string> Steps(JsonElement run) => [.. run.Items("steps").Select(s => s.Text("state"))];

    // the imaging tool's part, up to the restart into the new Windows
    private async Task Installed(string token)
    {
        var pc = App.CreateClient();
        await Tool(pc, "begin", new { token }).Ok();
        await Tool(pc, "say", new { token, state = "erasing" }).Ok();
        await Tool(pc, "say", new { token, state = "starting", percent = 100 }).Ok();
    }

    [Fact]
    public async Task A_new_computer_is_approved_installed_and_set_up()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var pc = App.CreateClient();
        var computer = await Hello(pc, "7XK2Q3", Disk());
        Assert.Equal("waiting", (await Still(pc, computer)).Text("state"));
        Assert.Equal(256L << 30, (await New(admin)).GetProperty("waiting")[0].GetProperty("disks")[0].GetProperty("size").GetInt64());

        await Approve(admin, computer.Id, setup, "pc-0404").Ok();
        Assert.Contains("already approved", await Approve(admin, computer.Id, setup, "PC-0404").Error());

        var first = await Still(pc, computer);
        Assert.Equal("install", first.Text("state"));

        var token = (await Still(pc, computer)).Text("token");

        // only the newest token works
        Assert.Equal(HttpStatusCode.NotFound, await Tool(pc, "begin", new { token = first.Text("token") }).Status());
        Assert.DoesNotContain(token, await File.ReadAllTextAsync(Path.Combine(Data, "installs.json")));

        var start = await Tool(pc, "begin", new { token }).Json();
        Assert.Equal(
            ("PC-0404", image.Length, 0, 256L << 30),
            (start.Text("computer"), start.Number("size"), start.Number("disk"), start.GetProperty("diskSize").GetInt64()));

        // before the tool has done anything, its token lets nobody in
        Assert.Equal("Pending approval", await Joining(token));

        await Tool(pc, "say", new { token, state = "downloading", percent = 40 }).Ok();
        var row = (await New(admin)).GetProperty("installs")[0];
        Assert.Equal(("downloading", 40, "PC-0404"), (row.Text("state"), row.Number("percent"), row.Text("computer")));
        Assert.Empty((await New(admin)).Items("waiting"));

        var ask = new HttpRequestMessage(HttpMethod.Get, "/api/imaging/start/install/image")
        {
            Headers = { Range = new RangeHeaderValue(150_000, null) },
        };
        ask.Headers.Add("X-Install", token);
        var rest = await pc.SendAsync(ask);
        Assert.Equal((HttpStatusCode.PartialContent, 150_000L), (rest.StatusCode, rest.Content.Headers.ContentRange!.From));
        Assert.Equal(image[150_000..], await rest.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, await pc.GetAsync("/api/imaging/start/install/image").Status());

        await Tool(pc, "say", new { token, state = "starting" }).Ok();

        var (id, client, approved) = await Join("WIN-TEMP", "Windows 11 Pro", token);
        Assert.True(approved);
        Assert.Equal("PC-0404", App.Services.GetRequiredService<Clients>().Find(id)!.Computer);
        Assert.Contains("Front office is ready", Text(await Taken(client)));
        Assert.Equal("done", (await New(admin)).GetProperty("installs")[0].Text("state"));

        // the answer got lost, so it asks again
        Assert.Equal(id, (await Join("PC-0404", "Windows 11 Pro", token)).Id);
        Assert.Equal(HttpStatusCode.NotFound, await Tool(pc, "begin", new { token }).Status());

        await admin.PostAsync($"/api/imaging/installs/{row.Text("id")}/remove", null).Ok();
        Assert.Empty((await New(admin)).Items("installs"));
    }

    private async Task<string> Joining(string token)
    {
        var clients = App.Services.GetRequiredService<Clients>();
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
        var pc = App.CreateClient();
        var computer = await Hello(pc, "7XK2Q3", Disk(0), Disk(1, 512));
        Assert.Contains("Select the disk", await Approve(admin, computer.Id, setup, "PC-0404").Error());
        Assert.Contains("Select the disk", await Approve(admin, computer.Id, setup, "PC-0404", 7).Error());
        Assert.Contains("up to 15", await Approve(admin, computer.Id, setup, "A-NAME-THAT-IS-TOO-LONG", 0).Error());
        Assert.Contains("letters, digits", await Approve(admin, computer.Id, setup, "-PC", 0).Error());
        Assert.Contains("another computer", await Approve(admin, computer.Id, setup, "pc-0001", 0).Error());
        Assert.Contains("no image", await Approve(admin, computer.Id, await Setup(admin, "Bare", null), "PC-0404", 0).Error());

        // the same serial number, so it is the same computer
        await Approve(admin, computer.Id, setup, "PC-0002", 1).Ok();
        Assert.Equal(known, Installs.All()[0].Client);

        var old = await pc.PostAsJsonAsync("/api/imaging/start/hello", new { serial = "OLD" }).Id();
        Assert.Contains("older version", await Approve(admin, old, setup, "PC-0404").Error());
        Assert.Contains("found no disk", await Approve(admin, (await Hello(pc, "NONE")).Id, setup, "PC-0404").Error());
        Assert.Contains("needs a disk of", await Approve(admin, (await Hello(pc, "SMALL", Disk(0, 8))).Id, setup, "PC-0404").Error());

        var gone = await Hello(pc, "GONE", Disk());
        App.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Contains("stopped responding", await Approve(admin, gone.Id, setup, "PC-0404").Error());
    }

    [Fact]
    public async Task A_new_computer_that_failed_waits_again_and_shows_why()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var pc = App.CreateClient();
        var computer = await Hello(pc, "7XK2Q3", Disk());
        await Approve(admin, computer.Id, setup, "PC-0404").Ok();
        var token = (await Still(pc, computer)).Text("token");
        await Installed(token);
        await Tool(pc, "failed", new { token, why = "DISM could not apply the image: Error 5" }).Ok();
        await Hello(pc, "7XK2Q3", Disk());
        var list = await New(admin);
        Assert.Equal("DISM could not apply the image: Error 5", Assert.Single(list.Items("waiting")).Text("problem"));
        Assert.Empty(list.Items("installs"));

        // nothing came from it for an hour
        computer = await Hello(pc, "QUIET", Disk());
        await Approve(admin, computer.Id, setup, "PC-0405").Ok();
        App.Clock.Advance(TimeSpan.FromMinutes(61));
        Engine.Tick();
        Assert.Equal(Installs.Failed, Installs.All().Single(i => i.Computer == "PC-0405").State);
    }

    [Fact]
    public async Task Why_the_imaging_tool_stopped_is_cut_and_cleaned_for_the_list_and_the_activity_log()
    {
        var admin = await Admin();
        var setup = await Setup(admin);

        async Task<string> Fail(string serial, string name, string why)
        {
            var pc = App.CreateClient();
            var computer = await Hello(pc, serial, Disk());
            await Approve(admin, computer.Id, setup, name).Ok();
            var token = (await Still(pc, computer)).Text("token");
            await Tool(pc, "failed", new { token, why }).Ok();
            return Installs.All().Single(install => install.Computer == name).Problem!;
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
        var job = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Reimage the front office",
            steps = new[] { Reimage(setup, "skip"), new { kind = "message", pick = "After it" } },
            clients = new[] { one, two, server },
            when = "now",
            retry = 3,
        }).Id();
        var listed = (await admin.GetJson("/api/jobs")).GetProperty("jobs")[0];
        Assert.Equal((0, 2), (listed.Number("retry"), listed.Number("erases")));
        Assert.All(new[] { "PC-0001", "PC-0002", "FS01" }, computer => Assert.Contains(computer, listed.Text("where")));

        var taken = await Taken(first);
        var other = await Taken(second);
        var token = TestImaging.TokenIn(Text(taken));
        Assert.Equal(64, token.Length);
        Assert.NotEqual(token, TestImaging.TokenIn(Text(other)));

        var page = await admin.GetStringAsync($"/api/devices/jobs/{taken.Text("id")}");
        Assert.DoesNotContain(token, page);
        Assert.Contains(DeviceJobs.SecretMark, page);

        foreach (var kept in Directory.GetFiles(Data, "*.json", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(token, await File.ReadAllTextAsync(kept));
        }

        var image = TestImaging.LinkIn(Text(taken), "/api/imaging/start/image/");
        Assert.Equal("the wim", await App.CreateClient().GetStringAsync(image));
        Assert.Equal(HttpStatusCode.BadRequest, await admin.PostAsync($"/api/clients/{one}/remove", null).Status());

        await first.ReportJob(taken, output: "Restarting into Rabbid Lab imaging.");
        await second.ReportJob(other, ReimageStep.WasSignedIn, "dana is signed in, so it was skipped. Nothing was changed.");
        Engine.Tick();
        Assert.Contains("restarting into the imaging tool", (await Run(admin, job)).GetProperty("steps")[0].Text("note"));

        await Installed(token);
        Engine.Tick();
        Assert.Contains("starting Windows for the first time", (await Run(admin, job)).GetProperty("steps")[0].Text("note"));

        var (id, client, approved) = await Join("PC-0001", "Windows 11 Pro", token);
        Assert.Equal((one, true), (id, approved));

        // the old Windows is nobody now
        Assert.Equal(HttpStatusCode.Unauthorized, await first.PostAsync("/api/clients/jobs/take", null).Status());

        Engine.Tick();
        var rest = await Taken(client);
        Assert.Equal(2, rest.Items("steps").Count);
        Assert.Contains("Front office is ready", Text(rest));
        Assert.Empty(await second.TakeJobs());

        await client.ReportJob(rest);
        Engine.Tick();
        var run = await Run(admin, job);
        Assert.Equal(["done", "done", "done"], Steps(run));
        Assert.Equal((JobRunner.Done, 1, 2), (State(run), run.GetProperty("brief").Number("done"), run.GetProperty("brief").Number("off")));

        var note = run.GetProperty("steps")[0].Text("note");
        Assert.StartsWith("Windows was installed on 1 of 2.", note);
        Assert.Contains("dana is signed in", note);
        Assert.Contains("FS01 is a server", run.GetProperty("brief").Text("problem"));
    }

    [Fact]
    public async Task A_computer_that_could_not_be_reimaged_gets_no_more_steps()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var (one, first) = await Computer("PC-0001");
        var (two, second) = await Computer("PC-0002");
        var job = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Reimage",
            steps = new[] { Reimage(setup) },
            clients = new[] { one, two },
            when = "now",
            fails = "goon",
        }).Id();
        await first.ReportJob(await Taken(first), 1, "Checked.\nIt is running on its battery. Plug it in. Nothing was changed.");
        await second.ReportJob(await Taken(second));
        Engine.Tick();
        await App.Later(admin, 6);

        // its old Windows is still there
        await second.PostAsJsonAsync("/api/clients/checkin", new { computer = "PC-0002", os = "Windows 11 Pro", version = "1.1.577" }).Ok();
        Engine.Tick();
        var run = await Run(admin, job);
        Assert.Equal((JobRunner.Failed, "failed", "skipped"), (State(run), Steps(run)[0], Steps(run)[1]));

        var note = run.GetProperty("steps")[0].Text("note");
        Assert.Contains("PC-0001: It is running on its battery. Plug it in. Nothing was changed.", note);
        Assert.Contains("PC-0002: It started its old Windows again", note);
        Assert.Empty(await first.TakeJobs());
        Assert.Empty(await second.TakeJobs());
    }

    [Fact]
    public async Task A_job_that_reimages_names_its_computers_and_what_it_uses_cannot_be_deleted()
    {
        var admin = await App.Admin();
        var setup = await Setup(admin);
        var (one, _) = await Computer("PC-0001");
        Task<HttpResponseMessage> Save(object steps, object? more = null, string when = "day") =>
            admin.PostAsJsonAsync("/api/jobs", new { name = "Reimage", steps, all = more is null, clients = more, when, at = "02:00" });
        Assert.Contains("cannot run on every computer", await Save(new[] { Reimage(setup) }).Error());
        Assert.Contains("one Reimage step", await Save(new[] { Reimage(setup), Reimage(setup) }, new[] { one }).Error());
        Assert.Contains("no image", await Save(new[] { Reimage(await Setup(admin, "Bare", null)) }, new[] { one }).Error());

        // copying user files with no folder typed is not the same as erasing them
        Assert.Contains(
            "shared folder",
            await Save(new[] { new { kind = "reimage", pick = setup, set = new { files = new[] { "" } } } }, new[] { one }).Error());
        Assert.Contains("Add at least one computer", await Save(new[] { Reimage(setup) }, Array.Empty<string>()).Error());
        Assert.Contains(
            "cannot reimage",
            await admin.PostAsJsonAsync("/api/imaging/setups", new
            {
                name = "Again",
                blocks = new[] { new { name = "Again", steps = new[] { Reimage(setup) } } },
            }).Error());

        var job = await Save(new[] { Reimage(setup) }, new[] { one }).Id();
        Assert.Contains("The job Reimage", await admin.PostAsync($"/api/imaging/setups/{setup}/delete", null).Error());
        Assert.Contains("The setup Front office", await admin.PostAsync("/api/imaging/images/img1/delete", null).Error());

        // without a boot image it stops before it reaches a computer
        await admin.PostAsJsonAsync($"/api/jobs/{job}/run", new { }).Ok();
        Assert.Contains("boot image has not been made", (await Run(admin, job)).GetProperty("steps")[0].Text("note"));

        // more than ten at once takes typing how many
        List<string> many = [one];
        for (var number = 2; number < 13; number++)
        {
            many.Add((await Computer($"PC-{number:0000}")).Id);
        }

        Assert.Contains("erases 12 computers", await Save(new[] { Reimage(setup) }, many).Error());

        // turned off it asked for nothing, so turning it on does
        var off = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Later",
            steps = new[] { Reimage(setup) },
            clients = many,
            on = false,
            when = "day",
            at = "02:00",
        }).Id();
        Assert.Contains("erases 12 computers", await admin.PostAsJsonAsync($"/api/jobs/{off}/on", new { on = true }).Error());

        await admin.PostAsJsonAsync($"/api/jobs/{off}/on", new { on = true, count = 12 }).Ok();
    }

    [Fact]
    public async Task A_workflow_runs_a_job_with_all_its_steps_and_one_that_reimages_starts_only_on_purpose()
    {
        var admin = await Admin();
        var setup = await Setup(admin);
        var (one, pc) = await Computer("PC-0001");
        var plain = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Get it ready",
            steps = new object[]
            {
                new { kind = "message", pick = "First" },
                new { kind = "restart", pick = "always" },
                new { kind = "message", pick = "Second" },
            },
            all = true,
            when = "hand",
        }).Id();
        var erase = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Start over",
            steps = new[] { Reimage(setup) },
            clients = new[] { one },
            when = "hand",
        }).Id();
        Task<HttpResponseMessage> Flow(string name, string job, string when) => admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name,
            on = true,
            when,
            publish = true,
            all = true,
            jobs = new[] { job },
        });

        var flow = await Flow("New hires", plain, "approved").Id();
        await admin.PostAsync($"/api/devices/workflows/{flow}/run", null).Ok();
        var taken = await Taken(pc);
        Assert.Equal(2, taken.Items("steps").Count);

        await pc.ReportJob(taken);
        Engine.Tick();
        Assert.Empty(await pc.TakeJobs());

        await App.Later(admin, 8);
        Engine.Tick();
        Assert.Contains("Second", Text(await Taken(pc)));

        var listed = (await admin.GetJson("/api/devices/workflows"))[0];
        Assert.Equal((JsonValueKind.String, plain), (listed.GetProperty("lastJobRun").ValueKind, listed.GetProperty("jobs")[0].Text("id")));

        await admin.Confirm("correct horse");
        Assert.Contains("The workflow New hires", await admin.PostAsJsonAsync("/api/jobs/delete", new { ids = new[] { plain } }).Error());
        Assert.Contains("only start when a computer is approved", await Flow("Erase", erase, "online").Error());

        await Flow("Erase", erase, "approved").Id();

        // a job in a workflow that starts on anything else can not be made to reimage
        await Flow("Back online", plain, "online").Id();
        Assert.Contains(
            "The workflow Back online runs this job",
            await admin.PostAsJsonAsync("/api/jobs", new
            {
                id = plain,
                name = "Get it ready",
                steps = new[] { Reimage(setup) },
                clients = new[] { one },
                when = "hand",
            }).Error());
    }

    [Fact]
    public async Task The_script_a_reimaged_computer_runs_is_PowerShell_whatever_is_chosen()
    {
        string Script(string signedIn) => ReimageStep.Make(new ReimageOrder(
            "Front office",
            5L << 30,
            ["https://lab.contoso.com:8421"],
            Installs.NewTicket(),
            new string('A', 64),
            new Dictionary<string, List<string>> { ["signedin"] = [signedIn], ["files"] = [@"\\FS01\UserFiles"] })).Text;

        string[] scripts = [Script("warn"), Script("skip"), Script("now")];

        Assert.Equal("", await PowerShell.ProblemsIn(scripts));

        // it looks at the battery before it changes anything
        var order = new Regex(
            @"Stop-Here 'It is running on its battery.*New-Item -ItemType Directory -Force \$folder",
            RegexOptions.Singleline);
        Assert.All(scripts, script => Assert.Matches(order, script));
    }

    [Fact]
    public void Only_the_approved_disk_inside_the_computer_is_erased()
    {
        const long Room = 20L << 30;
        const long Size = 256L << 30;
        Assert.Null(InstallPlan.Problem(0, Size, Room, 17, Size));
        Assert.Null(InstallPlan.Problem(0, null, Room, 11, Size));
        Assert.Contains("no longer", InstallPlan.Problem(0, Size, Room, null, 0));
        Assert.Contains("size is different", InstallPlan.Problem(0, Size, Room, 17, Size * 2));
        Assert.Contains("needs 20 GB", InstallPlan.Problem(0, null, Room, 17, 8L << 30));

        // unknown, tape, FireWire, SSA, Fibre Channel, USB, iSCSI, SD, a file, Storage Spaces
        foreach (var outside in new[] { 0, 2, 4, 5, 6, 7, 9, 12, 15, 16 })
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

        XNamespace unattend = "urn:schemas-microsoft-com:unattend";
        var answers = XDocument.Parse(InstallPlan.Unattend("PC-0404"));
        Assert.Equal("PC-0404", answers.Descendants(unattend + "ComputerName").Single().Value);
    }
}
