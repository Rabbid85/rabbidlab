using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>A pretend file share with the installers of packages, so no test reads a real one.</summary>
public sealed class FakeInstallerShare : InstallerShare
{
    public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public override Stream Open(string path) => Files.TryGetValue(path, out var text) ? new MemoryStream(Encoding.UTF8.GetBytes(text)) : throw new FileNotFoundException("There is no such file.", path);

    public override bool Has(string path) => Files.ContainsKey(path);

    public override async Task Put(string path, Func<Stream, Task> write)
    {
        using var to = new MemoryStream();
        await write(to);
        Files.Add(path, Encoding.UTF8.GetString(to.ToArray()));
    }
}

/// <summary>Settings, Company templates: what is in one, what goes along with it, and what never gets in the file.</summary>
public sealed class CompanyTemplatesTests : IDisposable
{
    private const string Msi = @"\\contoso-fs01\software\Forti\FortiClient.msi";
    private const string Mst = @"\\contoso-fs01\software\Forti\Company.mst";
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-templates-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public CompanyTemplatesTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
        (app.Installers.Files[Msi], app.Installers.Files[Mst]) = ("the installer", "the transform");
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

    private static async Task<JsonElement> Ok(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string> Id(Task<HttpResponseMessage> saving) => (await Ok(await saving)).GetProperty("id").GetString()!;

    private static async Task<string> Refused(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
    }

    private static Task<string> Script(HttpClient admin, string name) => Id(admin.PostAsJsonAsync("/api/devices/scripts", new { name, language = "powershell", text = "Write-Output 'Cleaned'", minutes = 5 }));

    private static Task<string> Package(HttpClient admin) => Id(admin.PostAsJsonAsync("/api/devices/apps", new
    {
        name = "FortiClient", type = "msi", path = Msi, version = "7.4", switches = "/qn", files = new[] { Mst }, detect = new { type = "product", value = "{0DC51760-4FB7-41F3-8967-D3DEC9D320EB}" },
    }));

    private static List<string> Texts(JsonElement list) => [.. list.EnumerateArray().Select(x => x.GetString()!)];

    private async Task<(string File, Dictionary<string, string> Entries, string Link)> Export(HttpClient admin, string id, bool installers = true, string? file = null)
    {
        var got = await Ok(await admin.PostAsJsonAsync($"/api/templates/{id}/export", new { file, installers }));
        var link = got.GetProperty("link").GetString()!;
        var r = await admin.GetAsync(link);
        r.EnsureSuccessStatusCode();
        using var zip = new ZipArchive(new MemoryStream(await r.Content.ReadAsByteArrayAsync()));
        Dictionary<string, string> entries = [];
        foreach (var e in zip.Entries)
        {
            using var read = new StreamReader(e.Open());
            entries[e.FullName] = await read.ReadToEndAsync();
        }
        return (got.GetProperty("file").GetString()!, entries, link);
    }

    [Fact]
    public async Task What_a_job_needs_goes_along_and_nothing_of_this_company_gets_in_the_file()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        var pc = (await Ok(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "CONTOSO-PC7", os = "Windows 11 Pro", version = "1.1.579" }))).GetProperty("id").GetString()!;
        var script = await Script(admin, "Clear temp files");
        await Script(admin, "Left at home");
        var package = await Package(admin);
        var group = await Id(admin.PostAsJsonAsync("/api/devices/swgroups", new { name = "Office PCs", apps = new[] { package, "builtin-7zip" } }));
        var job = await Id(admin.PostAsJsonAsync("/api/jobs", new { name = "Set up a workstation", steps = new object[] { new { kind = "script", pick = script }, new { kind = "swgroup", pick = group } }, clients = new[] { pc }, when = "hand" }));
        var people = app.Services.GetRequiredService<PersonJobs>();
        var (leave, problem) = people.SaveJob(new PersonJobForm(null, "Close the account", null, [], [new PersonStep { Kind = "disable" }, new PersonStep { Kind = "move", Values = new() { ["ou"] = "OU=Former,DC=contoso,DC=com" } }]), "admin");
        Assert.Null(problem);
        var role = await Id(admin.PostAsJsonAsync("/api/roles", new { name = "Help desk", color = "#5FD4A0", permissions = new[] { "seats.view" } }));
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "contoso-pat", password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();

        var id = await Id(admin.PostAsJsonAsync("/api/templates", new { name = "Small office", about = "Up to 25 people", picks = new[] { $"job:{job}", $"pjob:{leave!.Id}", $"role:{role}", "job:no-such-job" } }));
        var (file, entries, link) = await Export(admin, id);

        Assert.Equal("Small office.rabbidlab", file);
        Assert.Equal(["installers", "setup.json"], entries.Keys.Select(k => k.Split('/')[0]).Distinct().Order());
        Assert.Equal("the installer", entries[$"installers/{package}/path/FortiClient.msi"]);
        Assert.Equal("the transform", entries[$"installers/{package}/files/Company.mst"]);
        var setup = entries["setup.json"];
        var contents = JsonSerializer.Deserialize<TemplateContents>(setup, TemplateFiles.Json)!;
        Assert.Equal("Clear temp files", Assert.Single(contents.Scripts).Name);
        Assert.Equal("Write-Output 'Cleaned'", contents.Scripts[0].Text.TrimEnd());
        Assert.Equal("FortiClient", Assert.Single(contents.Packages).Name);
        Assert.Equal([package, "builtin-7zip"], Assert.Single(contents.SoftwareGroups).Apps);
        Assert.Equal(2, Assert.Single(contents.Jobs).Steps.Count);
        Assert.Equal(["seats.view"], Assert.Single(contents.Roles).Permissions);
        Assert.Equal(["moveou", "computers", "share"], contents.Asks.Select(a => a.Key));
        foreach (var ours in new[] { "contoso", pc, "\"by\"", "\"admin\"" })
        {
            Assert.DoesNotContain(ours, setup, StringComparison.OrdinalIgnoreCase);
        }

        // What is saved here is as it was, and the link works once.
        Assert.Equal([pc], app.Services.GetRequiredService<Jobs>().Find(job)!.Clients!);
        Assert.Equal(Msi, app.Services.GetRequiredService<DeviceApps>().Find(package)!.Path);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(link)).StatusCode);
        Assert.Contains(app.Services.GetRequiredService<ActivityLog>().Recent(10), e => e.Action == "template.export" && e.Detail!.Contains("with installers"));
    }

    [Fact]
    public async Task Installers_can_be_left_out_and_one_that_cannot_be_read_is_named()
    {
        var admin = await app.SignedIn();
        var package = await Package(admin);
        var id = await Id(admin.PostAsJsonAsync("/api/templates", new { name = "Retail", picks = new[] { $"app:{package}" } }));
        var one = Assert.Single((await admin.GetFromJsonAsync<JsonElement>($"/api/templates/{id}/installers")).EnumerateArray());
        Assert.Equal("the installerthe transform".Length, one.GetProperty("size").GetInt64());
        Assert.Equal(JsonValueKind.Null, one.GetProperty("problem").ValueKind);

        app.Installers.Files.Remove(Mst);
        one = Assert.Single((await admin.GetFromJsonAsync<JsonElement>($"/api/templates/{id}/installers")).EnumerateArray());
        Assert.Contains(Mst, one.GetProperty("problem").GetString());

        var (file, entries, _) = await Export(admin, id, installers: false, file: "Retail: 2026/12.rabbidlab");
        Assert.Equal("Retail 202612.rabbidlab", file);
        Assert.Equal(["setup.json"], entries.Keys);
        Assert.All(JsonSerializer.Deserialize<TemplateContents>(entries["setup.json"], TemplateFiles.Json)!.Installers, i => Assert.Null(i.Entry));
        Assert.Contains("administrative share", app.Installers.Look(@"\\server\C$\ProgramData\secrets.json").Problem);
        Assert.Contains("administrative share", app.Installers.Look(@"\\server\admin$\x.msi").Problem);
    }

    [Fact]
    public async Task Templates_are_made_changed_duplicated_and_deleted()
    {
        var admin = await app.SignedIn();
        var script = $"script:{await Script(admin, "Clear temp files")}";
        Assert.Equal("Name is required.", await Refused(await admin.PostAsJsonAsync("/api/templates", new { name = " ", picks = new[] { script } })));
        Assert.Contains("at least one", await Refused(await admin.PostAsJsonAsync("/api/templates", new { name = "Empty", picks = new[] { "script:gone" } })));
        var id = await Id(admin.PostAsJsonAsync("/api/templates", new { name = "Small office", picks = new[] { script } }));
        Assert.Contains("already exists", await Refused(await admin.PostAsJsonAsync("/api/templates", new { name = "small OFFICE", picks = new[] { script } })));

        Assert.Equal(id, await Id(admin.PostAsJsonAsync("/api/templates", new { id, name = "Medical office", about = "Front desk", picks = new[] { script } })));
        var copy = await Ok(await admin.PostAsync($"/api/templates/{id}/copy", null));
        Assert.Equal("Medical office copy", copy.GetProperty("name").GetString());
        (await admin.PostAsync($"/api/templates/{id}/delete", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/templates/{id}/delete", null)).StatusCode);

        var left = Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/templates")).GetProperty("templates").EnumerateArray());
        Assert.Equal([script], Texts(left.GetProperty("picks")));
        Assert.Equal("admin", left.GetProperty("by").GetString());
    }

    [Fact]
    public async Task Only_people_who_manage_templates_see_them_and_an_export_asks_who_you_are()
    {
        var admin = await app.SignedIn();
        var id = await Id(admin.PostAsJsonAsync("/api/templates", new { name = "Small office", picks = new[] { $"script:{await Script(admin, "Clear temp files")}" } }));
        var role = await Id(admin.PostAsJsonAsync("/api/roles", new { name = "Script people", color = "#5FD4A0", permissions = new[] { "seats.scripts.edit" } }));
        (await admin.PostAsJsonAsync("/api/accounts", new { username = "sam", password = "user password", roles = new[] { role } })).EnsureSuccessStatusCode();
        var sam = app.Page();
        (await sam.PostAsJsonAsync("/api/signin", new { username = "sam", password = "user password" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await sam.GetAsync("/api/templates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sam.PostAsJsonAsync($"/api/templates/{id}/export", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sam.PostAsync($"/api/templates/{id}/delete", null)).StatusCode);
        var link = (await Ok(await admin.PostAsJsonAsync($"/api/templates/{id}/export", new { }))).GetProperty("link").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await sam.GetAsync(link)).StatusCode);

        var again = await app.SignedIn(confirmed: false);
        Assert.False((await again.PostAsJsonAsync($"/api/templates/{id}/export", new { })).IsSuccessStatusCode);
    }
}
