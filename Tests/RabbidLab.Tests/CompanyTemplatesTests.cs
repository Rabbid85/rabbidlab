using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class CompanyTemplatesTests : AppTests
{
    public CompanyTemplatesTests() => App.AddInstallers();

    // a job for somebody who leaves, with an OU of this company in it
    private string LeaveJob()
    {
        var (job, problem) = App.Services.GetRequiredService<PersonJobs>().SaveJob(
            new PersonJobForm(null, "Close the account", null, [],
            [
                new PersonStep { Kind = "disable" },
                new PersonStep { Kind = "move", Values = new() { ["ou"] = "OU=Former,DC=contoso,DC=com" } },
            ]),
            "admin");
        Assert.Null(problem);
        return job!.Id;
    }

    private async Task<(string File, Dictionary<string, string> Entries, string Link)> Export(
        HttpClient admin,
        string id,
        bool installers = true,
        string? file = null)
    {
        var got = await admin.PostAsJsonAsync($"/api/templates/{id}/export", new { file, installers }).Json();
        var link = got.Text("link");
        var response = await admin.GetAsync(link);
        response.EnsureSuccessStatusCode();
        using var zip = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        Dictionary<string, string> entries = [];
        foreach (var entry in zip.Entries)
        {
            using var read = new StreamReader(entry.Open());
            entries[entry.FullName] = await read.ReadToEndAsync();
        }

        return (got.Text("file"), entries, link);
    }

    [Fact]
    public async Task What_a_job_needs_goes_along_and_nothing_of_this_company_gets_in_the_file()
    {
        var admin = await App.Admin();
        var (pc, _) = await App.Join("CONTOSO-PC7");
        var script = await admin.AddScript("Clear temp files");
        await admin.AddScript("Left at home");
        var package = await admin.AddPackage();
        var group = await admin.AddSoftwareGroup(package);
        var job = await admin.PostAsJsonAsync("/api/jobs", new
        {
            name = "Set up a workstation",
            steps = new object[] { new { kind = "script", pick = script }, new { kind = "swgroup", pick = group } },
            clients = new[] { pc },
            when = "hand",
        }).Id();
        var role = await admin.PostAsJsonAsync("/api/roles", new
        {
            name = "Help desk",
            color = "#5FD4A0",
            permissions = new[] { "seats.view" },
        }).Id();
        await admin.AddPerson("contoso-pat", role);

        var id = await admin.PostAsJsonAsync("/api/templates", new
        {
            name = "Small office",
            about = "Up to 25 people",
            picks = new[] { $"job:{job}", $"pjob:{LeaveJob()}", $"role:{role}", "job:no-such-job" },
        }).Id();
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

        // nothing here changed, and the link is used up
        Assert.Equal([pc], App.Services.GetRequiredService<Jobs>().Find(job)!.Clients!);
        Assert.Equal(TestTemplates.Msi, App.Services.GetRequiredService<DeviceApps>().Find(package)!.Path);
        Assert.Equal(HttpStatusCode.NotFound, await admin.GetAsync(link).Status());
        Assert.Contains(
            App.Services.GetRequiredService<ActivityLog>().Recent(10),
            e => e.Action == "template.export" && e.Detail!.Contains("with installers"));
    }

    [Fact]
    public async Task Installers_can_be_left_out_and_one_that_cannot_be_read_is_named()
    {
        var admin = await App.SignedIn();
        var package = await admin.AddPackage();
        var id = await admin.PostAsJsonAsync("/api/templates", new { name = "Retail", picks = new[] { $"app:{package}" } }).Id();
        var one = Assert.Single((await admin.GetJson($"/api/templates/{id}/installers")).EnumerateArray());
        Assert.Equal("the installerthe transform".Length, one.GetProperty("size").GetInt64());
        Assert.Equal(JsonValueKind.Null, one.GetProperty("problem").ValueKind);

        App.Installers.Files.Remove(TestTemplates.Mst);
        one = Assert.Single((await admin.GetJson($"/api/templates/{id}/installers")).EnumerateArray());
        Assert.Contains(TestTemplates.Mst, one.Text("problem"));

        var (file, entries, _) = await Export(admin, id, installers: false, file: "Retail: 2026/12.rabbidlab");
        Assert.Equal("Retail 202612.rabbidlab", file);
        Assert.Equal(["setup.json"], entries.Keys);
        Assert.All(
            JsonSerializer.Deserialize<TemplateContents>(entries["setup.json"], TemplateFiles.Json)!.Installers,
            i => Assert.Null(i.Entry));
        Assert.Contains("administrative share", App.Installers.Look(@"\\server\C$\ProgramData\secrets.json").Problem);
        Assert.Contains("administrative share", App.Installers.Look(@"\\server\admin$\x.msi").Problem);
    }

    [Fact]
    public async Task Templates_are_made_changed_duplicated_and_deleted()
    {
        var admin = await App.SignedIn();
        var script = $"script:{await admin.AddScript("Clear temp files")}";
        Assert.Equal("Name is required.", await admin.PostAsJsonAsync("/api/templates", new
        {
            name = " ",
            picks = new[] { script },
        }).Refused());
        Assert.Contains("at least one", await admin.PostAsJsonAsync("/api/templates", new
        {
            name = "Empty",
            picks = new[] { "script:gone" },
        }).Refused());

        var id = await admin.PostAsJsonAsync("/api/templates", new { name = "Small office", picks = new[] { script } }).Id();
        Assert.Contains("already exists", await admin.PostAsJsonAsync("/api/templates", new
        {
            name = "small OFFICE",
            picks = new[] { script },
        }).Refused());

        Assert.Equal(id, await admin.PostAsJsonAsync("/api/templates", new
        {
            id,
            name = "Medical office",
            about = "Front desk",
            picks = new[] { script },
        }).Id());

        var copy = await admin.PostAsync($"/api/templates/{id}/copy", null).Json();
        Assert.Equal("Medical office copy", copy.Text("name"));

        await admin.PostAsync($"/api/templates/{id}/delete", null).Ok();
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync($"/api/templates/{id}/delete", null).Status());

        var left = Assert.Single((await admin.GetJson("/api/templates")).Items("templates"));
        Assert.Equal([script], left.Texts("picks"));
        Assert.Equal("admin", left.Text("by"));
    }

    [Fact]
    public async Task Only_people_who_manage_templates_see_them_and_an_export_asks_who_you_are()
    {
        var admin = await App.SignedIn();
        var id = await admin.PostAsJsonAsync("/api/templates", new
        {
            name = "Small office",
            picks = new[] { $"script:{await admin.AddScript("Clear temp files")}" },
        }).Id();
        var role = await admin.PostAsJsonAsync("/api/roles", new
        {
            name = "Script people",
            color = "#5FD4A0",
            permissions = new[] { "seats.scripts.edit" },
        }).Id();
        var sam = await admin.AddPerson("sam", role);

        Assert.Equal(HttpStatusCode.Forbidden, await sam.GetAsync("/api/templates").Status());
        Assert.Equal(HttpStatusCode.Forbidden, await sam.PostAsJsonAsync($"/api/templates/{id}/export", new { }).Status());
        Assert.Equal(HttpStatusCode.Forbidden, await sam.PostAsync($"/api/templates/{id}/delete", null).Status());

        var link = (await admin.PostAsJsonAsync($"/api/templates/{id}/export", new { }).Json()).Text("link");
        Assert.Equal(HttpStatusCode.Forbidden, await sam.GetAsync(link).Status());

        var again = await App.SignedIn(confirmed: false);
        Assert.False((await again.PostAsJsonAsync($"/api/templates/{id}/export", new { })).IsSuccessStatusCode);
    }
}
