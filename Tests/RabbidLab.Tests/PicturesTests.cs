using System.Net;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class PicturesTests : AppTests
{
    // The smallest PNG there is: one transparent pixel.
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    [Fact]
    public async Task Your_own_picture_is_kept_and_only_a_real_picture_is_taken()
    {
        var client = await App.SignedIn();
        var first = await client.GetJson("/api/me/picture");
        Assert.Equal("none", first.Text("source"));
        Assert.Equal(JsonValueKind.Null, first.GetProperty("picture").ValueKind);
        Assert.False(first.Is("cloud"));

        // My own picture with none chosen, Microsoft 365 with no connection, or a source that is not one: refused with why.
        Assert.Equal(HttpStatusCode.BadRequest, await client.PostAsJsonAsync("/api/me/picture", new { source = "own" }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await client.PostAsJsonAsync("/api/me/picture", new { source = "cloud" }).Status());
        Assert.Equal(HttpStatusCode.BadRequest, await client.PostAsJsonAsync("/api/me/picture", new { source = "theirs" }).Status());

        // Text called a PNG, an SVG, a PNG called a JPEG, and one too large are not pictures it keeps.
        var text = "data:image/png;base64," + Convert.ToBase64String("not a picture at all"u8.ToArray());
        var svg = "data:image/svg+xml;base64," + Convert.ToBase64String("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray());
        var large = "data:image/png;base64,"
            + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. new byte[Pictures.Bytes]]);
        foreach (var bad in new[] { text, svg, Png.Replace("image/png", "image/jpeg"), large })
        {
            var refused = await client.PostAsJsonAsync("/api/me/picture", new { source = "own", picture = bad });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("PNG or JPEG", await refused.Content.ReadAsStringAsync());
        }

        var saved = await client.PostAsJsonAsync("/api/me/picture", new { source = "own", picture = Png });
        saved.EnsureSuccessStatusCode();
        Assert.Equal(Png, (await saved.Json()).Text("picture"));
        Assert.Equal(Png, (await client.GetJson("/api/me/picture")).Text("picture"));

        // No picture shows none but keeps the one chosen, so choosing My own picture again brings it back.
        var none = await client.PostAsJsonAsync("/api/me/picture", new { source = "none" }).Json();
        Assert.Equal(JsonValueKind.Null, none.GetProperty("picture").ValueKind);
        Assert.True(none.Is("own"));
        Assert.Equal(Png, (await client.PostAsJsonAsync("/api/me/picture", new { source = "own" }).Json()).Text("picture"));
    }

    [Fact]
    public async Task Nobody_reads_a_picture_without_signing_in()
    {
        using var visitor = App.Page();
        Assert.Equal(HttpStatusCode.Unauthorized, await visitor.GetAsync("/api/me/picture").Status());
        Assert.Equal(HttpStatusCode.Unauthorized, await visitor.PostAsJsonAsync("/api/me/picture", new { source = "none" }).Status());
    }
}
