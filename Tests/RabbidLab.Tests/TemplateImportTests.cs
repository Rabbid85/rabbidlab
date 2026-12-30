using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class TemplateImportTests : FolderTests
{
    private readonly TestApp first;
    private readonly TestApp second;

    public TemplateImportTests()
    {
        first = Company("first");
        second = Company("second");
        first.AddInstallers();
    }

    public override void Dispose()
    {
        first.Dispose();
        second.Dispose();
        base.Dispose();
    }

    private TestApp Company(string name) => new(Directory.CreateDirectory(Path.Combine(Data, name)).FullName);

    private static T Of<T>(TestApp app) where T : notnull => app.Services.GetRequiredService<T>();

    private static async Task<byte[]> Export(TestApp app, HttpClient admin, string name, bool installers = true, params string[] picks)
    {
        if (picks.Length == 0)
        {
            picks = [.. (await admin.GetJson("/api/templates")).Items("things").Select(t => t.Text("key"))];
        }

        var had = Of<CompanyTemplates>(app).All().FirstOrDefault(t => t.Name == name)?.Id;
        var id = await admin.PostAsJsonAsync("/api/templates", new { id = had, name, picks }).Id();
        var link = (await admin.PostAsJsonAsync($"/api/templates/{id}/export", new { installers }).Json()).Text("link");
        return await admin.GetByteArrayAsync(link);
    }

    private static Task<HttpResponseMessage> Send(HttpClient admin, byte[] file) =>
        admin.PostAsync("/api/templates/import", new ByteArrayContent(file));

    private static Task<string> Open(HttpClient admin, byte[] file) => Send(admin, file).Id();

    private static Task<JsonElement> View(HttpClient admin, string id) => admin.GetJson($"/api/templates/import/{id}");

    private static Dictionary<string, JsonElement> Rows(JsonElement view) => view.Items("rows").ToDictionary(r => r.Text("name"));

    private static string State(JsonElement view, string name) => Rows(view)[name].Text("state");

    private static string? What(JsonElement view, string name) => Rows(view)[name].Text("what");

    // not the jobs every install starts with
    private static IEnumerable<string> Asked(JsonElement view) =>
        view.Items("asks")
            .Where(a => a.Items("for").Any(k => k.GetString()!.Split(':')[1].All(char.IsAsciiHexDigit)))
            .Select(a => a.Text("key"))
            .Order(StringComparer.Ordinal);

    private static string[] Keys(JsonElement view, params string[] names) => [.. names.Select(n => Rows(view)[n].Text("key"))];

    private static async Task<JsonElement> Import(HttpClient admin, string id, string[] picks, Dictionary<string, string[]>? answers = null)
    {
        await admin.PostAsJsonAsync($"/api/templates/import/{id}/run", new { picks, answers }).Ok();
        await Wait.Until(async () => !(await View(admin, id)).Is("running"), "the import to finish");
        return await View(admin, id);
    }

    private static byte[] Changed(byte[] file, Action<JsonObject> change)
    {
        using var kept = new MemoryStream();
        kept.Write(file);
        using (var zip = new ZipArchive(kept, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("setup.json")!;
            JsonObject template;
            using (var read = entry.Open())
            {
                template = JsonNode.Parse(read)!.AsObject();
            }

            change(template);
            entry.Delete();
            using var write = zip.CreateEntry("setup.json").Open();
            write.Write(Encoding.UTF8.GetBytes(template.ToJsonString()));
        }

        return kept.ToArray();
    }

    // a company with one of everything a file can hold
    private async Task<HttpClient> Company()
    {
        var admin = await first.Admin();
        Assert.Null(Of<DeviceScripts>(first).AddCategory("Kiosks"));

        var kiosks = await AddKiosks(admin);
        var software = await admin.AddSoftwareGroup(await admin.AddPackage());
        await admin.PostAsJsonAsync("/api/imaging/setups", new
        {
            name = "Workstation",
            blocks = new[]
            {
                new { name = "Software", steps = new object[] { new { kind = "swgroup", pick = software }, new { kind = "updates" } } },
            },
        }).Id();
        await AddJobs(admin, kiosks, software);
        AddPersonWorkflow();

        var role = await admin.PostAsJsonAsync("/api/roles", new
        {
            name = "Help desk",
            color = "#5FD4A0",
            permissions = new[] { "seats.view", "ad.view" },
            levels = new Dictionary<string, int> { [kiosks] = 2 },
        }).Id();
        await admin.PostAsJsonAsync($"/api/roles/{role}", new { scope = new[] { "OU=Austin,DC=contoso,DC=com" } }).Ok();
        await admin.AddAlertType("Critical", 0, again: 60);
        return admin;
    }

    private static async Task<string> AddKiosks(HttpClient admin)
    {
        var policy = await admin.PostAsJsonAsync("/api/devices/policies", new { name = "Kiosk policy", from = "workstations" }).Id();
        await admin.PostAsJsonAsync($"/api/devices/policies/{policy}", new { help = false, unlock = 60 }).Ok();
        var kiosks = await admin.PostAsJsonAsync("/api/devices/groups", new { name = "Kiosks", parent = "workstations" }).Id();
        await admin.PostAsJsonAsync("/api/devices/policies/use", new { group = kiosks, policy }).Ok();
        return kiosks;
    }

    private async Task AddJobs(HttpClient admin, string kiosks, string software)
    {
        var (pc, _) = await first.Join("CONTOSO-PC7");
        var script = await admin.AddScript("Clear the kiosk cache", categories: ["Kiosks"]);
        var job = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Clean the kiosks",
            steps = new object[] { new { kind = "script", pick = script }, new { kind = "swgroup", pick = software } },
            groups = new[] { kiosks },
            clients = new[] { pc },
            when = "day",
            at = "03:00",
        }).Id();
        await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Fix one computer",
            steps = new[] { new { kind = "gpupdate" } },
            all = true,
            @if = "name",
            ifText = "CONTOSO-PC7",
            when = "day",
            at = "04:00",
        }).Id();
        await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Scan the network",
            steps = new[]
            {
                new
                {
                    kind = "scan",
                    scan = new { targets = new[] { new { cidr = "10.10.1.0/24", name = "Office" } }, timeout = 1000, pings = 1 },
                },
            },
            when = "hour",
        }).Id();
        await admin.PostAsJsonAsync("/api/devices/workflows", new
        {
            name = "New kiosk",
            on = true,
            when = "approved",
            all = true,
            jobs = new[] { job },
        }).Id();
    }

    private void AddPersonWorkflow()
    {
        var people = Of<PersonJobs>(first);
        var (leave, problem) = people.SaveJob(
            new PersonJobForm(
                null,
                "Close and archive",
                null,
                [new PersonField { Label = "Office", Kind = "choice", Choices = ["OU=Austin,DC=contoso,DC=com"] }],
                [
                    new PersonStep { Kind = "disable" },
                    new PersonStep { Kind = "move", Values = new() { ["ou"] = "OU=Former,DC=contoso,DC=com" } },
                    new PersonStep { Kind = "archive" },
                    new PersonStep { Kind = "email", Values = new() { ["to"] = "{Manager}", ["subject"] = "Bye" } },
                ]),
            "admin");
        Assert.Null(problem);
        Assert.Null(
            people.SaveFlow(
                new PersonFlowForm(null, "Offboard and archive", null, true, "last", [new PersonFlowJob { Job = leave!.Id, Days = 2 }]),
                "admin").Problem);
    }

    private Task ConnectSecond() => second.Tools.Connect(
        new SetupForm("contoso.com", "svc", "domain pass", Existing: true, null, null, null),
        "admin",
        CancellationToken.None);

    private static readonly Dictionary<string, string[]> Answers = new()
    {
        ["share"] = [@"\\FS01\Software"],
        ["ranges"] = ["10.20.1.0/24"],
        ["moveou"] = ["OU=Left,DC=contoso,DC=com"],
        ["choices"] = ["OU=Office,DC=contoso,DC=com"],
        ["scope"] = ["OU=Staff,DC=contoso,DC=com"],
        ["archive"] = [@"\\FS01\Archive$"],
    };

    [Fact]
    public async Task Everything_from_one_company_arrives_at_another_the_same_and_disabled()
    {
        var file = await Export(first, await Company(), "Small office");
        var admin = await second.SignedIn();
        await ConnectSecond();
        var id = await Open(admin, file);
        var view = await View(admin, id);
        Assert.Equal("Small office", view.Text("name"));
        Assert.All(
            new[]
            {
                "Clear the kiosk cache",
                "FortiClient",
                "Office PCs",
                "Kiosks",
                "Kiosk policy",
                "Workstation",
                "Clean the kiosks",
                "Fix one computer",
                "Scan the network",
                "New kiosk",
                "Close and archive",
                "Offboard and archive",
                "Help desk",
                "Critical",
            },
            name => Assert.Equal("new", State(view, name)));

        // every install starts with these, so they're here already
        Assert.Equal("same", State(view, "Workstations"));
        Assert.Equal(new[] { "archive", "choices", "moveou", "ranges", "scope", "share" }, Asked(view));

        view = await Import(admin, id, [.. Rows(view).Values.Where(r => r.Text("state") == "new").Select(r => r.Text("key"))], Answers);
        Assert.All(
            Rows(view).Values,
            r =>
                Assert.True(
                    r.Text("state") is "done" or "same",
                    $"{r.GetProperty("name")}: {r.GetProperty("state")} {r.GetProperty("what")}"));
        Assert.Contains("Add its computers", What(view, "Fix one computer"));

        var jobs = Of<Jobs>(second);
        Assert.All(jobs.All(), j => Assert.False(j.On));
        Assert.All(Of<Workflows>(second).All(), w => Assert.False(w.On));
        Assert.False(Of<PersonJobs>(second).Flows().Single(w => w.Name == "Offboard and archive").On);
        Assert.True(Jobs.Nowhere(jobs.All().Single(j => j.Name == "Fix one computer")));
        Assert.Equal("10.20.1.0/24", jobs.All().Single(j => j.Name == "Scan the network").Steps[0].Scan!.Targets[0].Cidr);

        var kiosk = Of<DeviceGroups>(second).All().Single(g => g.Name == "Kiosks");
        Assert.Equal([kiosk.Id], jobs.All().Single(j => j.Name == "Clean the kiosks").Groups!);
        Assert.Equal("Kiosk policy", Of<DevicePolicies>(second).Of(kiosk.Id)!.Name);

        var package = Of<DeviceApps>(second).All().Single(a => a.Name == "FortiClient");
        Assert.Equal(
            (@"\\FS01\Software\FortiClient\FortiClient.msi", @"\\FS01\Software\FortiClient\Company.mst"),
            (package.Path!, package.Files![0]));
        Assert.Equal("the installer", second.Installers.Files[package.Path!]);

        var role = Of<Roles>(second).Made().Single(r => r.Name == "Help desk");
        Assert.Equal(["OU=Staff,DC=contoso,DC=com"], role.Scope);
        Assert.Equal(2, role.Levels[kiosk.Id]);
        Assert.Empty(role.Members);

        var close = Of<PersonJobs>(second).Jobs().Single(j => j.Name == "Close and archive");
        Assert.Equal("OU=Left,DC=contoso,DC=com", close.Steps[1].Values["ou"]);
        Assert.False(close.Steps[2].Values.ContainsKey("to"));
        Assert.Equal("{Manager}", close.Steps[3].Values["to"]);
        Assert.Equal(["OU=Office,DC=contoso,DC=com"], close.Fields[0].Choices);
        Assert.Equal(@"\\FS01\Archive$", second.Tools.Settings["archive"]);
        Assert.Contains(Of<ActivityLog>(second).Recent(10), e => e.Action == "template.import" && e.Detail!.Contains("Help desk"));

        Assert.Contains("Add some before", await admin.PostAsJsonAsync(
            $"/api/jobs/{jobs.All().Single(j => j.Name == "Fix one computer").Id}/on", new { on = true }).Refused());

        // the same file again asks for nothing it was told before
        view = await View(admin, await Open(admin, file));
        Assert.All(Rows(view).Values, r => Assert.True(r.Text("state") == "same", $"{r.GetProperty("name")}: {r.GetProperty("what")}"));
        Assert.Equal(["archive"], Asked(view));
        Assert.Single(Directory.GetFiles(Path.Combine(Data, "second", "Imports")));
    }

    [Fact]
    public async Task A_later_file_changes_only_what_is_picked_and_keeps_what_the_company_filled_in()
    {
        var there = await Company();
        var file = await Export(first, there, "Small office");
        var admin = await second.SignedIn();
        var id = await Open(admin, file);
        await Import(admin, id, [.. Rows(await View(admin, id)).Values.Select(r => r.Text("key"))], Answers);
        var jobs = Of<Jobs>(second);
        var people = Of<PersonJobs>(second);

        // a job and a script change there, and here someone renames another job
        var close = Of<PersonJobs>(first).Jobs().Single(j => j.Name == "Close and archive");
        Assert.Null(
            Of<PersonJobs>(first).SaveJob(
                new PersonJobForm(close.Id, close.Name, null, close.Fields,
                [
                    close.Steps[0],
                    new PersonStep { Kind = "signout" },
                    .. close.Steps.Skip(1),
                ]),
                "admin").Problem);

        var script = Of<DeviceScripts>(first).All().Single(s => s.Name == "Clear the kiosk cache");
        Assert.Null(
            Of<DeviceScripts>(first).Save(
                new ScriptForm(script.Id, script.Name, null, script.Language, "Write-Output 'Cleaner'", 5),
                "admin").Problem);

        file = await Export(first, there, "Small office");
        id = await Open(admin, file);
        var view = await View(admin, id);
        Assert.Equal(("diff", "Sign out of every computer is new."), (State(view, "Close and archive"), What(view, "Close and archive")));
        Assert.Equal(
            ("diff", "The script text is different."),
            (State(view, "Clear the kiosk cache"), What(view, "Clear the kiosk cache")));
        Assert.Equal(2, Rows(view).Values.Count(r => r.Text("state") != "same"));

        var key = Uri.EscapeDataString(Keys(view, "Clear the kiosk cache")[0]);
        var item = await admin.GetJson($"/api/templates/import/{id}/item?key={key}");
        Assert.Contains("Cleaned", item.Text("hereText"));
        Assert.Contains("Cleaner", item.Text("fileText"));

        view = await Import(admin, id, Keys(view, "Close and archive"));
        Assert.Equal("done", State(view, "Close and archive"));
        Assert.Equal("diff", State(view, "Clear the kiosk cache"));

        var now = people.Jobs().Single(j => j.Name == "Close and archive");
        Assert.Equal(["disable", "signout", "move", "archive", "email"], now.Steps.Select(s => s.Kind));
        Assert.Equal("OU=Left,DC=contoso,DC=com", now.Steps[2].Values["ou"]);
        Assert.Equal(["OU=Office,DC=contoso,DC=com"], now.Fields[0].Choices);
        Assert.Contains("Cleaned", Of<DeviceScripts>(second).All().Single(s => s.Name == "Clear the kiosk cache").Text);
        Assert.Equal(3, jobs.All().Count);
    }

    [Fact]
    public async Task What_a_pick_needs_comes_along_and_what_has_no_answer_is_not_imported()
    {
        var file = await Export(first, await Company(), "Small office");
        var admin = await second.SignedIn();

        // one with the same name was made here, it's used and not doubled
        var mine = await admin.AddScript("clear the kiosk cache", "Write-Output 'Ours'");
        var id = await Open(admin, file);
        var view = await View(admin, id);
        Assert.Equal("diff", State(view, "Clear the kiosk cache"));

        view = await Import(admin, id, Keys(view, "Clean the kiosks", "Help desk", "Scan the network"));
        Assert.Equal(("failed", "It needs the share for its installer."), (State(view, "FortiClient"), What(view, "FortiClient")));
        Assert.Equal("It needs FortiClient, which was not imported.", What(view, "Office PCs"));
        Assert.Equal("failed", State(view, "Clean the kiosks"));
        Assert.Contains("every OU", What(view, "Help desk"));
        Assert.Contains("ranges", What(view, "Scan the network"));
        Assert.Equal("done", State(view, "Kiosks"));
        Assert.Empty(Of<Roles>(second).Made());

        view = await Import(admin, id, Keys(view, "Clean the kiosks"), Answers);
        Assert.Equal("done", State(view, "Clean the kiosks"));
        Assert.Equal(mine, Of<Jobs>(second).All().Single().Steps[0].Pick);
        Assert.Contains("Ours", Of<DeviceScripts>(second).Find(mine)!.Text);
    }

    [Fact]
    public async Task Installers_never_replace_another_file_and_can_be_copied_by_hand()
    {
        var there = await Company();
        var admin = await second.SignedIn();
        second.Installers.Files[@"\\FS01\Software\FortiClient\FortiClient.msi"] = "another file";
        var id = await Open(admin, await Export(first, there, "Small office"));
        var keys = Keys(await View(admin, id), "FortiClient");
        Assert.Contains("administrative share", await admin.PostAsJsonAsync($"/api/templates/import/{id}/run", new
        {
            picks = keys,
            answers = new { share = new[] { @"\\FS01\C$" } },
        }).Refused());
        Assert.Contains("as a path", await admin.PostAsJsonAsync($"/api/templates/import/{id}/run", new
        {
            picks = keys,
            answers = new { share = new[] { @"\\FS01\Software\..\Secret" } },
        }).Refused());

        await Import(admin, id, keys, Answers);
        Assert.Equal("another file", second.Installers.Files[@"\\FS01\Software\FortiClient\FortiClient.msi"]);
        Assert.Equal(
            @"\\FS01\Software\FortiClient (2)\FortiClient.msi",
            Of<DeviceApps>(second).All().Single(a => a.Name == "FortiClient").Path);

        Of<DeviceApps>(second).Delete(Of<DeviceApps>(second).All().Single(a => a.Name == "FortiClient").Id);
        id = await Open(admin, await Export(first, there, "Without", installers: false));
        var view = await Import(admin, id, keys, Answers);
        Assert.Equal(
            @"Copy FortiClient.msi and Company.mst to \\FS01\Software\FortiClient. The file has no installers in it.",
            What(view, "FortiClient"));
    }

    [Fact]
    public async Task A_file_that_was_not_exported_or_was_changed_is_refused()
    {
        var file = await Export(first, await Company(), "Small office");
        var admin = await second.SignedIn();
        const string NotOne = "This is not a file that Company templates exported.";
        Assert.Equal(NotOne, await Send(admin, "not a zip"u8.ToArray()).Refused());
        Assert.Equal(NotOne, await Send(admin, Changed(file, o => o["scripts"]![0]!["id"] = "builtin-whoami")).Refused());
        Assert.Equal(NotOne, await Send(admin, Changed(file, o => o["roles"]![0]!["id"] = "admin")).Refused());
        Assert.Equal(NotOne, await Send(admin, Changed(file, o => o["scripts"]![0]!["text"] = null)).Refused());
        Assert.Equal(NotOne, await Send(admin, Changed(file, o => o["installers"]![0]!["name"] = @"..\evil.msi")).Refused());
        Assert.Equal(NotOne, await Send(admin, Changed(file, o => o["installers"]![0]!["entry"] = "setup.json")).Refused());
        Assert.Equal(
            NotOne,
            await Send(admin, Changed(file, o => o["scripts"]!.AsArray().Add(o["scripts"]![0]!.DeepClone()))).Refused());
        Assert.Contains("newer version", await Send(admin, Changed(file, o => o["format"] = 2)).Refused());
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, "second", "Imports")));

        // from a newer version, neither the permission nor the setting exists here
        var id = await Open(admin, Changed(file, template =>
        {
            template["roles"]![0]!["permissions"]!.AsArray().Add("everything");
            template["policies"]!.AsArray().First(p => (string?) p!["name"] == "Kiosk policy")!["watch"] = "all";
        }));
        var view = await Import(admin, id, Keys(await View(admin, id), "Help desk", "Kiosk policy"), Answers);
        Assert.Contains("does not exist", What(view, "Help desk"));
        Assert.Contains("does not have", What(view, "Kiosk policy"));
        Assert.Empty(Of<Roles>(second).Made());
    }

    [Fact]
    public async Task Missing_values_in_a_file_somebody_changed_are_no_server_error()
    {
        var file = await Export(first, await Company(), "Small office");
        var admin = await second.SignedIn();
        foreach (var value in new[] { "package", "for", "name" })
        {
            var changed = Changed(file, setup => setup["installers"]![0]!.AsObject().Remove(value));
            Assert.Equal("This is not a file that Company templates exported.", await Send(admin, changed).Refused());
        }

        // a question nobody can place is just not asked
        var id = await Open(admin, Changed(file, setup =>
        {
            var questions = setup["asks"]!.AsArray();
            questions.First(question => (string?)question!["key"] == "ranges")!.AsObject().Remove("key");
            questions.First(question => (string?)question!["key"] == "moveou")!.AsObject().Remove("for");
            questions.First(question => (string?)question!["key"] == "scope")!["for"]![0]!.AsObject().Remove("of");
        }));
        Assert.Equal(new[] { "archive", "choices", "share" }, Asked(await View(admin, id)));
    }

    [Fact]
    public async Task A_setting_that_cannot_be_saved_is_named_and_the_others_are_still_set()
    {
        List<PersonStep> steps = [new() { Kind = "disable" }, new() { Kind = "move" }, new() { Kind = "archive" }];
        var admin = await first.SignedIn();
        var (job, wrong) = Of<PersonJobs>(first).SaveJob(new PersonJobForm(null, "Close and archive", null, [], steps), "admin");
        Assert.Null(wrong);

        var file = await Export(first, admin, "Small office", installers: false, $"pjob:{job!.Id}");

        admin = await second.SignedIn();
        await ConnectSecond();
        second.Tools.PlaceProblem = new DirectoryProblem("No domain controller answered.");
        var id = await Open(admin, file);
        var picks = Keys(await View(admin, id), "Close and archive");
        var view = await Import(admin, id, picks, new()
        {
            ["leavers"] = ["OU=Left,DC=contoso,DC=com"],
            ["archive"] = [@"\\FS01\Archive$"],
        });
        Assert.Equal("done", State(view, "Close and archive"));

        var problem = Assert.Single(view.Items("problems"));
        Assert.Equal("OU for offboarded users was not saved. No domain controller answered.", problem.GetString());
        Assert.Equal(@"\\FS01\Archive$", second.Tools.Settings["archive"]);
    }

    [Fact]
    public async Task Only_administrators_import_and_they_verify_their_identity()
    {
        var file = await Export(first, await Company(), "Small office");
        var admin = await second.SignedIn();
        var role = await admin.PostAsJsonAsync("/api/roles", new
        {
            name = "Template people",
            color = "#5FD4A0",
            permissions = new[] { "templates.manage" },
        }).Id();
        var sam = await admin.AddPerson("sam", role);
        var id = await Open(admin, file);
        Assert.False((await sam.GetJson("/api/templates")).Is("canImport"));
        Assert.Equal(HttpStatusCode.Forbidden, await Send(sam, file).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await sam.GetAsync($"/api/templates/import/{id}").Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await sam.PostAsJsonAsync($"/api/templates/import/{id}/run", new { picks = Array.Empty<string>() }).Status());

        var again = await second.SignedIn(confirmed: false);
        Assert.False(
            (await again.PostAsJsonAsync($"/api/templates/import/{id}/run", new { picks = Array.Empty<string>() })).IsSuccessStatusCode);
        Assert.Contains("at least one", await admin.PostAsJsonAsync($"/api/templates/import/{id}/run", new
        {
            picks = Array.Empty<string>(),
        }).Refused());

        await admin.PostAsync($"/api/templates/import/{id}/close", null).Ok();
        Assert.Equal(HttpStatusCode.NotFound, await admin.GetAsync($"/api/templates/import/{id}").Status());
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, "second", "Imports")));
    }
}
