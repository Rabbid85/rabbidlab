using System.Net;
using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class UserKeysTests : AppTests
{
    private static async Task<Dictionary<string, string>> Keys(HttpResponseMessage answer) =>
        (await answer.Json()).GetProperty("keys").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);

    [Fact]
    public async Task Keys_are_kept_checked_and_reset()
    {
        var client = await App.SignedIn();
        Assert.Empty(await Keys(await client.GetAsync("/api/me/keys")));

        var saved = await client.PostAsJsonAsync("/api/me/keys", new
        {
            keys = new Dictionary<string, string> { ["network"] = "X", ["users"] = "u", ["whats-new"] = "" },
        });
        saved.EnsureSuccessStatusCode();
        Assert.Equal(new Dictionary<string, string> { ["network"] = "x", ["users"] = "u", ["whats-new"] = "-" }, await Keys(saved));
        Assert.Equal("x", (await Keys(await client.GetAsync("/api/me/keys")))["network"]);

        // The same letter twice, more than one letter, or a page key that isn't one, is refused with why.
        var twice = await client.PostAsJsonAsync("/api/me/keys", new
        {
            keys = new Dictionary<string, string> { ["network"] = "u", ["users"] = "u" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Contains("set for two pages", await twice.Content.ReadAsStringAsync());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await client.PostAsJsonAsync("/api/me/keys", new { keys = new Dictionary<string, string> { ["network"] = "ab" } }).Status());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            await client.PostAsJsonAsync("/api/me/keys", new { keys = new Dictionary<string, string> { ["../x"] = "a" } }).Status());

        var many = Enumerable.Range(0, UserKeys.Most + 1).ToDictionary(number => $"page{number}", _ => "-");
        Assert.Contains("Up to 40", await (await client.PostAsJsonAsync("/api/me/keys", new { keys = many })).Content.ReadAsStringAsync());

        await client.PostAsync("/api/me/keys/reset", null).Ok();
        Assert.Empty(await Keys(await client.GetAsync("/api/me/keys")));
    }

    [Fact]
    public async Task Changing_keys_needs_the_page_header()
    {
        var client = await App.SignedIn();
        client.DefaultRequestHeaders.Remove("X-Rabbid-Lab");
        var answer = await client.PostAsJsonAsync("/api/me/keys", new { keys = new Dictionary<string, string> { ["network"] = "x" } });
        Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
    }
}
