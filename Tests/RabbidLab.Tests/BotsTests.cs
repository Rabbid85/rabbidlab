using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RabbidLab.Server;
using Xunit;

namespace RabbidLab.Tests;

/// <summary>A pretend Discord: two servers, and what the bots were asked to do in them.</summary>
public sealed class FakeBotPlatform : IBotPlatform
{
    public const string Good = "good-token";
    public const string Homeless = "new-bot-token-as-long-as-a-real-one-from-discord";

    /// <summary>Whether the new bot was added to Contoso in Discord.</summary>
    public bool Joined { get; set; }

    public string Id => Bots.Discord;
    public string Name => "Discord";
    public IReadOnlyList<string> Can => Bots.Features;

    public List<FakeBotLine> Opened { get; } = [];

    /// <summary>What signing in says: null to work, or why the token was refused.</summary>
    public string? Refuses { get; set; }

    public FakeBotLine Line => Opened[^1];

    public Task<BotFound> Check(string token, CancellationToken stop) => token switch
    {
        Good => Task.FromResult(new BotFound("LabBot", [new BotServer("1", "Contoso", [new BotPlace("10", "general"), new BotPlace("11", "alerts")]), new BotServer("2", "Contoso Test", [new BotPlace("20", "general")])], "https://example.com/add")),
        Homeless => Task.FromResult(new BotFound("NewBot", Joined ? [new BotServer("1", "Contoso", [new BotPlace("10", "general")])] : [], "https://example.com/add")),
        _ => throw new BotProblem("Discord did not accept this token."),
    };

    public IBotLine Open(string bot, string token, Bots bots)
    {
        var line = new FakeBotLine(token, Refuses);
        Opened.Add(line);
        return line;
    }
}

public sealed class FakeBotLine(string token, string? refuses) : IBotLine
{
    private int made = 100;

    public string Token => token;
    public bool Online { get; set; }
    public string? Problem { get; private set; }
    public bool Closed { get; private set; }
    public List<string> Did { get; } = [];

    /// <summary>Everything posted, by channel.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<(string Channel, BotMessage Message)> Posts { get; } = new();

    public Task Start(CancellationToken stop)
    {
        Problem = refuses;
        Online = refuses is null;
        return refuses is null ? Task.CompletedTask : throw new BotProblem(refuses);
    }

    public IReadOnlyList<BotChannel> Channels() => [new("10", "general", "", "everyone", null), new("11", "alerts", "", "everyone", null), new("12", "staff", "", "some", "The bot cannot post there."), .. Names.LastOrDefault(n => n is not null) is { } name ? new BotChannel[] { new("13", name, "", "everyone", null) } : []];

    public Task<IReadOnlyList<BotMember>> Members() => Task.FromResult<IReadOnlyList<BotMember>>([new("5", "Alex", "alex", ["Member"], null, false, null, null)]);

    public IReadOnlyList<BotRole> Roles() => [new("70", "Officers"), new("71", "Member")];

    /// <summary>Why nothing can be posted, or null when it can.</summary>
    public string? CannotPost { get; set; }

    public Task<string> Post(string channel, BotMessage message)
    {
        if (CannotPost is not null)
        {
            throw new BotProblem(CannotPost);
        }
        Posts.Enqueue((channel, message));
        return Task.FromResult($"{++made}");
    }

    public Task Edit(string channel, string post, BotMessage message) => Do($"edit {channel}/{post}: {message.Text}");

    public Task Delete(string channel, string post) => Do($"delete {channel}/{post}");

    public Task<string> NewChannel(string name, string by)
    {
        Did.Add($"channel {name}");
        return Task.FromResult("13");
    }

    public Task SaveRules(string channel, string text, bool agree, string by) => Do($"rules {channel} {agree}: {text}");

    public Task StopAgreeing(string by) => Do("stop agreeing");

    public Task<(string Channel, string Post)> ShowTrap(BotTrap trap, string? name, string by)
    {
        Did.Add($"trap {trap.Channel ?? "new"} {trap.Act}{(name is null ? "" : " named")}");
        Names.Add(name);
        return Task.FromResult((trap.Channel ?? "13", trap.Post ?? $"{++made}"));
    }

    /// <summary>The names the honeypot's channel was given.</summary>
    public List<string?> Names { get; } = [];

    public Task SetCommands() => Do("commands");

    /// <summary>How the server greets people by itself: in general, joins and boosts.</summary>
    public BotNative Greeting { get; set; } = new("10", true, true);

    public BotNative Native() => Greeting;

    public Task SetNative(BotNative wanted, string by)
    {
        Greeting = wanted;
        return Task.CompletedTask;
    }

    public int MemberCount() => 4;

    public string? NoAuditLog { get; set; }

    public string? CannotTellKicks() => NoAuditLog;

    public string Typers(string channel) => channel == "10" ? BotWelcome.Everyone : BotWelcome.Admins;

    public Task SetTypers(string channel, string typers, string by) => Do($"typers {channel} {typers}");

    public Task<string> NewWelcomeChannel(string by)
    {
        Names.Add("new-members");
        return Task.FromResult("13");
    }

    public Task<string> NewLogChannel(string by)
    {
        Names.Add("bot-logs");
        return Task.FromResult("13");
    }

    public Task<string> Act(string member, BotAct act, string by)
    {
        Did.Add($"{act.What} {member}");
        return Task.FromResult($"{act.What} {member}");
    }

    private Task Do(string what)
    {
        Did.Add(what);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        (Online, Closed) = (false, true);
        return ValueTask.CompletedTask;
    }
}

/// <summary>A pretend Slack and Teams: what was sent to each, and what they answer.</summary>
public sealed class FakeBotWeb : HttpMessageHandler
{
    public const string Token = "xoxb-made-up";

