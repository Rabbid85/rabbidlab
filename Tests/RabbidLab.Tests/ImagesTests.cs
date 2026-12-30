using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Imaging's images: capturing one from a reference computer, what that computer sends from Windows PE, and the list.</summary>
public sealed class ImagesTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-images-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public ImagesTests()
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

    /// <summary>A computer that is online and listening, with this model.</summary>
    private async Task<(string Id, HttpClient Client)> Computer(string computer, string model = "Virtual Machine", string os = "Windows 11 Pro")
    {
        var j = await Json(await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer, os, version = "1.1.563" }));
        var id = j.GetProperty("id").GetString()!;
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("RabbidLab-Client", $"{id}:{j.GetProperty("secret").GetString()}");
        (await client.PostAsJsonAsync("/api/clients/inventory", new
        {
            manufacturer = "Contoso", model, software = new[] { new { name = "7-Zip 24.09 (x64)" }, new { name = "Microsoft Visual C++ 2022 Redistributable" }, new { name = "Google Chrome" } },
        })).EnsureSuccessStatusCode();
        _ = client.PostAsync("/api/clients/next", null);
        while (!app.Services.GetRequiredService<ClientCommands>().Listening(id))
        {
            await Task.Delay(10);
        }
        return (id, client);
    }

    private static Task<HttpResponseMessage> Capture(HttpClient admin, string client, string name = "Office PC", string? confirm = null) =>
        admin.PostAsJsonAsync("/api/imaging/images/capture", new { client, name, confirm });

    private static async Task<(string Text, string Token, JsonElement Job)> Taken(HttpClient client)
    {
        var job = Assert.Single((await Json(await client.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray());
        var text = job.GetProperty("steps")[0].GetProperty("text").GetString()!;
        return (text, text.Split("{\"token\":\"")[1].Split('"')[0], job);
    }

    private static async Task<HttpResponseMessage> Piece(HttpClient pc, string token, long at, byte[] bytes)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/imaging/start/capture/piece?at={at}") { Content = new ByteArrayContent(bytes) };
        request.Headers.Add("X-Capture", token);
        return await pc.SendAsync(request);
    }

    private static Task<JsonElement> List(HttpClient admin) => admin.GetFromJsonAsync<JsonElement>("/api/imaging/images");

    [Fact]
    public async Task A_reference_computer_is_captured_sent_in_pieces_and_listed()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        (await Capture(admin, id)).EnsureSuccessStatusCode();
        var (text, token, job) = await Taken(client);
        Assert.Contains("/generalize /oobe /quit", text);
        Assert.Equal("", await ParseErrors(text));
        Assert.DoesNotContain(token, await admin.GetStringAsync("/api/imaging/images"));
        Assert.DoesNotContain(token, await admin.GetStringAsync($"/api/devices/jobs/{job.GetProperty("id").GetString()}"));
        Assert.DoesNotContain(token, await File.ReadAllTextAsync(Path.Combine(data, "images.json")));

        // The boot image comes with the job's ticket, as the script asks for it.
        var pc = app.CreateClient();
        Assert.Equal("the wim", await pc.GetStringAsync("/api/imaging/start/image/" + text.Split("/api/imaging/start/image/")[1].Split('"')[0]));

        var image = RandomNumberGenerator.GetBytes(200_000); // more than the 64 KB any other open request may be
        Assert.Equal("Office PC", (await Json(await pc.PostAsJsonAsync("/api/imaging/start/capture/begin", new { token }))).GetProperty("name").GetString());
        (await pc.PostAsJsonAsync("/api/imaging/start/capture/say", new { token, state = "uploading", percent = 40 })).EnsureSuccessStatusCode();
        Assert.Equal((Images.Uploading, 40), ((await List(admin)).GetProperty("captures")[0].GetProperty("state").GetString(), (await List(admin)).GetProperty("captures")[0].GetProperty("percent").GetInt32()));
        Assert.Equal(HttpStatusCode.OK, (await Piece(pc, token, 0, image[..150_000])).StatusCode);
        var again = await Piece(pc, token, 0, image[..150_000]); // the same piece twice: told where to go on
        Assert.Equal((HttpStatusCode.Conflict, 150_000), (again.StatusCode, (await Json(again)).GetProperty("at").GetInt64()));
        Assert.Equal(HttpStatusCode.OK, (await Piece(pc, token, 150_000, image[150_000..])).StatusCode);
        (await pc.PostAsJsonAsync("/api/imaging/start/capture/done", new { token, size = image.Length, hash = Convert.ToHexString(SHA256.HashData(image)) })).EnsureSuccessStatusCode();

        var list = await List(admin);
        var made = Assert.Single(list.GetProperty("images").EnumerateArray());
        Assert.Empty(list.GetProperty("captures").EnumerateArray());
        Assert.Equal(["7-Zip 24.09 (x64)", "Google Chrome"], made.GetProperty("software").EnumerateArray().Select(s => s.GetString()));
        var file = made.GetProperty("file").GetString()!;
        Assert.Equal(image, await File.ReadAllBytesAsync(file));
        Assert.Equal(HttpStatusCode.NotFound, (await Piece(pc, token, 200_000, image)).StatusCode); // the token is done

        (await admin.PostAsJsonAsync($"/api/imaging/images/{made.GetProperty("id").GetString()}", new { name = "Office", about = "For the front office" })).EnsureSuccessStatusCode();
        (await admin.PostAsync($"/api/imaging/images/{made.GetProperty("id").GetString()}/delete", null)).EnsureSuccessStatusCode();
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task An_image_that_cannot_be_saved_says_why()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        (await Capture(admin, id)).EnsureSuccessStatusCode();
        var (_, token, _) = await Taken(client);
        var pc = app.CreateClient();
        byte[] image = [1, 2, 3];
        await Piece(pc, token, 0, image);
        // something else has the name of the image
        Directory.CreateDirectory(app.Services.GetRequiredService<Images>().ByToken(token)!.File);

        var done = await pc.PostAsJsonAsync("/api/imaging/start/capture/done", new { token, size = 3, hash = Convert.ToHexString(SHA256.HashData(image)) });

        Assert.Equal(HttpStatusCode.Conflict, done.StatusCode);
        var problem = (await List(admin)).GetProperty("captures")[0].GetProperty("problem").GetString();
        Assert.StartsWith($"The image could not be saved in {Path.Combine(data, "Images")}: ", problem);
    }

    [Fact]
    public async Task A_damaged_image_is_not_kept()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        (await Capture(admin, id)).EnsureSuccessStatusCode();
        var (_, token, _) = await Taken(client);
        var pc = app.CreateClient();
        await Piece(pc, token, 0, [1, 2, 3]);
        Assert.Equal(HttpStatusCode.Conflict, (await pc.PostAsJsonAsync("/api/imaging/start/capture/done", new { token, size = 3, hash = "00" })).StatusCode);
        var c = (await List(admin)).GetProperty("captures")[0];
        Assert.Equal("The image changed on its way here.", c.GetProperty("problem").GetString());
        Assert.Empty(Directory.GetFiles(Path.Combine(data, "Images")));
        (await admin.PostAsync($"/api/imaging/images/{c.GetProperty("id").GetString()}/delete", null)).EnsureSuccessStatusCode();
        Assert.Empty((await List(admin)).GetProperty("captures").EnumerateArray());
    }

    [Fact]
    public async Task What_Sysprep_says_is_shown_and_the_computer_can_be_tried_again()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        (await Capture(admin, id)).EnsureSuccessStatusCode();
        Assert.Contains("already being captured", await Error(await Capture(admin, id, "Another")));
        var (_, token, job) = await Taken(client);
        (await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job.GetProperty("id").GetString(), steps = new[] { new { exit = 1, output = "Downloaded.\r\nBitLocker is on for C:. Nothing was changed.\r\n", seconds = 1 } } })).EnsureSuccessStatusCode();
        var c = (await List(admin)).GetProperty("captures")[0];
        Assert.Equal((Images.Failed, "BitLocker is on for C:. Nothing was changed."), (c.GetProperty("state").GetString(), c.GetProperty("problem").GetString()));
        await app.CreateClient().PostAsJsonAsync("/api/imaging/start/capture/failed", new { token, why = "stopped" });
        (await Capture(admin, id)).EnsureSuccessStatusCode();
        Assert.Single((await List(admin)).GetProperty("captures").EnumerateArray());
    }

    [Fact]
    public async Task Servers_and_this_computer_are_refused_and_a_physical_one_needs_its_name_typed()
    {
        var admin = await Admin();
        var (server, _) = await Computer("DC01", os: "Windows Server 2022 Standard");
        var (here, _) = await Computer(Environment.MachineName);
        var (laptop, laptopClient) = await Computer("LT-SALES", "Latitude 5440");
        Assert.Contains("cannot be a reference computer", await Error(await Capture(admin, server)));
        Assert.Contains("cannot be a reference computer", await Error(await Capture(admin, here, confirm: Environment.MachineName)));
        Assert.Equal("Type LT-SALES to confirm.", await Error(await Capture(admin, laptop)));
        Assert.Equal(["LT-SALES"], (await admin.GetFromJsonAsync<JsonElement>("/api/imaging/images/from")).EnumerateArray().Select(c => c.GetProperty("computer").GetString()));
        Assert.Empty((await Json(await laptopClient.PostAsync("/api/clients/jobs/take", null))).GetProperty("jobs").EnumerateArray());
        (await Capture(admin, laptop, confirm: "lt-sales")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Capturing_waits_for_boot_media_and_the_image_folder_has_to_take_files()
    {
        var admin = await Admin(media: false);
        var (id, _) = await Computer("REF-VM");
        Assert.Contains("Boot media", await Error(await Capture(admin, id)));
        Assert.Contains("full path", await Error(await admin.PostAsJsonAsync("/api/imaging/images/folder", new { folder = "images" })));
        var file = Path.Combine(data, "a-file");
        await File.WriteAllTextAsync(file, "");
        Assert.Contains("cannot save files there", await Error(await admin.PostAsJsonAsync("/api/imaging/images/folder", new { folder = file })));
        var other = Path.Combine(data, "Other");
        (await admin.PostAsJsonAsync("/api/imaging/images/folder", new { folder = other })).EnsureSuccessStatusCode();
        Assert.Equal(other, (await List(admin)).GetProperty("folder").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/api/imaging/images")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Piece(app.CreateClient(), new string('0', 64), 0, [1])).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_capture_the_list_shows_as_failed_is_not_in_the_way_of_the_next_one(bool stopped)
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        var (other, _) = await Computer("REF-VM2");
        (await Capture(admin, id)).EnsureSuccessStatusCode();
        Assert.Contains("already exists", await Error(await Capture(admin, other)));
        var (_, token, job) = await Taken(client);
        if (stopped)
        {
            var pc = app.CreateClient();
            (await pc.PostAsJsonAsync("/api/imaging/start/capture/say", new { token, state = "uploading", percent = 40 })).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.OK, (await Piece(pc, token, 0, [1, 2, 3])).StatusCode);
            app.Clock.Advance(TimeSpan.FromMinutes(31));
            admin = await app.SignedIn();
            await TestApp.Confirm(admin, "correct horse");
            Assert.Equal("The computer stopped responding.", (await List(admin)).GetProperty("captures")[0].GetProperty("problem").GetString());
            var images = app.Services.GetRequiredService<Images>();
            var computer = app.Services.GetRequiredService<Clients>().Find(id)!;
            Assert.Null(images.Begin("Office PC", computer, [], "tester").Problem);
        }
        else
        {
            var steps = new[] { new { exit = 1, output = "BitLocker is on for C:. Nothing was changed.", seconds = 1 } };
            (await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job.GetProperty("id").GetString(), steps })).EnsureSuccessStatusCode();
            (await Capture(admin, id)).EnsureSuccessStatusCode();
        }

        Assert.Equal(Images.Preparing, Assert.Single((await List(admin)).GetProperty("captures").EnumerateArray()).GetProperty("state").GetString());
        Assert.Null(app.Services.GetRequiredService<Images>().ByToken(token));
        Assert.Empty(Directory.Exists(Path.Combine(data, "Images")) ? Directory.GetFiles(Path.Combine(data, "Images")) : []);
    }

    [Fact]
    public async Task A_connection_that_breaks_during_a_piece_does_not_end_the_capture()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        (await Capture(admin, id)).EnsureSuccessStatusCode();
        var (_, token, _) = await Taken(client);
        var pc = app.CreateClient();
        (await pc.PostAsJsonAsync("/api/imaging/start/capture/say", new { token, state = "uploading", percent = 1 })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await Piece(pc, token, 0, [1, 2, 3])).StatusCode);

        var broken = await app.Server.SendAsync(context =>
        {
            context.Request.Method = "POST";
            context.Request.Path = "/api/imaging/start/capture/piece";
            context.Request.QueryString = new QueryString("?at=3");
            context.Request.Headers["X-Capture"] = token;
            context.Request.Body = new BrokenStream();
        });
        Assert.Equal(StatusCodes.Status408RequestTimeout, broken.Response.StatusCode);
        Assert.Equal(Images.Uploading, (await List(admin)).GetProperty("captures")[0].GetProperty("state").GetString());

        // two bytes made it before it broke, so it goes on from there
        var again = await Piece(pc, token, 3, [4, 5, 6]);
        Assert.Equal((HttpStatusCode.Conflict, 5), (again.StatusCode, (await Json(again)).GetProperty("at").GetInt64()));
        Assert.Equal(HttpStatusCode.OK, (await Piece(pc, token, 5, [6])).StatusCode);
    }

    private sealed class BrokenStream : MemoryStream
    {
        private bool isBroken;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (isBroken)
            {
                throw new BadHttpRequestException("Reading the request body timed out.");
            }

            isBroken = true;
            buffer.Span[0] = 4;
            buffer.Span[1] = 5;
            return ValueTask.FromResult(2);
        }
    }

    [Fact]
    public void An_image_keeps_a_name_of_its_own()
    {
        var images = app.Services.GetRequiredService<Images>();
        var setup = app.Services.GetRequiredService<DataFolder>().Json<ImagesFile>("images.json", JsonStyle.Indented);
        lock (setup.Gate)
        {
            setup.Save(new ImagesFile { Images = [new WinImage { Id = "a", Name = "Office" }, new WinImage { Id = "b", Name = "Sales" }] });
        }

        Assert.Equal("Name is required.", images.Edit("a", "", null));
        Assert.Equal("An image named sales already exists.", images.Edit("a", "sales", null));
        Assert.Equal("The description can be up to 200 characters.", images.Edit("a", "Office", new string('x', 201)));
        Assert.Equal("That image no longer exists.", images.Edit("c", "Front desk", null));
        Assert.Null(images.Edit("a", "OFFICE", "  For the front office "));
        Assert.Equal(("OFFICE", "For the front office"), (images.Find("a")!.Name, images.Find("a")!.About));
    }

    // What Windows PowerShell says is wrong with a script, without running it.
    private async Task<string> ParseErrors(string script)
    {
        if (!OperatingSystem.IsWindows())
        {
            return "";
        }
        var file = Path.Combine(data, "capture.ps1");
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
