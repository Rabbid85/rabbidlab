using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class ImagesTests : AppTests
{
    private async Task<HttpClient> Admin()
    {
        var admin = await App.Admin();
        await admin.MakeBootMedia();
        return admin;
    }

    private async Task<(string Id, HttpClient Client)> Computer(
        string computer,
        string model = "Virtual Machine",
        string os = "Windows 11 Pro")
    {
        var (id, client) = await App.Join(computer, os);
        await client.PostAsJsonAsync("/api/clients/inventory", new
        {
            manufacturer = "Contoso",
            model,
            software = new[]
            {
                new { name = "7-Zip 24.09 (x64)" },
                new { name = "Microsoft Visual C++ 2022 Redistributable" },
                new { name = "Google Chrome" },
            },
        }).Ok();
        await App.Listen(id, client);

        return (id, client);
    }

    private static Task<HttpResponseMessage> Capture(HttpClient admin, string client, string name = "Office PC", string? confirm = null) =>
        admin.PostAsJsonAsync("/api/imaging/images/capture", new { client, name, confirm });

    private static async Task<(string Text, string Token, JsonElement Job)> Taken(HttpClient client)
    {
        var job = Assert.Single(await client.TakeJobs());
        var text = job.GetProperty("steps")[0].Text("text");
        return (text, TestImaging.TokenIn(text), job);
    }

    private static async Task<HttpResponseMessage> Piece(HttpClient pc, string token, long at, byte[] bytes)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/imaging/start/capture/piece?at={at}")
        {
            Content = new ByteArrayContent(bytes),
        };
        request.Headers.Add("X-Capture", token);
        return await pc.SendAsync(request);
    }

    private static Task<JsonElement> List(HttpClient admin) => admin.GetJson("/api/imaging/images");

    [Fact]
    public async Task A_reference_computer_is_captured_sent_in_pieces_and_listed()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        await Capture(admin, id).Ok();
        var (text, token, job) = await Taken(client);
        Assert.Contains("/generalize /oobe /quit", text);
        Assert.Equal("", await PowerShell.ProblemsIn(text));
        Assert.DoesNotContain(token, await admin.GetStringAsync("/api/imaging/images"));
        Assert.DoesNotContain(token, await admin.GetStringAsync($"/api/devices/jobs/{job.Text("id")}"));
        Assert.DoesNotContain(token, await File.ReadAllTextAsync(Path.Combine(Data, "images.json")));

        var pc = App.CreateClient();
        Assert.Equal("the wim", await pc.GetStringAsync(TestImaging.LinkIn(text, "/api/imaging/start/image/")));

        // more than the 64 KB any other open request may be
        var image = RandomNumberGenerator.GetBytes(200_000);
        Assert.Equal("Office PC", (await pc.PostAsJsonAsync("/api/imaging/start/capture/begin", new { token }).Json()).Text("name"));

        await pc.PostAsJsonAsync("/api/imaging/start/capture/say", new { token, state = "uploading", percent = 40 }).Ok();
        var uploading = (await List(admin)).GetProperty("captures")[0];
        Assert.Equal((Images.Uploading, 40), (uploading.Text("state"), uploading.Number("percent")));
        Assert.Equal(HttpStatusCode.OK, await Piece(pc, token, 0, image[..150_000]).Status());

        // told where to go on when a piece comes twice
        var again = await Piece(pc, token, 0, image[..150_000]);
        Assert.Equal((HttpStatusCode.Conflict, 150_000), (again.StatusCode, (await again.Refusal()).GetProperty("at").GetInt64()));
        Assert.Equal(HttpStatusCode.OK, await Piece(pc, token, 150_000, image[150_000..]).Status());

        await pc.PostAsJsonAsync("/api/imaging/start/capture/done", new
        {
            token,
            size = image.Length,
            hash = Convert.ToHexString(SHA256.HashData(image)),
        }).Ok();

        var list = await List(admin);
        var made = Assert.Single(list.Items("images"));
        Assert.Empty(list.Items("captures"));
        Assert.Equal(["7-Zip 24.09 (x64)", "Google Chrome"], made.Items("software").Select(s => s.GetString()));

        var file = made.Text("file");
        Assert.Equal(image, await File.ReadAllBytesAsync(file));

        // the token is done
        Assert.Equal(HttpStatusCode.NotFound, await Piece(pc, token, 200_000, image).Status());

        await admin.PostAsJsonAsync($"/api/imaging/images/{made.Text("id")}", new { name = "Office", about = "For the front office" }).Ok();
        await admin.PostAsync($"/api/imaging/images/{made.Text("id")}/delete", null).Ok();
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task An_image_that_cannot_be_saved_says_why()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        await Capture(admin, id).Ok();
        var (_, token, _) = await Taken(client);
        var pc = App.CreateClient();
        byte[] image = [1, 2, 3];
        await Piece(pc, token, 0, image);

        // something else has the name of the image
        Directory.CreateDirectory(App.Services.GetRequiredService<Images>().ByToken(token)!.File);

        var done = await pc.PostAsJsonAsync("/api/imaging/start/capture/done", new
        {
            token,
            size = 3,
            hash = Convert.ToHexString(SHA256.HashData(image)),
        });

        Assert.Equal(HttpStatusCode.Conflict, done.StatusCode);

        var problem = (await List(admin)).GetProperty("captures")[0].Text("problem");
        Assert.StartsWith($"The image could not be saved in {Path.Combine(Data, "Images")}: ", problem);
    }

    [Fact]
    public async Task A_damaged_image_is_not_kept()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        await Capture(admin, id).Ok();
        var (_, token, _) = await Taken(client);
        var pc = App.CreateClient();
        await Piece(pc, token, 0, [1, 2, 3]);
        Assert.Equal(
            HttpStatusCode.Conflict,
            await pc.PostAsJsonAsync("/api/imaging/start/capture/done", new { token, size = 3, hash = "00" }).Status());

        var capture = (await List(admin)).GetProperty("captures")[0];
        Assert.Equal("The image changed on its way here.", capture.Text("problem"));
        Assert.Empty(Directory.GetFiles(Path.Combine(Data, "Images")));

        await admin.PostAsync($"/api/imaging/images/{capture.Text("id")}/delete", null).Ok();
        Assert.Empty((await List(admin)).Items("captures"));
    }

    [Fact]
    public async Task What_Sysprep_says_is_shown_and_the_computer_can_be_tried_again()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        await Capture(admin, id).Ok();
        Assert.Contains("already being captured", await Capture(admin, id, "Another").Error());

        var (_, token, job) = await Taken(client);
        await client.PostAsJsonAsync("/api/clients/jobs/done", new
        {
            id = job.Text("id"),
            steps = new[] { new { exit = 1, output = "Downloaded.\r\nBitLocker is on for C:. Nothing was changed.\r\n", seconds = 1 } },
        }).Ok();
        var capture = (await List(admin)).GetProperty("captures")[0];
        Assert.Equal((Images.Failed, "BitLocker is on for C:. Nothing was changed."), (capture.Text("state"), capture.Text("problem")));

        await App.CreateClient().PostAsJsonAsync("/api/imaging/start/capture/failed", new { token, why = "stopped" });
        await Capture(admin, id).Ok();
        Assert.Single((await List(admin)).Items("captures"));
    }

    [Fact]
    public async Task Servers_and_this_computer_are_refused_and_a_physical_one_needs_its_name_typed()
    {
        var admin = await Admin();
        var (server, _) = await Computer("DC01", os: "Windows Server 2022 Standard");
        var (here, _) = await Computer(Environment.MachineName);
        var (laptop, laptopClient) = await Computer("LT-SALES", "Latitude 5440");
        Assert.Contains("cannot be a reference computer", await Capture(admin, server).Error());
        Assert.Contains("cannot be a reference computer", await Capture(admin, here, confirm: Environment.MachineName).Error());
        Assert.Equal("Type LT-SALES to confirm.", await Capture(admin, laptop).Error());
        Assert.Equal(["LT-SALES"], (await admin.GetJson("/api/imaging/images/from")).EnumerateArray().Select(c => c.Text("computer")));
        Assert.Empty(await laptopClient.TakeJobs());

        await Capture(admin, laptop, confirm: "lt-sales").Ok();
    }

    [Fact]
    public async Task Capturing_waits_for_boot_media_and_the_image_folder_has_to_take_files()
    {
        var admin = await App.Admin();
        var (id, _) = await Computer("REF-VM");
        Assert.Contains("Boot media", await Capture(admin, id).Error());
        Assert.Contains("full path", await admin.PostAsJsonAsync("/api/imaging/images/folder", new { folder = "images" }).Error());

        var file = Path.Combine(Data, "a-file");
        await File.WriteAllTextAsync(file, "");
        Assert.Contains(
            "cannot save files there",
            await admin.PostAsJsonAsync("/api/imaging/images/folder", new { folder = file }).Error());

        var other = Path.Combine(Data, "Other");
        await admin.PostAsJsonAsync("/api/imaging/images/folder", new { folder = other }).Ok();
        Assert.Equal(other, (await List(admin)).Text("folder"));
        Assert.Equal(HttpStatusCode.Unauthorized, await App.CreateClient().GetAsync("/api/imaging/images").Status());
        Assert.Equal(HttpStatusCode.NotFound, await Piece(App.CreateClient(), new string('0', 64), 0, [1]).Status());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_capture_the_list_shows_as_failed_is_not_in_the_way_of_the_next_one(bool stopped)
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        var (other, _) = await Computer("REF-VM2");
        await Capture(admin, id).Ok();
        Assert.Contains("already exists", await Capture(admin, other).Error());

        var (_, token, job) = await Taken(client);
        if (stopped)
        {
            var pc = App.CreateClient();
            await pc.PostAsJsonAsync("/api/imaging/start/capture/say", new { token, state = "uploading", percent = 40 }).Ok();
            Assert.Equal(HttpStatusCode.OK, await Piece(pc, token, 0, [1, 2, 3]).Status());

            App.Clock.Advance(TimeSpan.FromMinutes(31));
            admin = await App.SignedIn();
            Assert.Equal("The computer stopped responding.", (await List(admin)).GetProperty("captures")[0].Text("problem"));

            var images = App.Services.GetRequiredService<Images>();
            var computer = App.Services.GetRequiredService<Clients>().Find(id)!;
            Assert.Null(images.Begin("Office PC", computer, [], "tester").Problem);
        }
        else
        {
            var steps = new[] { new { exit = 1, output = "BitLocker is on for C:. Nothing was changed.", seconds = 1 } };
            await client.PostAsJsonAsync("/api/clients/jobs/done", new { id = job.Text("id"), steps }).Ok();
            await Capture(admin, id).Ok();
        }

        Assert.Equal(Images.Preparing, Assert.Single((await List(admin)).Items("captures")).Text("state"));
        Assert.Null(App.Services.GetRequiredService<Images>().ByToken(token));
        Assert.Empty(Directory.Exists(Path.Combine(Data, "Images")) ? Directory.GetFiles(Path.Combine(Data, "Images")) : []);
    }

    [Fact]
    public async Task A_connection_that_breaks_during_a_piece_does_not_end_the_capture()
    {
        var admin = await Admin();
        var (id, client) = await Computer("REF-VM");
        await Capture(admin, id).Ok();
        var (_, token, _) = await Taken(client);
        var pc = App.CreateClient();
        await pc.PostAsJsonAsync("/api/imaging/start/capture/say", new { token, state = "uploading", percent = 1 }).Ok();
        Assert.Equal(HttpStatusCode.OK, await Piece(pc, token, 0, [1, 2, 3]).Status());

        var broken = await App.Server.SendAsync(context =>
        {
            context.Request.Method = "POST";
            context.Request.Path = "/api/imaging/start/capture/piece";
            context.Request.QueryString = new QueryString("?at=3");
            context.Request.Headers["X-Capture"] = token;
            context.Request.Body = new BrokenStream();
        });
        Assert.Equal(StatusCodes.Status408RequestTimeout, broken.Response.StatusCode);
        Assert.Equal(Images.Uploading, (await List(admin)).GetProperty("captures")[0].Text("state"));

        // two bytes made it before it broke, so it goes on from there
        var again = await Piece(pc, token, 3, [4, 5, 6]);
        Assert.Equal((HttpStatusCode.Conflict, 5), (again.StatusCode, (await again.Refusal()).GetProperty("at").GetInt64()));
        Assert.Equal(HttpStatusCode.OK, await Piece(pc, token, 5, [6]).Status());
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
        var images = App.Services.GetRequiredService<Images>();
        var setup = App.Services.GetRequiredService<DataFolder>().Json<ImagesFile>("images.json", JsonStyle.Indented);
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
}