    public System.Collections.Concurrent.ConcurrentQueue<(string Url, string Body)> Asked { get; } = new();

    /// <summary>What Slack answers instead, by method.</summary>
    public Dictionary<string, string> Slack { get; } = [];

    public HttpStatusCode Teams { get; set; } = HttpStatusCode.Accepted;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        var url = request.RequestUri!.ToString();
        Asked.Enqueue((url, await request.Content!.ReadAsStringAsync(stop)));
        if (request.RequestUri.Host != "slack.com")
        {
            return new HttpResponseMessage(Teams);
        }
        var method = url[(url.LastIndexOf('/') + 1)..];
        var says = request.Headers.Authorization?.Parameter != Token ? """{"ok":false,"error":"invalid_auth"}""" : Slack.GetValueOrDefault(method) ?? method switch
        {
            "auth.test" => """{"ok":true,"team":"Contoso","team_id":"T1","user":"labbot"}""",
            "conversations.list" => """{"ok":true,"channels":[{"id":"C1","name":"general","is_member":true,"is_private":false},{"id":"C2","name":"sales","is_member":false,"is_private":false}],"response_metadata":{"next_cursor":""}}""",
            _ => """{"ok":true,"channel":"C1","ts":"15.01"}""",
        };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(says, System.Text.Encoding.UTF8, "application/json") };
    }
}

public sealed class BotsTests : IDisposable
{
    private readonly string data = Path.Combine(Path.GetTempPath(), "rabbidlab-tests-" + Guid.NewGuid().ToString("N"));
    private readonly TestApp app;

    public BotsTests()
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

    private Bots Store => app.Services.GetRequiredService<Bots>();

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Refused(HttpResponseMessage r, string says)
    {
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains(says, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    private static async Task<string> Add(HttpClient admin, object? tell = null) =>
        (await Json(await admin.PostAsJsonAsync("/api/bots", new { token = FakeBotPlatform.Good, server = "1", tell }))).GetProperty("id").GetString()!;

    [Fact]
    public async Task A_bot_is_added_from_its_token_and_the_token_never_comes_back()
    {
        var admin = await app.SignedIn();
        await Refused(await admin.PostAsJsonAsync("/api/bots/check", new { platform = "discord", token = "wrong" }), "did not accept");
        await Refused(await admin.PostAsJsonAsync("/api/bots", new { token = FakeBotPlatform.Homeless }), "not in a server yet");
        Assert.Equal(2, (await Json(await admin.PostAsJsonAsync("/api/bots/check", new { platform = "discord", token = $" {FakeBotPlatform.Good} " }))).GetProperty("servers").GetArrayLength());

        // A channel of another server, and an event there is none of, are left out.
        var id = await Add(admin, new Dictionary<string, string> { [Bots.JobDone] = "11", [Bots.Alert] = "20", ["nothing"] = "10" });
        Assert.Equal([Bots.JobDone], Store.Get(id).Tell.Keys);
        Assert.Equal(FakeBotPlatform.Good, app.BotPlatform.Line.Token);

        var list = await admin.GetStringAsync("/api/bots");
        var one = await admin.GetStringAsync($"/api/bots/{id}");
        Assert.Contains("\"state\":\"online\"", list);
        Assert.DoesNotContain("oken", list + one);
        Assert.DoesNotContain(FakeBotPlatform.Good, await File.ReadAllTextAsync(Path.Combine(data, "bots.json")));

        await Refused(await admin.PostAsJsonAsync("/api/bots", new { token = FakeBotPlatform.Good }), "already in the list");
    }

    [Fact]
    public async Task A_new_bot_is_added_once_it_joins_and_works_next_to_another_bot_in_the_same_server()
    {
        var admin = await app.SignedIn();
        var first = await Add(admin);
        var check = new { platform = "discord", token = FakeBotPlatform.Homeless };
        var before = await Json(await admin.PostAsJsonAsync("/api/bots/check", check));
        Assert.Equal(0, before.GetProperty("servers").GetArrayLength());
        Assert.StartsWith("https://", before.GetProperty("invite").GetString());

        app.BotPlatform.Joined = true;
        Assert.Equal("Contoso", (await Json(await admin.PostAsJsonAsync("/api/bots/check", check))).GetProperty("servers")[0].GetProperty("name").GetString());
        var second = (await Json(await admin.PostAsJsonAsync("/api/bots", new { token = FakeBotPlatform.Homeless, server = "1" }))).GetProperty("id").GetString()!;
        Assert.Equal([("LabBot", "1"), ("NewBot", "1")], Store.All().Select(b => (b.Name, b.Server)).Order());
        Assert.True(Store.Line(first).Online && Store.Line(second).Online);
    }

    [Fact]
    public async Task Adding_and_removing_need_confirm_and_nobody_signed_out_sees_the_bots()
    {
        var admin = await app.SignedIn(confirmed: false);
        Assert.NotEqual(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/bots", new { token = FakeBotPlatform.Good })).StatusCode);
        Assert.Empty(Store.All());
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Page().GetAsync("/api/bots")).StatusCode);

        await TestApp.Confirm(admin, "correct horse");
        var id = await Add(admin);
        await Json(await admin.PostAsync($"/api/bots/{id}/delete", null));
        Assert.Empty(Store.All());
        Assert.True(app.BotPlatform.Line.Closed);
    }

    [Fact]
    public async Task A_bot_stops_starts_and_restarts()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        async Task<string> State() => (await admin.GetFromJsonAsync<JsonElement>($"/api/bots/{id}")).GetProperty("state").GetString()!;

        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/power", new { on = false }));
        Assert.Equal("off", await State());
        Assert.True(app.BotPlatform.Line.Closed);
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/channels", new { name = "news" }), "stopped");
        await Store.ConnectAll(default);
        Assert.Single(app.BotPlatform.Opened);

        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/power", new { on = true }));
        Assert.Equal("online", await State());
        await Json(await admin.PostAsync($"/api/bots/{id}/restart", null));
        Assert.Equal(3, app.BotPlatform.Opened.Count);
        Assert.Equal("online", await State());
    }

