using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class BootMediaTests : AppTests
{
    private static Task<HttpResponseMessage> Hello(HttpClient pc, string serial, string via = "usb") => pc.PostAsJsonAsync(
        "/api/imaging/start/hello",
        new { serial, maker = "Dell Inc.", model = "OptiPlex 7010", mac = "00:11:22:33:44:55", memory = 17179869184, via });

    [Fact]
    public async Task The_ADK_is_installed_only_when_Microsoft_signed_it()
    {
        var admin = await App.Admin();
        App.Boot.Installed = false;
        Assert.Contains("Install the Windows ADK", await admin.PostAsync("/api/imaging/boot/make", null).Error());

        App.Boot.Signed = false;
        Assert.Equal(HttpStatusCode.Accepted, await admin.PostAsync("/api/imaging/boot/adk", null).Status());

        var refused = await admin.BootMediaMade();
        Assert.Contains("not signed by Microsoft", refused.Text("problem"));
        Assert.Empty(App.Boot.Ran);

        App.Boot.Signed = true;
        Assert.Equal(HttpStatusCode.Accepted, await admin.PostAsync("/api/imaging/boot/adk", null).Status());

        var state = await admin.BootMediaMade();
        Assert.Equal(JsonValueKind.Null, state.GetProperty("problem").ValueKind);
        Assert.True(state.Is("adk"));
        Assert.Equal(["adksetup.exe", "adkwinpesetup.exe"], App.Boot.Ran);
        Assert.Equal(HttpStatusCode.Conflict, await admin.PostAsync("/api/imaging/boot/adk", null).Status());
    }

    [Fact]
    public async Task Boot_media_is_made_downloaded_and_made_again_when_the_certificate_changes()
    {
        var admin = await App.Admin();
        Assert.Equal(HttpStatusCode.NotFound, await admin.GetAsync("/api/imaging/boot/iso").Status());

        var state = await admin.MakeBootMedia();
        Assert.True(state.Is("ready"), state.ToString());
        Assert.Equal("the iso", await admin.GetStringAsync("/api/imaging/boot/iso"));
        Assert.Equal("the 2023 iso", await admin.GetStringAsync("/api/imaging/boot/iso2023"));
        Assert.Equal("the wim", await admin.GetStringAsync("/api/imaging/boot/wim"));
        Assert.All(App.Boot.Folders, folder => Assert.False(Directory.Exists(folder)));

        // nothing secret goes into the image, only this server's key and addresses
        var server = JsonDocument.Parse(App.Boot.ServerJson).RootElement;
        Assert.Equal(["name", "key", "servers"], server.EnumerateObject().Select(p => p.Name));
        Assert.Equal(App.Boot.Fingerprint, server.Text("key"));
        Assert.All(server.Items("servers"), s => Assert.StartsWith("https://", s.GetString()));
        Assert.Contains("copype.cmd amd64", App.Boot.Script);
        Assert.Contains("/bootex", App.Boot.Script);
        Assert.DoesNotContain("{", App.Boot.Script);

        App.Boot.Fingerprint = "another key";
        Assert.False((await admin.GetJson("/api/imaging/boot")).Is("ready"));
        Assert.Equal(HttpStatusCode.NotFound, await admin.GetAsync("/api/imaging/boot/iso").Status());
        Assert.True((await admin.MakeBootMedia()).Is("ready"));
    }

    [Fact]
    public async Task What_stops_it_is_said()
    {
        var admin = await App.Admin();
        App.Boot.Fail = true;
        var state = await admin.MakeBootMedia();
        Assert.False(state.Is("ready"));
        Assert.Equal("Opening the boot image failed: Error: 5", state.Text("problem"));
        Assert.All(App.Boot.Folders, folder => Assert.False(Directory.Exists(folder)));

        App.Boot.Fingerprint = null;
        Assert.Contains("HTTPS", await admin.PostAsync("/api/imaging/boot/make", null).Error());

        App.Boot.Supported = false;
        Assert.Contains("Windows server", await admin.PostAsync("/api/imaging/boot/make", null).Error());
    }

    [Fact]
    public async Task A_computer_started_from_it_waits_without_signing_in_and_only_its_own_secret_answers_for_it()
    {
        var admin = await App.Admin();
        var pc = App.CreateClient();
        var hello = await Hello(pc, "ABC1234").Json();
        var id = hello.Text("id");
        var secret = hello.Text("secret");

        var listed = await admin.GetStringAsync("/api/imaging/new");
        Assert.Contains("ABC1234", listed);
        Assert.DoesNotContain(secret, listed);
        Assert.Equal("waiting", (await pc.PostAsJsonAsync("/api/imaging/start/still", new { id, secret }).Json()).Text("state"));
        Assert.Equal(HttpStatusCode.NotFound, await pc.PostAsJsonAsync("/api/imaging/start/still", new { id, secret = "guess" }).Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await pc.GetAsync("/api/imaging/new").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await pc.GetAsync("/api/imaging/boot").Status());

        // started again, so the first secret is done
        await Hello(pc, "ABC1234");
        Assert.Single((await admin.GetJson("/api/imaging/new")).Items("waiting"));
        Assert.Equal(HttpStatusCode.NotFound, await pc.PostAsJsonAsync("/api/imaging/start/still", new { id, secret }).Status());

        App.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False((await admin.GetJson("/api/imaging/new")).GetProperty("waiting")[0].Is("here"));

        App.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Empty(App.Services.GetRequiredService<NewComputers>().All());
    }

    [Fact]
    public async Task One_that_was_removed_is_told_so()
    {
        var admin = await App.Admin();
        var pc = App.CreateClient();
        var hello = await Hello(pc, "ABC1234").Json();
        var id = hello.Text("id");
        var secret = hello.Text("secret");

        await admin.PostAsync($"/api/imaging/new/{id}/remove", null).Ok();
        Assert.Equal("removed", (await pc.PostAsJsonAsync("/api/imaging/start/still", new { id, secret }).Json()).Text("state"));
        Assert.Equal(HttpStatusCode.NotFound, await admin.PostAsync($"/api/imaging/new/{id}/remove", null).Status());
    }

    [Fact]
    public async Task One_address_can_say_hello_only_so_often_and_the_list_is_only_so_long()
    {
        var pc = App.CreateClient();
        for (var number = 0; number < 60; number++)
        {
            Assert.Equal(HttpStatusCode.OK, await Hello(pc, $"PC{number}").Status());
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await Hello(pc, "ONE-MORE").Status());

        var list = new NewComputers(App.Clock);
        for (var number = 0; number < NewComputers.Most; number++)
        {
            Assert.NotNull(list.Hello(new HelloForm($"PC{number}", null, null, null, null, null), null));
        }

        Assert.Null(list.Hello(new HelloForm("ONE-MORE", null, null, null, null, null), null));
        Assert.NotNull(list.Hello(new HelloForm("PC1", null, null, null, null, null), null));
    }

    [Fact]
    public async Task What_a_new_computer_says_about_itself_is_cleaned_up()
    {
        var pc = App.CreateClient();
        var disks = new object?[]
        {
            null,
            new { number = 0, name = "Samsung\u0007 SSD", size = 512 },
            new { number = -1, name = "Bad", size = 512 },
            new { number = 1, name = "Empty", size = 0 },
        };
        var hello = await pc.PostAsJsonAsync("/api/imaging/start/hello", new
        {
            serial = " ABC\n123 ",
            maker = new string('x', 90),
            memory = -5,
            via = "pigeon",
            disks,
        });
        Assert.Equal(HttpStatusCode.OK, hello.StatusCode);

        var computer = Assert.Single(App.Services.GetRequiredService<NewComputers>().All());
        Assert.Equal(("ABC123", 64), (computer.Serial, computer.Maker!.Length));
        Assert.Null(computer.Memory);
        Assert.Null(computer.Via);
        Assert.Equal([new HelloDisk(0, "Samsung SSD", 512)], computer.Disks!);
    }

    [Fact]
    public async Task Someone_who_only_views_jobs_sees_it_and_changes_nothing()
    {
        var admin = await App.Admin();
        await admin.MakeBootMedia();
        var viewer = await admin.AddPersonWith("vera", Permissions.JobsView);
        var hello = await Hello(App.CreateClient(), "ABC1234").Json();

        Assert.False((await viewer.GetJson("/api/imaging/boot")).Is("canManage"));
        Assert.Equal(HttpStatusCode.OK, await viewer.GetAsync("/api/imaging/new").Status());

        foreach (var path in new[] { "/api/imaging/boot/adk", "/api/imaging/boot/make", $"/api/imaging/new/{hello.Text("id")}/remove" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, await viewer.PostAsync(path, null).Status());
        }

        Assert.Equal(HttpStatusCode.Forbidden, await viewer.GetAsync("/api/imaging/boot/iso").Status());
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await viewer.PostAsJsonAsync("/api/imaging/boot/usb", new { client = "x", drive = "E:", size = 1 }).Status());
    }

    [Fact]
    public async Task A_USB_drive_is_made_by_a_job_that_checks_the_drive_and_downloads_with_a_ticket()
    {
        var admin = await App.Admin();
        await admin.MakeBootMedia();
        var (id, client) = await App.Join("FRONT-01");
        Task<HttpResponseMessage> Usb(string drive) =>
            admin.PostAsJsonAsync("/api/imaging/boot/usb", new { client = id, drive, size = 32000000000 });

        // its client has not said anything yet
        Assert.Equal(HttpStatusCode.Conflict, await Usb("E:").Status());

        await App.Listen(id, client);

        foreach (var bad in new[] { "C:", "E", "E:'; exit", "" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await Usb(bad).Status());
        }

        var made = await Usb("e:");
        Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync());

        var job = Assert.Single(await client.TakeJobs());
        var text = job.GetProperty("steps")[0].Text("text");
        Assert.Contains("$disk.BusType -ne 'USB'", text);
        Assert.Contains("-ne 32000000000", text);
        Assert.Contains("$both = $true", text);
        Assert.Equal("", await PowerShell.ProblemsIn(text));

        var path = TestImaging.LinkIn(text, "/api/imaging/start/media/");
        Assert.Equal("the iso", await App.CreateClient().GetStringAsync(path));
        Assert.Equal(HttpStatusCode.NotFound, await App.CreateClient().GetAsync("/api/imaging/start/media/guess").Status());

        App.Clock.Advance(TimeSpan.FromHours(3));
        Assert.Equal(HttpStatusCode.NotFound, await App.CreateClient().GetAsync(path).Status());
    }
}
