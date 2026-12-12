using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>Your own picture (Pictures.cs): a PNG or JPEG is kept and read back, anything else is refused, and nobody reads it without signing in.</summary>
public sealed class PicturesTests : IDisposable
{
    // The smallest PNG there is: one transparent pixel.
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-pictures-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public PicturesTests()
    {
        Directory.CreateDirectory(data);
        app = new TestApp(data);
    }

    public void Dispose()
    {
        app.Dispose();
        try { Directory.Delete(data, true); } catch (IOException) { }
    }

    private static async Task<JsonElement> Said(HttpResponseMessage answer) => await answer.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Your_own_picture_is_kept_and_only_a_real_picture_is_taken()
    {
        var client = await app.SignedIn();
        var first = await Said(await client.GetAsync("/api/me/picture"));
        Assert.Equal("none", first.GetProperty("source").GetString());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("picture").ValueKind);
        Assert.False(first.GetProperty("cloud").GetBoolean());

        // My own picture with none chosen, Microsoft 365 with no connection, or a source that is not one: refused with why.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/me/picture", new { source = "own" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/me/picture", new { source = "cloud" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/me/picture", new { source = "theirs" })).StatusCode);

        // Text called a PNG, an SVG, a PNG called a JPEG, and one too large are not pictures it keeps.
        var text = "data:image/png;base64," + Convert.ToBase64String("not a picture at all"u8.ToArray());
        var svg = "data:image/svg+xml;base64," + Convert.ToBase64String("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray());
        var large = "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[Pictures.Bytes]]);
        foreach (var bad in new[] { text, svg, Png.Replace("image/png", "image/jpeg"), large })
        {
            var refused = await client.PostAsJsonAsync("/api/me/picture", new { source = "own", picture = bad });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("PNG or JPEG", await refused.Content.ReadAsStringAsync());
        }

        var saved = await client.PostAsJsonAsync("/api/me/picture", new { source = "own", picture = Png });
        saved.EnsureSuccessStatusCode();
        Assert.Equal(Png, (await Said(saved)).GetProperty("picture").GetString());
        Assert.Equal(Png, (await Said(await client.GetAsync("/api/me/picture"))).GetProperty("picture").GetString());

        // No picture shows none but keeps the one chosen, so choosing My own picture again brings it back.
        var none = await Said(await client.PostAsJsonAsync("/api/me/picture", new { source = "none" }));
        Assert.Equal(JsonValueKind.Null, none.GetProperty("picture").ValueKind);
        Assert.True(none.GetProperty("own").GetBoolean());
        Assert.Equal(Png, (await Said(await client.PostAsJsonAsync("/api/me/picture", new { source = "own" }))).GetProperty("picture").GetString());
    }

    [Fact]
    public async Task Nobody_reads_a_picture_without_signing_in()
    {
        using var visitor = app.Page();
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/me/picture")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsJsonAsync("/api/me/picture", new { source = "none" })).StatusCode);
    }
}