    [Fact]
    public async Task A_refused_sign_in_says_why_until_a_new_token_is_given()
    {
        var admin = await app.SignedIn();
        app.BotPlatform.Refuses = "Discord did not accept this token.";
        var id = await Add(admin);
        var seen = await admin.GetFromJsonAsync<JsonElement>($"/api/bots/{id}");
        Assert.Equal(("failed", "Discord did not accept this token."), (seen.GetProperty("state").GetString(), seen.GetProperty("problem").GetString()));
        await Store.ConnectAll(default);
        Assert.Single(app.BotPlatform.Opened);

        app.BotPlatform.Refuses = null;
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/token", new { token = FakeBotPlatform.Homeless }), "not in Contoso");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/token", new { token = FakeBotPlatform.Good }));
        Assert.True(app.BotPlatform.Line.Online);
    }

    [Fact]
    public async Task News_goes_to_the_channel_picked_for_it()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        var done = new BotNews(Bots.JobDone, new BotMessage("Job completed: Nightly", "It ran on 2 computers.", "ok"));
        await Store.Tell(done);
        Assert.Empty(app.BotPlatform.Line.Posts);

        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/tell", new { @event = Bots.JobDone, channel = "12" }), "cannot post there");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/tell", new { @event = Bots.JobDone, channel = "11" }));
        await Store.Tell(done);
        await Store.Tell(done with { Event = Bots.JobFailed });
        Assert.Equal(("11", done.Message), Assert.Single(app.BotPlatform.Line.Posts));

        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.Notify, on = false }));
        await Store.Tell(done);
        Assert.Single(app.BotPlatform.Line.Posts);
    }

    private static async Task Until(Func<bool> isSo)
    {
        for (var i = 0; i < 250 && !isSo(); i++)
        {
            await Task.Delay(20);
        }
        Assert.True(isSo());
    }

    private static object Told(string what, string channel) => new { @event = what, channel };

    [Fact]
    public async Task What_the_bot_does_is_posted_in_the_channel_picked_for_it()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        var line = app.BotPlatform.Line;
        var tell = $"/api/bots/{id}/tell";
        Store.Wrote(id, "Anthony", "Rules changed");

        await Json(await admin.PostAsJsonAsync(tell, Told(Bots.Own, "11")));
        Assert.Equal(6, Store.Get(id).Tell.Count);
        await Until(() => line.Posts.Count == 1);
        Assert.Equal(("11", "Everything the bot does: posted in #alerts"), (line.Posts.First().Channel, line.Posts.First().Message.Title));

        await Json(await admin.PostAsJsonAsync(tell, Told(Bots.Edited, "10")));
        Store.Wrote(id, "Sam", "Banned Taylor: Spam links", DiscordLine.OfModeration("Taylor", "was banned", "Sam", "Spam links", "bad"));
        await Until(() => line.Posts.Count == 3);
        Assert.Equal(["11", "10", "11"], line.Posts.Select(p => p.Channel));
        Assert.Equal(new BotMessage("Taylor was banned", "By Sam. Reason: Spam links", "bad"), line.Posts.Last().Message);
        Assert.Equal("Banned Taylor: Spam links", Store.Get(id).Log[0].Text);

        await Refused(await admin.PostAsJsonAsync(tell, Told(Bots.JobDone, Bots.NewChannel)), "Select what to post");
        await Refused(await admin.PostAsJsonAsync(tell, Told("nothing", "10")), "Select what to post");
        await Refused(await admin.PostAsJsonAsync(tell, Told(Bots.Own, "12")), "cannot post there");
        await Json(await admin.PostAsJsonAsync(tell, Told(Bots.Broken, Bots.NewChannel)));
        Assert.Equal("13", Store.Get(id).Tell[Bots.Broken]);
        await Json(await admin.PostAsJsonAsync(tell, Told(Bots.Own, "")));
        Assert.Empty(Store.Get(id).Tell);
    }

    [Fact]
    public async Task What_the_bot_did_while_it_was_connecting_is_posted_once_it_is_online()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin, new Dictionary<string, string> { [Bots.Edited] = "10" });
        app.BotPlatform.Line.Online = false;
        Store.Wrote(id, "Anthony", "Bot restarted");
        await Task.Delay(200);
        Assert.Empty(app.BotPlatform.Line.Posts);
        app.BotPlatform.Line.Online = true;
        await Until(() => app.BotPlatform.Line.Posts.Count == 1);
        Assert.Equal("Bot restarted", app.BotPlatform.Line.Posts.First().Message.Title);
    }

    [Fact]
    public async Task A_channel_that_cannot_be_posted_in_is_said_once_and_never_goes_round()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin, new Dictionary<string, string> { [Bots.JobDone] = "10", [Bots.Broken] = "11", [Bots.Edited] = "11" });
        app.BotPlatform.Line.CannotPost = "That channel no longer exists.";
        Store.Wrote(id, "Anthony", "Rules changed");
        await Until(() => Store.Get(id).Log.Count == 3);
        await Store.Tell(new BotNews(Bots.JobDone, new BotMessage("Job completed: Nightly", "")));
        await Until(() => Store.Get(id).Log.Count == 5);
        await Task.Delay(300);
        Assert.Equal(5, Store.Get(id).Log.Count);
        Assert.Equal("Could not post “Rules changed”. That channel no longer exists.", Store.Get(id).Log[2].Text);
    }

    [Fact]
    public async Task A_Slack_bot_tells_only_what_it_does()
    {
        var admin = await app.SignedIn();
        var tell = new Dictionary<string, string> { [Bots.Trapped] = "C1", [Bots.Broken] = "C1" };
        var added = await Json(await admin.PostAsJsonAsync("/api/bots", new { platform = "slack", token = FakeBotWeb.Token, tell }));
        var id = added.GetProperty("id").GetString()!;
        Assert.Equal([Bots.Broken], Store.Get(id).Tell.Keys);
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/tell", Told(Bots.Own, "C1")));
        Assert.Equal([Bots.Edited, Bots.Broken], Store.Get(id).Tell.Keys.Order());
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/tell", Told(Bots.Own, Bots.NewChannel)), "Only a Discord bot");
    }

    [Fact]
    public void A_name_someone_chose_never_becomes_a_link_in_the_channel()
    {
        var said = DiscordLine.OfModeration("[Free](https://bad.example)", "was banned", "Sam", null, "bad").Message;
        Assert.DoesNotContain("https://", said.Title);
        Assert.Equal("By Sam.", said.Text);
    }

    [Fact]
    public async Task What_happens_in_Rabbid_Lab_reaches_the_bot()
    {
        var admin = await app.SignedIn();
        await Add(admin, new Dictionary<string, string> { [Bots.PcWaiting] = "10" });
        (await admin.PostAsJsonAsync("/api/clients/settings", new { approve = true })).EnsureSuccessStatusCode();
        (await app.CreateClient().PostAsJsonAsync("/api/clients/join", new { computer = "PC-01", os = "Windows 11 Pro", version = "1.1.564" })).EnsureSuccessStatusCode();
        for (var i = 0; i < 250 && app.BotPlatform.Line.Posts.IsEmpty; i++)
        {
            await Task.Delay(20);
        }
        var (channel, said) = Assert.Single(app.BotPlatform.Line.Posts);
        Assert.Equal("10", channel);
        Assert.Contains("PC-01", said.Text);
    }

    [Fact]
    public async Task Posts_are_written_changed_and_deleted()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/posts", new { channel = "10", title = "Hi", text = " " }), "Write the text");
        var post = (await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/posts", new { channel = "10", title = "Hi", text = "Hello" }))).GetProperty("id").GetString()!;
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/posts", new { post, channel = "11", title = "Hi", text = "Hello again" }));
        Assert.Equal("Hello again", Assert.Single(Store.Get(id).Posts).Text);
        await Json(await admin.PostAsync($"/api/bots/{id}/posts/{post}/delete", null));
        Assert.Empty(Store.Get(id).Posts);
        // It is changed where it was posted, whatever channel the form says.
        Assert.Equal([$"edit 10/{post}: Hello again", $"delete 10/{post}"], app.BotPlatform.Line.Did);
    }

    [Fact]
    public async Task Turning_rules_off_opens_the_server_again()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        Store.Change(id, b => { b.Rules.Agree = true; b.Rules.Channel = "10"; b.Features.Add(Bots.RulesFeature); });
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "10", act = "ban", hours = 24 }), "The rules are in that channel");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.RulesFeature, on = false }));
        Assert.Equal(["stop agreeing"], app.BotPlatform.Line.Did);
        Assert.DoesNotContain(Bots.RulesFeature, Store.Get(id).Features);
    }

    [Fact]
    public async Task Welcome_starts_as_the_server_greets_people_now()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        app.BotPlatform.Line.Greeting = new BotNative("11", true, false);
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome/leave", new { on = true, by = "bot" }), "Select a channel");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.WelcomeFeature, on = true }));

        Assert.Equal(new BotNative("11", true, false), app.BotPlatform.Line.Greeting);
        var welcome = Store.Get(id).Welcome;
        Assert.Equal(("11", BotWelcome.Admins), (welcome.Channel, welcome.Typers));
        Assert.True(welcome.Of(BotWelcome.Join) is { On: true, By: BotGreeting.Discord });
        Assert.Equal(4, (await admin.GetFromJsonAsync<JsonElement>($"/api/bots/{id}")).GetProperty("welcome").GetProperty("members").GetInt32());
        Assert.All(BotWelcome.Kinds.Skip(1), kind => Assert.False(welcome.Of(kind).On));
        Assert.DoesNotContain(BotWelcome.Kinds, kind => DiscordLine.Greets(Store.Get(id), kind));
    }

    [Fact]
    public async Task Nobody_is_announced_twice()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        var line = app.BotPlatform.Line;
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.WelcomeFeature, on = true }));

        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome/join", new { on = true, by = "bot", channel = "11" }));
        Assert.Equal(new BotNative("10", false, true), line.Greeting);
        Assert.True(DiscordLine.Greets(Store.Get(id), BotWelcome.Join));
        Assert.Equal("11", Store.Get(id).Welcome.Of(BotWelcome.Join).Channel);

        // With Welcome off, Discord greets people again. Turned on, the bot does.
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.WelcomeFeature, on = false }));
        Assert.True(line.Greeting.Joins);
        Assert.False(DiscordLine.Greets(Store.Get(id), BotWelcome.Join));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.WelcomeFeature, on = true }));
        Assert.False(line.Greeting.Joins);

        // Discord posts its own in the channel of them all.
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome/join", new { on = true, by = "discord", channel = "11" }));
        Assert.Equal(new BotNative("10", true, true), line.Greeting);
        Assert.Null(Store.Get(id).Welcome.Of(BotWelcome.Join).Channel);
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome", new { channel = "11" }));
        Assert.Equal(new BotNative("11", true, true), line.Greeting);
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome/join", new { on = false, by = "discord" }));
        Assert.Equal(new BotNative("11", false, true), line.Greeting);
    }

    [Fact]
    public async Task Welcome_messages_are_checked_before_they_are_saved()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        var line = app.BotPlatform.Line;
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.WelcomeFeature, on = true }));
        var leave = $"/api/bots/{id}/welcome/leave";

        await Refused(await admin.PostAsJsonAsync(leave, new { on = true, by = "discord" }), "who writes it");
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome/dance", new { on = true, by = "bot" }), "which message");
        await Refused(await admin.PostAsJsonAsync(leave, new { on = true, by = "you", text = " " }), "Write the message");
        await Refused(await admin.PostAsJsonAsync(leave, new { on = true, by = "you", text = new string('a', 1501) }), "1,500");
        await Refused(await admin.PostAsJsonAsync(leave, new { on = true, by = "bot", channel = "12" }), "cannot post there");
        line.NoAuditLog = "The bot needs the View Audit Log permission.";
        await Refused(await admin.PostAsJsonAsync(leave, new { on = true, by = "bot" }), "View Audit Log");
        Assert.False(Store.Get(id).Welcome.Of(BotWelcome.Leave).On);

        line.NoAuditLog = null;
        await Json(await admin.PostAsJsonAsync(leave, new { on = true, by = "you", text = " Bye, {member}. " }));
        Assert.Equal("Bye, {member}.", Store.Get(id).Welcome.Of(BotWelcome.Leave).Text);

        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome", new { typers = "nobody" }), "who can type");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome", new { typers = "admins" }));
        Assert.Contains("typers 10 admins", line.Did);
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/welcome", new { channel = "new" }));
        Assert.Equal(("13", BotWelcome.Admins), (Store.Get(id).Welcome.Channel, Store.Get(id).Welcome.Typers));
    }

    [Fact]
    public void A_welcome_message_has_the_name_the_server_and_the_number()
    {
        Assert.Equal("Hi Riley, you are 6 in Contoso.", WelcomeWords.Fill("Hi {member}, you are {number} in {server}.", "Riley", "Contoso", 6));
        Assert.Equal("Hi {server}", WelcomeWords.Fill("Hi {member}", "{server}", "Contoso", 6));
        Assert.All(BotWelcome.Kinds, kind => Assert.NotEqual(WelcomeWords.First(kind), WelcomeWords.Pick(kind, WelcomeWords.First(kind))));
    }

    [Theory]
    [InlineData(BotWelcome.Admins, true, false)]
    [InlineData(BotWelcome.Staff, true, true)]
    public void Only_the_right_roles_type_in_the_welcome_channel(string typers, bool admin, bool moderator)
    {
        // A role that can ban counts as admin, without Discord's own Administrator permission.
        Assert.Equal(admin, DiscordLine.CanType(typers, new Discord.GuildPermissions(banMembers: true)));
        Assert.Equal(moderator, DiscordLine.CanType(typers, new Discord.GuildPermissions(kickMembers: true)));
        Assert.False(DiscordLine.CanType(typers, new Discord.GuildPermissions(sendMessages: true)));
    }

    [Fact]
    public async Task The_honeypot_and_the_commands_are_kept_and_given_to_Discord()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "11", act = "shout", hours = 24 }), "Select what happens");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "11", act = "kick", hours = 1 }));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "11", act = "kick", hours = 168 }));
        Assert.Equal(("11", "kick", 168), (Store.Get(id).Trap.Channel, Store.Get(id).Trap.Act, Store.Get(id).Trap.Hours));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/commands", new { command = "ban", on = false }));
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/commands", new { command = "nuke", on = false }), "Select a command");
        Assert.Equal(["ban"], Store.Get(id).CommandsOff);
        Assert.Equal(["trap 11 kick", "commands"], app.BotPlatform.Line.Did);

        // A stopped bot keeps its commands as they were.
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/power", new { on = false }));
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/commands", new { command = "kick", on = false }), "stopped");
        Assert.Equal(["ban"], Store.Get(id).CommandsOff);
    }

    [Fact]
    public async Task The_honeypot_gets_its_own_channel_and_changes_its_message_and_its_name_when_each_is_due()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/trap/change", new { what = "name" }), "Select a channel for the honeypot first");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.TrapFeature, on = true }));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "new", act = "ban", hours = 24 }));
        var line = app.BotPlatform.Line;
        var first = Store.Get(id).Trap;
        Assert.Equal("13", first.Channel);
        Assert.NotNull(first.Post);
        Assert.Contains(line.Names[0], TrapWords.Names);

        // The message every day and the name every week, neither before its time.
        await Store.ChangeTraps();
        Assert.Equal(["trap new ban named"], line.Did);
        Store.Change(id, b => b.Trap.Words.Since = b.Trap.Words.Since.AddDays(-1));
        await Store.ChangeTraps();
        await Store.ChangeTraps();
        Assert.Equal("trap 13 ban", line.Did[1]);
        Assert.Equal(2, line.Did.Count);
        Assert.NotEqual(first.Title, Store.Get(id).Trap.Title);
        Store.Change(id, b => b.Trap.Name.Since = b.Trap.Name.Since.AddDays(-7));
        await Store.ChangeTraps();
        Assert.Equal("trap 13 ban named", line.Did[2]);
        Assert.NotEqual(line.Names[0], line.Names[2]);
        Assert.Equal((first.Channel, first.Post), (Store.Get(id).Trap.Channel, Store.Get(id).Trap.Post));

        // Moved to a channel that exists: it keeps its name, and the old warning goes.
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "11", act = "ban", hours = 24 }));
        Assert.Equal(["trap 11 ban", $"delete 13/{first.Post}"], line.Did[3..]);

        // How long back messages are deleted says nothing in Discord.
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "", act = "ban", hours = 168 }));
        Assert.Equal(("11", 168, 5), (Store.Get(id).Trap.Channel, Store.Get(id).Trap.Hours, line.Did.Count));
    }

    [Fact]
    public async Task Your_own_honeypot_message_and_name_stay_until_the_bot_has_them_again()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.TrapFeature, on = true }));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "new", act = "ban", hours = 24 }));
        var line = app.BotPlatform.Line;
        Task<HttpResponseMessage> Words(string? title, string? text, bool own = true, string at = "03:00") => admin.PostAsJsonAsync($"/api/bots/{id}/trap/words", new { own, often = "day", at, title, text });
        Task<HttpResponseMessage> Name(string? name, bool own = true) => admin.PostAsJsonAsync($"/api/bots/{id}/trap/name", new { own, often = "month", date = 15, at = "18:30", name });

        // You, before anything is typed: what is in Discord stays.
        var shown = Store.Get(id).Trap;
        await Json(await Words(null, null));
        await Json(await Name(null));
        Assert.Equal((true, true, shown.Title), (Store.Get(id).Trap.Words.Own, Store.Get(id).Trap.Name.Own, Store.Get(id).Trap.Title));
        Assert.Single(line.Did);

        await Refused(await Words(" ", "Text"), "Write a title and a text");
        await Refused(await Words("Title", new string('x', 2001)), "200 characters");
        await Refused(await Words("Title", "Text", at: "25:00"), "Select how often");
        await Refused(await Name("Two words"), "small letters");
        await Json(await Words("Not here", "You get **banned**.\r\n*Really.*"));
        await Json(await Name("nope"));
        var mine = Store.Get(id).Trap;
        Assert.Equal(("Not here", "You get **banned**.\n*Really.*"), (mine.Title, mine.Text));
        Assert.Equal(["trap new ban named", "trap 13 ban", "trap 13 ban named"], line.Did);
        Assert.Equal("nope", line.Names[^1]);

        // Neither time nor a kick changes a word of it, and a new channel gets the same name.
        Store.Change(id, b => b.Trap.Words.Since = b.Trap.Name.Since = b.Trap.Name.Since.AddDays(-40));
        await Store.ChangeTraps();
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "", act = "kick", hours = 24 }));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "new", act = "kick", hours = 24 }));
        Assert.Equal((mine.Title, mine.Text), (Store.Get(id).Trap.Title, Store.Get(id).Trap.Text));
        Assert.Equal(["trap 13 kick", "trap new kick named"], line.Did[3..5]);
        Assert.Equal("nope", line.Names[^1]);

        await Json(await Words(null, null, own: false));
        Assert.Equal(mine.Title, Store.Get(id).Trap.Title);
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap/change", new { what = "words" }));
        Assert.NotEqual(mine.Text, Store.Get(id).Trap.Text);
        Assert.DoesNotContain("banned", Store.Get(id).Trap.Text);
    }

    [Fact]
    public async Task A_honeypot_warning_from_an_older_version_is_posted_again_once()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.TrapFeature, on = true }));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "11", act = "ban", hours = 24 }));
        Store.Change(id, b => b.Trap.Look = 0);
        await Store.ChangeTraps();
        await Store.ChangeTraps();
        Assert.Equal(["trap 11 ban", "trap 11 ban"], app.BotPlatform.Line.Did);
    }

    [Theory]
    [InlineData(1, false, "day", false, false)]
    [InlineData(7, true, "week", true, false)]
    [InlineData(0, false, "day", true, true)]
    public void A_honeypot_from_before_two_schedules_keeps_its_days_and_its_own_message(int days, bool own, string often, bool wordsOwn, bool nameOwn)
    {
        var since = new DateTime(2026, 12, 23, 14, 47, 0, DateTimeKind.Utc);
        var saved = $$"""{"channel":"13","act":"kick","title":"Mine","text":"Words","own":{{(own ? "true" : "false")}},"days":{{days}},"changed":"{{since:O}}"}""";
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var trap = JsonSerializer.Deserialize<BotTrap>(saved, web)!;

        Assert.Equal((wordsOwn, nameOwn, "Mine", "kick"), (trap.Words.Own, trap.Name.Own, trap.Title, trap.Act));
        Assert.Equal((often, often), (trap.Words.Often, trap.Name.Often));
        // Due when it would have been: that many days later, to the half hour.
        Assert.Equal(days == 0 ? 1 : days, (int) Math.Round((trap.Name.Next(since, TimeZoneInfo.Local) - since).TotalDays));

        var kept = JsonSerializer.Serialize(trap, web);
        Assert.DoesNotContain("\"days\"", kept);
        Assert.Equal(kept, JsonSerializer.Serialize(JsonSerializer.Deserialize<BotTrap>(kept, web), web));
    }

    [Theory]
    [InlineData("day", "2026-12-27T02:59", "2026-12-27T03:00")]
    [InlineData("day", "2026-12-27T03:00", "2026-12-28T03:00")]
    [InlineData("week", "2026-12-27T12:00", "2026-12-30T03:00")]
    [InlineData("month", "2026-12-27T12:00", "2027-01-15T03:00")]
    public void The_honeypots_next_change_is_the_first_after_now(string often, string after, string next)
    {
        var turn = new TrapTurn { Often = often, On = DayOfWeek.Wednesday, Date = 15 };
        var zone = TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(-5), "east", "east");
        DateTime Utc(string local) => TimeZoneInfo.ConvertTimeToUtc(DateTime.Parse(local, System.Globalization.CultureInfo.InvariantCulture), zone);
        Assert.Equal(Utc(next), turn.Next(Utc(after), zone));
    }

    [Fact]
    public async Task Members_and_roles_on_the_list_are_left_alone()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        var read = await Json(await admin.GetAsync($"/api/bots/{id}/members"));
        Assert.Equal("Officers", read.GetProperty("roles")[0].GetProperty("name").GetString());
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/trap/spared", new { spared = new[] { new { id = "everyone", name = "Everyone", role = true } } }), "Select a member or a role");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap/spared", new { spared = new[] { new { id = "70", name = "Officers", role = true }, new { id = "5", name = "Alex", role = false } } }));

        var trap = Store.Get(id).Trap;
        Assert.True(DiscordLine.IsSpared(trap, 5, []));
        Assert.True(DiscordLine.IsSpared(trap, 6, [71, 70]));
        Assert.False(DiscordLine.IsSpared(trap, 6, [71]));
        Assert.False(DiscordLine.IsSpared(trap, 70, [5])); // a role's number is not a member's
    }

    [Fact]
    public void The_honeypot_shows_the_bots_own_picture()
    {
        var warning = DiscordLine.Warning(new BotTrap { Title = "Do not post", Text = "Banned" }, "https://cdn.discordapp.com/avatars/1/a.png");
        var picture = warning.Components.OfType<Discord.ContainerComponent>().Single().Components.OfType<Discord.SectionComponent>().Single().Accessory as Discord.ThumbnailComponent;

        Assert.Equal("https://cdn.discordapp.com/avatars/1/a.png", picture!.Media.Url);
    }

    [Fact]
    public void A_honeypot_warning_says_what_happens_and_never_repeats()
    {
        var last = "";
        for (var i = 0; i < 300; i++)
        {
            var (title, text) = TrapWords.Warning(i % 2 == 0 ? BotTrap.Ban : BotTrap.Kick, last);
            Assert.NotEqual(last, title);
            Assert.Contains(i % 2 == 0 ? "ban" : "kick", text);
            Assert.DoesNotContain(i % 2 == 0 ? "kick" : "banned", text);
            Assert.DoesNotContain("{", title + text);
            last = title;
        }
        Assert.All(TrapWords.Names, n => Assert.Matches("^[a-z-]{1,100}$", n));
        Assert.DoesNotContain(TrapWords.Name(TrapWords.Names[1..]), TrapWords.Names[1..]);
    }

    [Fact]
    public async Task A_Slack_bot_posts_where_it_was_invited_and_does_only_what_Slack_can()
    {
        var admin = await app.SignedIn();
        await Refused(await admin.PostAsJsonAsync("/api/bots/check", new { platform = "slack", token = "xapp-wrong-kind" }), "starts with xoxb-");
        await Refused(await admin.PostAsJsonAsync("/api/bots/check", new { platform = "slack", token = "xoxb-old" }), "does not accept this token");
        var id = (await Json(await admin.PostAsJsonAsync("/api/bots", new { platform = "slack", token = FakeBotWeb.Token, tell = new Dictionary<string, string> { [Bots.JobFailed] = "C1", [Bots.JobDone] = "C2" } }))).GetProperty("id").GetString()!;
        var bot = Store.Get(id);
        Assert.Equal(("labbot", "Contoso"), (bot.Name, bot.ServerName));
        Assert.Equal([Bots.JobFailed], bot.Tell.Keys); // it is not in #sales
        await Store.Tell(new BotNews(Bots.JobFailed, new BotMessage("Job failed: <!channel>", "No access.", "bad")));
        Assert.Contains("chat.postMessage", app.BotWeb.Asked.Last().Url);
        Assert.Contains("C1", app.BotWeb.Asked.Last().Body);
        Assert.DoesNotContain("<!channel>", System.Text.RegularExpressions.Regex.Unescape(app.BotWeb.Asked.Last().Body));

        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/feature", new { feature = Bots.TrapFeature, on = true }), "Slack bot cannot do this");
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/members/5", new { what = "ban" }), "Only a Discord bot");
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/posts", new { channel = "C2", title = "Hi", text = "Hello" }), "Invite it there");
        var post = (await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/posts", new { channel = "C1", title = "Hi", text = "Hello" }))).GetProperty("id").GetString()!;
        Assert.Equal("15.01", post);
        app.BotWeb.Slack["chat.delete"] = """{"ok":false,"error":"message_not_found"}""";
        await Json(await admin.PostAsync($"/api/bots/{id}/posts/{post}/delete", null));
        Assert.Empty(Store.Get(id).Posts);

        // A token that stops working is said on the page.
        app.BotWeb.Slack["chat.postMessage"] = """{"ok":false,"error":"token_revoked"}""";
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/posts", new { channel = "C1", title = "Hi", text = "Hello" }), "does not accept this token");
        Assert.Equal("failed", Store.StateOf(Store.Get(id)).State);
    }

    [Fact]
    public async Task A_Teams_bot_posts_through_the_address_of_each_channel_and_never_shows_it()
    {
        const string hook = "https://contoso.example/hook?sig=abc123";
        var admin = await app.SignedIn();
        await Refused(await admin.PostAsJsonAsync("/api/bots", new { platform = "teams", name = "Teams", hooks = Array.Empty<object>() }), "Add a channel");
        await Refused(await admin.PostAsJsonAsync("/api/bots", new { platform = "teams", name = "Teams", hooks = new[] { new { name = "IT", url = "http://contoso.example/hook" } } }), "https://");
        app.BotWeb.Teams = HttpStatusCode.Forbidden;
        await Refused(await admin.PostAsJsonAsync("/api/bots/test", new { platform = "teams", hooks = new[] { new { name = "IT", url = hook } } }), "HTTP 403");
        app.BotWeb.Teams = HttpStatusCode.Accepted;
        await Json(await admin.PostAsJsonAsync("/api/bots/test", new { platform = "teams", hooks = new[] { new { name = "IT", url = hook } } }));

        var id = (await Json(await admin.PostAsJsonAsync("/api/bots", new { platform = "teams", name = "Office", hooks = new[] { new { name = "IT", url = hook } }, tell = new Dictionary<string, string> { [Bots.Alert] = "IT" } }))).GetProperty("id").GetString()!;
        await Store.Tell(new BotNews(Bots.Alert, new BotMessage("FILE-01 is offline", "No answer.", "bad")));
        Assert.Equal(hook, app.BotWeb.Asked.Last().Url);
        Assert.Contains("AdaptiveCard", app.BotWeb.Asked.Last().Body);
        Assert.DoesNotContain("abc123", await admin.GetStringAsync("/api/bots") + await admin.GetStringAsync($"/api/bots/{id}") + await File.ReadAllTextAsync(Path.Combine(data, "bots.json")));

        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/hooks", new { name = "Office", url = hook + "2" }));
        Assert.Equal(2, Store.Line(id).Channels().Count);
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/hooks/delete", new { name = "IT" }));
        Assert.Equal("Office", Assert.Single(Store.Line(id).Channels()).Name);
        Assert.Empty(Store.Get(id).Tell);
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/hooks/delete", new { name = "Office" }), "Add a channel");
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/token", new { token = "x" }), "no token");
    }

    [Fact]
    public async Task A_bot_handed_over_on_the_server_is_added_and_its_token_is_taken_away()
    {
        await app.SignedIn();
        var folder = app.Services.GetRequiredService<DataFolder>();
        var activity = app.Services.GetRequiredService<ActivityLog>();
        var file = Path.Combine(data, "bot-add.json");
        foreach (var token in new[] { "wrong", FakeBotPlatform.Good })
        {
            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { Platform = "discord", Token = token }));
            await BotCommandLine.Take(folder, Store, activity, default);
            Assert.False(File.Exists(file));
        }
        Assert.Equal("LabBot", Assert.Single(Store.All()).Name);
        Assert.True(app.BotPlatform.Line.Online);
        await BotCommandLine.Take(folder, Store, activity, default);
        Assert.Single(Store.All());
    }

    [Fact]
    public void The_trap_catches_only_its_own_channel_while_it_is_on()
    {
        var bot = new Bot { Trap = new BotTrap { Channel = "7" } };
        Assert.False(DiscordLine.IsTrapped(bot, 7, null));
        bot.Features.Add(Bots.TrapFeature);
        Assert.True(DiscordLine.IsTrapped(bot, 7, null));
        Assert.True(DiscordLine.IsTrapped(bot, 8, 7));
        Assert.False(DiscordLine.IsTrapped(bot, 8, null));
        bot.Trap.Channel = null;
        Assert.False(DiscordLine.IsTrapped(bot, 0, null));
    }

    [Fact]
    public void A_command_needs_a_role_above_the_member()
    {
        Assert.Null(DiscordLine.Outranked(caller: 1, callerRank: 5, owner: 9, targetRank: 4));
        Assert.NotNull(DiscordLine.Outranked(caller: 1, callerRank: 5, owner: 9, targetRank: 5));
        Assert.Null(DiscordLine.Outranked(caller: 9, callerRank: 0, owner: 9, targetRank: 5));
    }

    [Fact]
    public void Rules_are_read_numbered_and_written_back()
    {
        var rules = BotRules.Read("1. Be kind\nNo insults.\n\n\nNo spam\n\n*Thanks for reading.*");
        Assert.Equal([new BotRule("Be kind", "No insults."), new BotRule("No spam", ""), new BotRule("", "*Thanks for reading.*")], rules);
        var numbered = BotRules.Numbered(rules).ToList();
        Assert.Equal(["1. Be kind", "2. No spam", ""], numbered.Select(r => r.Name));
        Assert.Equal("Be kind\nNo insults.\n\nNo spam\n\n*Thanks for reading.*", BotRules.Write(numbered));
        Assert.Null(BotRules.Problem(rules));
        Assert.NotNull(BotRules.Problem([]));
        Assert.Contains("too long for one post", BotRules.Problem([new BotRule("Long", new string('x', 4096))]));
        Assert.Equal("**1. Be kind**\nNo insults.\n\n**2. No spam**\n\n*Thanks for reading.*", BotRules.Post(rules));
        Assert.Equal(rules, BotRules.Read(BotRules.Post(rules)));
        Assert.Equal("Ask in <#10>, not #nowhere", BotRules.LinkChannels("Ask in #help, not #nowhere", new Dictionary<string, string> { ["help"] = "10" }));
        Assert.Equal("Ask in #help", BotRules.NameChannels("Ask in <#10>", c => c == "10" ? "help" : null));
    }

    [Fact]
    public void A_rule_keeps_its_formatting_and_its_name_is_plain()
    {
        var rules = BotRules.Read("## **Give us details**\nAdd these:\n- a picture\n- *the error*\n\n- first\n- *second*\n\n~~Old~~ name");
        Assert.Equal([new BotRule("Give us details", "Add these:\n- a picture\n- *the error*"), new BotRule("first", "- *second*"), new BotRule("Old name", "")], rules);
        Assert.Equal(rules, BotRules.Read(BotRules.Post(rules)));
    }

    [Fact]
    public void A_job_and_an_alert_say_how_they_ended()
    {
        var now = DateTime.UtcNow;
        var ok = BotsWorker.OfJob(new JobRun { State = JobRunner.Done, Of = 3, By = "admin", Started = now, Finished = now.AddMinutes(4) }, "Nightly");
        Assert.Equal((Bots.JobDone, "ok"), (ok.Event, ok.Message.Tone));
        Assert.Contains("4 min", ok.Message.Text);
        var bad = BotsWorker.OfJob(new JobRun { State = JobRunner.Failed, Problem = "No access.", By = "admin", Started = now }, "Nightly");
        Assert.Equal((Bots.JobFailed, "bad"), (bad.Event, bad.Message.Tone));
        Assert.Contains("No access.", bad.Message.Text);
    }
}
