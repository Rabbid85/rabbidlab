using System.Net;
using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>a Teams bot: each channel has an address of its own, and nobody gets to see it</summary>
public sealed class BotTeamsTests : BotsTestBase
{
    private const string Address = "https://contoso.example/hook?sig=abc123";

    [Fact]
    public async Task The_address_of_a_channel_is_checked()
    {
        await Refused("Add a channel", "", new { platform = "teams", name = "Teams", hooks = Array.Empty<object>() });
        await Refused("https://", "", TeamsBot("http://contoso.example/hook"));

        App.BotWeb.Teams = HttpStatusCode.Forbidden;
        await Refused("HTTP 403", "/test", TeamsBot(Address));
        App.BotWeb.Teams = HttpStatusCode.Accepted;
        await Done("/test", TeamsBot(Address));
    }

    [Fact]
    public async Task News_goes_to_the_address_of_the_channel_and_the_address_is_never_shown()
    {
        var id = await AddBotFrom(TeamsBot(Address));
        await Store.Tell(new BotNews(Bots.Alert, new BotMessage("FILE-01 is offline", "No answer.", "bad")));
        var (url, body) = App.BotWeb.Asked.Last();
        Assert.Equal(Address, url);
        Assert.Contains("AdaptiveCard", body);

        Assert.DoesNotContain("abc123", await Admin.GetStringAsync("/api/bots"));
        Assert.DoesNotContain("abc123", await Admin.GetStringAsync($"/api/bots/{id}"));
        Assert.DoesNotContain("abc123", await File.ReadAllTextAsync(Path.Combine(Data, "bots.json")));
    }

    [Fact]
    public async Task Channels_are_added_and_removed_and_one_always_stays()
    {
        var id = await AddBotFrom(TeamsBot(Address));
        await Done($"/{id}/hooks", new { name = "Office", url = Address + "2" });
        Assert.Equal(2, Store.Line(id).Channels().Count);

        await Done($"/{id}/hooks/delete", new { name = "IT" });
        Assert.Equal("Office", Assert.Single(Store.Line(id).Channels()).Name);
        Assert.Empty(Store.Get(id).Tell);
        await Refused("Add a channel", $"/{id}/hooks/delete", new { name = "Office" });
        await Refused("no token", $"/{id}/token", new { token = "x" });
    }

    private static object TeamsBot(string url) => new
    {
        platform = "teams",
        name = "Office",
        hooks = new[] { new { name = "IT", url } },
        tell = new Dictionary<string, string> { [Bots.Alert] = "IT" },
    };
}
