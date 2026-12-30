using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Imaging's boot media, made with a stand-in for the Windows ADK, and the computers started from it that wait in the list.</summary>
public sealed class BootMediaTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-boot-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public BootMediaTests()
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

    private async Task<HttpClient> Admin()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();
        await TestApp.Confirm(admin, "correct horse");
        return admin;
    }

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

    /// <summary>What the page reads, once nothing is being made.</summary>
    private static async Task<JsonElement> Settled(HttpClient admin)
    {
        for (var i = 0; i < 500; i++)
        {
            var state = await admin.GetFromJsonAsync<JsonElement>("/api/imaging/boot");
            if (state.GetProperty("step").ValueKind == JsonValueKind.Null)
            {
                return state;
            }
            await Task.Delay(20);
        }
        throw new TimeoutException("The boot media was never finished.");
    }

    private static async Task<JsonElement> Made(HttpClient admin)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync("/api/imaging/boot/make", null)).StatusCode);
        return await Settled(admin);
    }

    private static Task<HttpResponseMessage> Hello(HttpClient pc, string serial, string via = "usb") =>
        pc.PostAsJsonAsync("/api/imaging/start/hello", new { serial, maker = "Dell Inc.", model = "OptiPlex 7010", mac = "00:11:22:33:44:55", memory = 17179869184, via });

    [Fact]
    public async Task The_ADK_is_installed_only_when_Microsoft_signed_it()
    {
        var admin = await Admin();
        app.Boot.Installed = false;
        Assert.Contains("Install the Windows ADK", await Error(await admin.PostAsync("/api/imaging/boot/make", null)));

        app.Boot.Signed = false;
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync("/api/imaging/boot/adk", null)).StatusCode);
        var refused = await Settled(admin);
        Assert.Contains("not signed by Microsoft", refused.GetProperty("problem").GetString());
        Assert.Empty(app.Boot.Ran);

        app.Boot.Signed = true;
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync("/api/imaging/boot/adk", null)).StatusCode);
        var state = await Settled(admin);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("problem").ValueKind);
        Assert.True(state.GetProperty("adk").GetBoolean());
        Assert.Equal(["adksetup.exe", "adkwinpesetup.exe"], app.Boot.Ran);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/api/imaging/boot/adk", null)).StatusCode);
    }

    [Fact]
    public async Task Boot_media_is_made_downloaded_and_made_again_when_the_certificate_changes()
    {
        var admin = await Admin();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/imaging/boot/iso")).StatusCode);

        var state = await Made(admin);
        Assert.True(state.GetProperty("ready").GetBoolean(), state.ToString());
        Assert.Equal("the iso", await admin.GetStringAsync("/api/imaging/boot/iso"));
        Assert.Equal("the 2023 iso", await admin.GetStringAsync("/api/imaging/boot/iso2023"));
        Assert.Equal("the wim", await admin.GetStringAsync("/api/imaging/boot/wim"));
        Assert.All(app.Boot.Folders, f => Assert.False(Directory.Exists(f)));

        // What goes into the image: this server's key and addresses, and nothing secret.
        var server = JsonDocument.Parse(app.Boot.ServerJson).RootElement;
        Assert.Equal(["name", "key", "servers"], server.EnumerateObject().Select(p => p.Name));
        Assert.Equal(app.Boot.Fingerprint, server.GetProperty("key").GetString());
        Assert.All(server.GetProperty("servers").EnumerateArray(), s => Assert.StartsWith("https://", s.GetString()));
        Assert.Contains("copype.cmd amd64", app.Boot.Script);
        Assert.Contains("/bootex", app.Boot.Script);
        Assert.DoesNotContain("{", app.Boot.Script);

        app.Boot.Fingerprint = "another key";
        Assert.False((await admin.GetFromJsonAsync<JsonElement>("/api/imaging/boot")).GetProperty("ready").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/imaging/boot/iso")).StatusCode);
        Assert.True((await Made(admin)).GetProperty("ready").GetBoolean());
    }

    [Fact]
    public async Task What_stops_it_is_said()
    {
        var admin = await Admin();
        app.Boot.Fail = true;
        var state = await Made(admin);
        Assert.False(state.GetProperty("ready").GetBoolean());
        Assert.Equal("Opening the boot image failed: Error: 5", state.GetProperty("problem").GetString());
        Assert.All(app.Boot.Folders, f => Assert.False(Directory.Exists(f)));

        app.Boot.Fingerprint = null;
        Assert.Contains("HTTPS", await Error(await admin.PostAsync("/api/imaging/boot/make", null)));
        app.Boot.Supported = false;
        Assert.Contains("Windows server", await Error(await admin.PostAsync("/api/imaging/boot/make", null)));
    }

    [Fact]
    public async Task A_computer_started_from_it_waits_without_signing_in_and_only_its_own_secret_answers_for_it()
    {
        var admin = await Admin();
        var pc = app.CreateClient();
        var hello = await Json(await Hello(pc, "ABC1234"));
        var (id, secret) = (hello.GetProperty("id").GetString()!, hello.GetProperty("secret").GetString()!);

        var listed = await admin.GetStringAsync("/api/imaging/new");
        Assert.Contains("ABC1234", listed);
        Assert.DoesNotContain(secret, listed);
        Assert.Equal("waiting", (await Json(await pc.PostAsJsonAsync("/api/imaging/start/still", new { id, secret }))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await pc.PostAsJsonAsync("/api/imaging/start/still", new { id, secret = "guess" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.GetAsync("/api/imaging/new")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.GetAsync("/api/imaging/boot")).StatusCode);

        // Started again: one row, and the old secret is done.
        await Hello(pc, "ABC1234");
        Assert.Single((await admin.GetFromJsonAsync<JsonElement>("/api/imaging/new")).GetProperty("waiting").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await pc.PostAsJsonAsync("/api/imaging/start/still", new { id, secret })).StatusCode);

        app.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False((await admin.GetFromJsonAsync<JsonElement>("/api/imaging/new")).GetProperty("waiting")[0].GetProperty("here").GetBoolean());
        app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Empty(app.Services.GetRequiredService<NewComputers>().All());
    }

    [Fact]
    public async Task One_that_was_removed_is_told_so()
    {
        var admin = await Admin();
        var pc = app.CreateClient();
        var hello = await Json(await Hello(pc, "ABC1234"));
        var (id, secret) = (hello.GetProperty("id").GetString()!, hello.GetProperty("secret").GetString()!);

        (await admin.PostAsync($"/api/imaging/new/{id}/remove", null)).EnsureSuccessStatusCode();
        Assert.Equal("removed", (await Json(await pc.PostAsJsonAsync("/api/imaging/start/still", new { id, secret }))).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/imaging/new/{id}/remove", null)).StatusCode);
    }

    [Fact]
    public async Task One_address_can_say_hello_only_so_often_and_the_list_is_only_so_long()
    {
        var pc = app.CreateClient();
        for (var i = 0; i < 60; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await Hello(pc, $"PC{i}")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Hello(pc, "ONE-MORE")).StatusCode);

        var list = new NewComputers(app.Clock);
        for (var i = 0; i < NewComputers.Most; i++)
        {
            Assert.NotNull(list.Hello(new HelloForm($"PC{i}", null, null, null, null, null), null));
        }
        Assert.Null(list.Hello(new HelloForm("ONE-MORE", null, null, null, null, null), null));
        Assert.NotNull(list.Hello(new HelloForm("PC1", null, null, null, null, null), null));
    }

    [Fact]
    public async Task What_a_new_computer_says_about_itself_is_cleaned_up()
    {
        var pc = app.CreateClient();
        var disks = new object?[] { null, new { number = 0, name = "Samsung\u0007 SSD", size = 512 }, new { number = -1, name = "Bad", size = 512 }, new { number = 1, name = "Empty", size = 0 } };
        var hello = await pc.PostAsJsonAsync("/api/imaging/start/hello", new { serial = " ABC\n123 ", maker = new string('x', 90), memory = -5, via = "pigeon", disks });
        Assert.Equal(HttpStatusCode.OK, hello.StatusCode);

        var computer = Assert.Single(app.Services.GetRequiredService<NewComputers>().All());
        Assert.Equal(("ABC123", 64), (computer.Serial, computer.Maker!.Length));
        Assert.Null(computer.Memory);
        Assert.Null(computer.Via);
        Assert.Equal([new HelloDisk(0, "Samsung SSD", 512)], computer.Disks!);
    }

    [Fact]
    public async Task Someone_who_only_views_jobs_sees_it_and_changes_nothing()
    {
        var admin = await Admin();
        await Made(admin);
        var viewer = await With(admin, "vera", Permissions.JobsView);
        var hello = await Json(await Hello(app.CreateClient(), "ABC1234"));

        Assert.False((await viewer.GetFromJsonAsync<JsonElement>("/api/imaging/boot")).GetProperty("canManage").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/imaging/new")).StatusCode);
        foreach (var path in new[] { "/api/imaging/boot/adk", "/api/imaging/boot/make", $"/api/imaging/new/{hello.GetProperty("id").GetString()}/remove" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(path, null)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/imaging/boot/iso")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/imaging/boot/usb", new { client = "x", drive = "E:", size = 1 })).StatusCode);
    }

    [Fact]
    public async Task A_USB_drive_is_made_by_a_job_that_checks_the_drive_and_downloads_with_a_ticket()
    {
        var admin = await Admin();
        await Made(admin);
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "FRONT-01", os = "Windows 11 Pro", version = "1.1.561" }));
        var id = j.GetProperty("id").GetString()!;
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{j.GetProperty("secret").GetString()}");
        Task<HttpResponseMessage> Usb(string drive) => admin.PostAsJsonAsync("/api/imaging/boot/usb", new { client = id, drive, size = 32000000000 });

        Assert.Equal(HttpStatusCode.Conflict, (await Usb("E:")).StatusCode); // not connected
        _ = client.PostAsync("/api/clients/next", null);
        while (!app.Services.GetRequiredService<ClientCommands>().Listening(id))
        {
            await Task.Delay(10);
        }
        foreach (var bad in new[] { "C:", "E", "E:'; exit", "" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Usb(bad)).StatusCode);
        }
        var made = await Usb("e:");
        Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync());

        var job = Assert.Single((await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray());
        var text = job.GetProperty("steps")[0].GetProperty("text").GetString()!;
        Assert.Contains("$disk.BusType -ne 'USB'", text);
        Assert.Contains("-ne 32000000000", text);
        Assert.Contains("$both = $true", text);
        Assert.Equal("", await ParseErrors(text));

        var path = text[text.IndexOf("/api/imaging/start/media/", StringComparison.Ordinal)..].Split('"')[0];
        Assert.Equal("the iso", await app.CreateClient().GetStringAsync(path));
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync("/api/imaging/start/media/guess")).StatusCode);
        app.Clock.Advance(TimeSpan.FromHours(3));
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync(path)).StatusCode);
    }

    // What Windows PowerShell says is wrong with a script, without running it.
    private async Task<string> ParseErrors(string script)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "";
        }
        var file = Path.Combine(data, "usb.ps1");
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

