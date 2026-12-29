using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using RabbidLab.Shared;

namespace RabbidLab.Tests;

/// <summary>files, registry, drives and the screenshot, with a pretend client on the other end</summary>
public sealed class ToolsFilesTests : IDisposable
{
    private const string Version = "1.1.466";
    private const int Megabyte = 1024 * 1024;
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-toolfiles-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public ToolsFilesTests()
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
            // still in use, temp cleanup gets it
        }
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    private static string? Text(JsonElement json, string name) => json.GetProperty(name).GetString();

    private ActivityEntry Logged(string action) =>
        app.Services.GetRequiredService<ActivityLog>().Recent(100).Single(e => e.Action == action);

    private async Task<(HttpClient Admin, string Id, HttpClient Client)> Computer()
    {
        var admin = await app.SignedIn();
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = false })).EnsureSuccessStatusCode();

        var computer = new { computer = "SHOP-PC", os = "Windows 11 Pro", version = Version };
        var joined = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", computer));
        var id = Text(joined, "id")!;

        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{Text(joined, "secret")}");
        return (admin, id, client);
    }

    // takes this many orders and hands back what they were
    private async Task<Task<List<JsonElement>>> Answering(string id, HttpClient client, int orders, Func<JsonElement, AccountAnswer> answer)
    {
        var next = client.PostAsync("/api/clients/next", null);
        var commands = app.Services.GetRequiredService<ClientCommands>();
        while (!commands.Listening(id) && !next.IsCompleted)
        {
            await Task.Delay(10);
        }

        return Serve();

        async Task<List<JsonElement>> Serve()
        {
            var taken = new List<JsonElement>();
            while (true)
            {
                var order = await Json(await next);
                taken.Add(order);
                if (taken.Count < orders)
                {
                    next = client.PostAsync("/api/clients/next", null);
                }

                var said = answer(order);
                said.Id = Text(order, "id");
                (await client.PostAsJsonAsync("/api/clients/done", said, JsonSerializerOptions.Web)).EnsureSuccessStatusCode();
                if (taken.Count == orders)
                {
                    return taken;
                }
            }
        }
    }

    [Fact]
    public async Task A_folder_and_the_drives_are_listed()
    {
        var (admin, id, client) = await Computer();

        var served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true, Rows = [["C:\\", "drive", "1000", "400", "Windows", ""]] });
        var drive = (await Json(await admin.GetAsync($"/api/clients/{id}/tools/files"))).GetProperty("drives")[0];
        await served;
        Assert.Equal(400, drive.GetProperty("free").GetInt64());

        served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true, Detail = @"C:\Temp", Rows = [["a.txt", "file", "12", "2026-12-01", "1", "0"]] });
        var folder = await Json(await admin.GetAsync($@"/api/clients/{id}/tools/files?path=c:\temp"));
        await served;
        var item = folder.GetProperty("items")[0];
        Assert.Equal(@"C:\Temp", Text(folder, "path"));
        Assert.Equal("a.txt", Text(item, "name"));
        Assert.Equal(12, item.GetProperty("size").GetInt64());
        Assert.True(item.GetProperty("hidden").GetBoolean());
        Assert.False(item.GetProperty("dir").GetBoolean());
    }

    [Fact]
    public async Task A_download_arrives_whole_and_is_logged_with_its_hash()
    {
        var (admin, id, client) = await Computer();
        var file = RandomNumberGenerator.GetBytes(Megabyte + 10);

        var served = await Answering(id, client, 2, order =>
        {
            var from = int.Parse(Text(order, "query")!);
            var piece = file.AsSpan(from, Math.Min(Megabyte, file.Length - from));
            return new AccountAnswer { Ok = true, Total = file.Length, Detail = Convert.ToBase64String(piece) };
        });
        var got = await admin.GetByteArrayAsync($@"/api/clients/{id}/tools/files/download?path=C:\Temp\a.bin");
        await served;

        Assert.Equal(file, got);
        Assert.Equal("Downloaded a.bin from SHOP-PC", Logged("tools.file.download").Title);
        Assert.Contains(Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant(), Logged("tools.file.download").Detail);
    }

    [Fact]
    public async Task A_download_that_runs_dry_is_logged_as_failed()
    {
        var (admin, id, client) = await Computer();

        var served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true, Total = 100, Detail = "" });
        await Assert.ThrowsAnyAsync<Exception>(() => admin.GetByteArrayAsync($@"/api/clients/{id}/tools/files/download?path=C:\Temp\a.bin"));
        await served;

        Assert.Equal("failed", Logged("tools.file.download").Result);
    }

    [Fact]
    public async Task A_slow_upload_outlasts_the_ten_minutes_of_confirm_its_you()
    {
        var (admin, id, client) = await Computer();
        var file = RandomNumberGenerator.GetBytes(Megabyte + 10);

        var served = await Answering(id, client, 2, _ =>
        {
            app.Clock.Advance(TimeSpan.FromMinutes(8));
            return new AccountAnswer { Ok = true };
        });
        app.Clock.Advance(TimeSpan.FromMinutes(3));
        var sent = await admin.PostAsync($@"/api/clients/{id}/tools/files/upload?folder=C:\Temp&name=a.bin", new ByteArrayContent(file));
        Assert.True(sent.IsSuccessStatusCode, await sent.Content.ReadAsStringAsync());

        var orders = await served;
        Assert.Equal(file, orders.SelectMany(o => Convert.FromBase64String(Text(o, "description")!)).ToArray());
        Assert.Equal("last", Text(orders[1], "space"));
        Assert.Contains(Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant(), Logged("tools.file.upload").Detail);
    }

    [Fact]
    public async Task What_the_computer_says_about_a_failed_upload_is_shown_and_logged()
    {
        var (admin, id, client) = await Computer();

        var served = await Answering(id, client, 1, _ => new AccountAnswer { Error = "a.txt is already there." });
        var sent = await admin.PostAsync($@"/api/clients/{id}/tools/files/upload?folder=C:\Temp&name=a.txt", new ByteArrayContent([1, 2]));
        await served;

        Assert.Equal("a.txt is already there.", Text(await Json(sent), "error"));
        Assert.Equal(@"C:\Temp\a.txt: a.txt is already there.", Logged("tools.file.upload").Detail);
    }

    [Theory]
    [InlineData("mkdir", @"C:\Temp", "New", "Made the folder New on SHOP-PC", @"C:\Temp\New")]
    [InlineData("rename", @"C:\Temp\a.txt", "b.txt", "Renamed a.txt to b.txt on SHOP-PC", @"C:\Temp\a.txt")]
    [InlineData("delete", @"C:\Temp\a.txt", "", "Deleted a.txt on SHOP-PC", @"C:\Temp\a.txt")]
    public async Task Changing_a_file_is_logged(string what, string path, string name, string title, string detail)
    {
        var (admin, id, client) = await Computer();

        var served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true });
        (await admin.PostAsJsonAsync($"/api/clients/{id}/tools/files/do", new { what, path, name })).EnsureSuccessStatusCode();
        await served;

        var entry = Logged($"tools.file.{what}");
        Assert.Equal(title, entry.Title);
        Assert.Equal(detail, entry.Detail);
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("nul\u0001")]
    [InlineData("dot.")]
    [InlineData("")]
    public async Task A_name_windows_would_not_take_never_reaches_the_computer(string name)
    {
        var (admin, id, _) = await Computer();
        var refused = await admin.PostAsJsonAsync($"/api/clients/{id}/tools/files/do", new { what = "mkdir", path = @"C:\Temp", name });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task A_registry_value_is_set_and_the_old_one_is_kept_for_undo()
    {
        var (admin, id, client) = await Computer();

        var served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true, Detail = "2", Rows = [["REG_DWORD", "1"]] });
        var form = new { path = @"HKLM\SOFTWARE\Contoso", name = "Level", type = "REG_DWORD", data = "2" };
        var set = await Json(await admin.PostAsJsonAsync($"/api/clients/{id}/tools/registry/set", form));
        await served;

        Assert.Equal("1", Text(set.GetProperty("was"), "data"));
        Assert.Equal("Set Level on SHOP-PC", Logged("tools.registry.set").Title);
        Assert.Equal(@"HKLM\SOFTWARE\Contoso: REG_DWORD 1 to REG_DWORD 2", Logged("tools.registry.set").Detail);
    }

    [Fact]
    public async Task A_deleted_key_comes_back_with_its_export_and_can_be_put_back()
    {
        const string export = "Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\Contoso]\r\n";
        var (admin, id, client) = await Computer();

        var served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true, Detail = export });
        var form = new { what = "deletekey", path = @"HKLM\SOFTWARE", name = "Contoso" };
        var deleted = await Json(await admin.PostAsJsonAsync($"/api/clients/{id}/tools/registry/do", form));
        await served;
        Assert.Equal(export, Text(deleted, "kept"));
        Assert.Equal("Deleted the key Contoso on SHOP-PC", Logged("tools.registry.deletekey").Title);

        served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true });
        (await admin.PostAsJsonAsync($"/api/clients/{id}/tools/registry/import", new { text = export })).EnsureSuccessStatusCode();
        await served;
        Assert.Equal("Put back Contoso on SHOP-PC", Logged("tools.registry.import").Title);

        served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true, Detail = export });
        var file = await admin.GetAsync($@"/api/clients/{id}/tools/registry/export?path=HKLM\SOFTWARE\Contoso");
        await served;
        Assert.Equal("Contoso.reg", file.Content.Headers.ContentDisposition?.FileNameStar);
        byte[] expected = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(export)];
        Assert.Equal(expected, await file.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Freeing_up_space_runs_as_a_job_and_a_mapped_drive_is_disconnected_as_its_owner()
    {
        var (admin, id, client) = await Computer();

        var nothing = await admin.PostAsJsonAsync($"/api/clients/{id}/tools/drives/do", new { what = "clean", drive = "c:" });
        Assert.Equal(HttpStatusCode.Conflict, nothing.StatusCode);

        var served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true });
        var unmap = new { what = "unmap", drive = "s:", user = @"CONTOSO\jdoe", path = @"\\fs01\shared" };
        (await admin.PostAsJsonAsync($"/api/clients/{id}/tools/drives/do", unmap)).EnsureSuccessStatusCode();
        var order = Assert.Single(await served);
        Assert.Equal("net use S: /delete /y", Text(order, "query"));
        Assert.Equal(@"CONTOSO\jdoe", Text(order, "fullName"));
        Assert.Equal(@"Disconnected S: for CONTOSO\jdoe on SHOP-PC", Logged("tools.drive.unmap").Title);

        nothing = await admin.PostAsJsonAsync($"/api/clients/{id}/tools/drives/do", new { what = "clean", drive = "c:" });
        Assert.Equal(HttpStatusCode.BadRequest, nothing.StatusCode);

        var clean = new { what = "clean", drive = "c:", parts = new[] { "temp", "recycle", "nonsense" } };
        var started = await Json(await admin.PostAsJsonAsync($"/api/clients/{id}/tools/drives/do", clean));
        Assert.False(string.IsNullOrEmpty(Text(started, "job")));
        Assert.Equal("Free up space on C: on SHOP-PC", Logged("tools.drive.clean").Title);
        Assert.Equal("Recycle Bin, every user, Temporary files", Logged("tools.drive.clean").Detail);
    }

    [Fact]
    public async Task A_screenshot_comes_back_with_its_size_and_is_logged()
    {
        var (admin, id, client) = await Computer();

        var served = await Answering(id, client, 1, _ => new AccountAnswer { Ok = true, State = "2|1|1920|1080", Detail = "cGljdHVyZQ==" });
        var shot = await Json(await admin.PostAsJsonAsync($"/api/clients/{id}/tools/screen", new { screen = 1, user = @"CONTOSO\jdoe" }));
        await served;

        Assert.Equal(2, shot.GetProperty("screens").GetInt32());
        Assert.Equal(1, shot.GetProperty("screen").GetInt32());
        Assert.Equal(1920, shot.GetProperty("width").GetInt32());
        Assert.Equal(1080, shot.GetProperty("height").GetInt32());
        Assert.Equal(@"Screen 2 of CONTOSO\jdoe", Logged("tools.screen").Detail);
    }
}
