using System.Net;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Sockets;
using System.Text.Json;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>whether a link answers</summary>
public sealed class LinkChecksTests : AppTests
{
    [Fact]
    public async Task A_link_shows_as_down_only_after_going_unanswered_for_the_time_set()
    {
        using var site = new FakeSite(new() { ["/"] = ("text/html", "<html></html>"u8.ToArray()) });
        var admin = await App.SignedIn();
        var up = await admin.PostAsJsonAsync("/api/links", new { url = $"http://127.0.0.1:{site.Port}", name = "Up" }).Id();
        var quiet = await admin.PostAsJsonAsync("/api/links", new { url = "http://127.0.0.1:1", name = "Quiet" }).Id();
        var start = await admin.GetJson("/api/links");

        var first = await admin.GetJson("/api/links/states");
        App.Clock.Advance(TimeSpan.FromSeconds(10));
        var second = await admin.GetJson("/api/links/states");
        App.Clock.Advance(TimeSpan.FromSeconds(20));
        var third = await admin.GetJson("/api/links/states");
        var unknown = await admin.PostAsJsonAsync("/api/links/checks", new { every = 7 });
        var set = await admin.PostAsJsonAsync("/api/links/checks", new { every = 15, downAfter = 0 }).Json();

        static (bool Up, bool Down) State(JsonElement answer, string id) =>
            (answer.GetProperty("states").GetProperty(id).Is("up"), answer.GetProperty("states").GetProperty(id).Is("down"));
        Assert.Equal(60, start.GetProperty("checks").Number("every"));
        Assert.Equal(30, start.GetProperty("checks").Number("downAfter"));
        Assert.Equal((true, false), State(first, up));
        Assert.Equal((false, false), State(first, quiet)); // one check with no answer isn't down yet
        Assert.Equal(10, first.Number("next")); // and it's tried again sooner
        Assert.Equal((false, false), State(second, quiet));
        Assert.Equal((false, true), State(third, quiet)); // 30 seconds with no answer
        Assert.Equal("connection refused", third.GetProperty("states").GetProperty(quiet).Text("why")); // and why
        Assert.Equal((true, false), State(third, up));
        Assert.Equal(60, third.Number("next"));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(15, set.GetProperty("checks").Number("every"));
        Assert.Equal(0, set.GetProperty("checks").Number("downAfter"));
    }

    [Fact]
    public async Task One_missed_check_is_never_down_however_late_the_page_asks_again()
    {
        // held from the start so nothing else takes the port, it refuses until a site listens on it
        using var site = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        site.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint) site.LocalEndPoint!).Port;
        var admin = await App.SignedIn();
        var id = await admin.PostAsJsonAsync("/api/links", new { url = $"http://127.0.0.1:{port}", name = "Slow" }).Id();

        var missed = await admin.GetJson("/api/links/states");
        site.Listen();
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await site.AcceptAsync();
                await client.ReceiveAsync(new byte[4096]);
                await client.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                client.Shutdown(SocketShutdown.Send);
            }
        });
        App.Clock.Advance(TimeSpan.FromSeconds(45)); // past the 30 seconds, before the next check a minute on
        var late = await admin.GetJson("/api/links/states");

        Assert.False(missed.GetProperty("states").GetProperty(id).Is("up"));
        Assert.False(missed.GetProperty("states").GetProperty(id).Is("down"));
        Assert.True(late.GetProperty("states").GetProperty(id).Is("up")); // asked again, not shown red from the clock
        Assert.False(late.GetProperty("states").GetProperty(id).Is("down"));
    }

    [Fact]
    public async Task The_states_say_when_the_last_check_ran_and_when_the_next_is_due_and_Check_now_waits_5_seconds()
    {
        var links = App.Services.GetRequiredService<Links>();

        // port 9 refuses at once, so it's tried again sooner
        links.Save(null, new LinkForm("Refuses", "http://127.0.0.1:9", null, null, null, null), new LinkSaver("test"));

        var first = await links.States(CancellationToken.None);
        App.Clock.Advance(TimeSpan.FromSeconds(3));
        var tooSoon = await links.CheckNow(CancellationToken.None);
        App.Clock.Advance(TimeSpan.FromSeconds(3));
        var now = await links.CheckNow(CancellationToken.None);

        Assert.NotNull(first.Checked);
        Assert.True(first.Took >= 0);
        Assert.Equal(first.Checked!.Value.AddSeconds(10), first.Due);
        Assert.Equal(first.Checked, tooSoon.Checked);
        Assert.Equal(first.Checked.Value.AddSeconds(6), now.Checked);
    }

    [Fact]
    public async Task A_test_address_is_read_as_a_test_site_and_its_link_goes_after_30_seconds()
    {
        var links = App.Services.GetRequiredService<Links>();

        var up = await DevTools.Look("https://up-07.rabbidlab.test", CancellationToken.None);
        var down = await DevTools.Look("down-03.rabbidlab.test", CancellationToken.None);
        var (test, _) = links.Save(
            null,
            new LinkForm("Test 07", "https://up-07.rabbidlab.test", null, null, null, null),
            new LinkSaver("test", Testing: true));
        var (gone, _) = links.Save(
            null,
            new LinkForm("Down", "https://down-03.rabbidlab.test", null, null, null, null),
            new LinkSaver("test", Testing: true));
        var (plain, _) = links.Save(
            null,
            new LinkForm("Plain", "https://up-08.rabbidlab.test", null, null, null, null),
            new LinkSaver("test"));
        var states = (await links.States(CancellationToken.None)).States;
        App.Clock.Advance(TimeSpan.FromSeconds(31));
        var left = links.All().Select(l => l.Name).ToList();

        Assert.Equal("Test 07", up.Name);
        Assert.StartsWith("data:image/svg+xml", up.Icon);
        Assert.NotNull(down.Problem);
        Assert.True(states[test!.Id].Up);
        Assert.True(states[gone!.Id].Down);
        Assert.Null(plain!.Expires); // without Developer tools on, it's an ordinary link
        Assert.Equal(["Plain"], left);
    }
}