/// <summary>Stands in for the Windows ADK: nothing is downloaded or run, and the ISO and boot image are a few letters.</summary>
public sealed class FakeBootTools(string data) : IBootTools
{
    public bool Supported { get; set; } = true;

    public bool Installed { get; set; } = true;

    public bool Signed { get; set; } = true;

    public bool Fail { get; set; }

    public string? Fingerprint { get; set; } = "the key";

    public List<string> Ran { get; } = [];

    public List<string> Folders { get; } = [];

    public string Script { get; private set; } = "";

    public string ServerJson { get; private set; } = "";

    public string? Adk() => Installed ? Path.Combine(data, "adk") : null;

    public string? Key() => Fingerprint;

    public string? Tool()
    {
        var tool = Directory.CreateDirectory(Path.Combine(data, "imaging-tool")).FullName;
        var exe = Path.Combine(tool, "RabbidLab-Imaging.exe");
        if (!File.Exists(exe))
        {
            File.WriteAllText(exe, "the tool");
        }
        return tool;
    }

    public Task Download(string url, string to, CancellationToken stop) => File.WriteAllTextAsync(to, url, stop);

    public Task<bool> FromMicrosoft(string file, CancellationToken stop) => Task.FromResult(Signed);

    public Task<int> Run(string program, string arguments, Action<string> line, TimeSpan limit, CancellationToken stop)
    {
        if (!arguments.Contains("make.cmd", StringComparison.Ordinal))
        {
            Ran.Add(Path.GetFileName(program));
            Installed = Ran.Contains("adkwinpesetup.exe");
            return Task.FromResult(0);
        }
        var work = Folders[^1];
        Script = File.ReadAllText(Path.Combine(work, "make.cmd"));
        ServerJson = File.ReadAllText(Path.Combine(work, "tool", "server.json"));
        line("##Opening the boot image");
        if (Fail)
        {
            line("Error: 5");
            line("[===   40.0%   ]");
            return Task.FromResult(12);
        }
        File.WriteAllText(Path.Combine(work, "imaging.iso"), "the iso");
        File.WriteAllText(Path.Combine(work, "imaging-2023.iso"), "the 2023 iso");
        File.WriteAllText(Path.Combine(work, "boot.wim"), "the wim");
        return Task.FromResult(0);
    }

    public string WorkFolder()
    {
        var folder = Directory.CreateDirectory(Path.Combine(data, "work-" + Guid.NewGuid().ToString("N"))).FullName;
        Folders.Add(folder);
        return folder;
    }
}
