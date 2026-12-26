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
    public const string Homeless = "no-server-token";

    public List<FakeBotLine> Opened { get; } = [];

    /// <summary>What signing in says: null to work, or why the token was refused.</summary>
    public string? Refuses { get; set; }

    public FakeBotLine Line => Opened[^1];

    public Task<BotFound> Check(string token, CancellationToken stop) => token switch
    {
        Good => Task.FromResult(new BotFound("LabBot", [new BotServer("1", "Contoso", [new BotPlace("10", "general"), new BotPlace("11", "alerts")]), new BotServer("2", "Contoso Test", [new BotPlace("20", "general")])], "https://example.com/add")),
        Homeless => Task.FromResult(new BotFound("NewBot", [], "https://example.com/add")),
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
    public bool Online { get; private set; }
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

    public IReadOnlyList<BotChannel> Channels() => [new("10", "general", "", "everyone", null), new("11", "alerts", "", "everyone", null), new("12", "staff", "", "some", "The bot cannot post there.")];

    public Task<IReadOnlyList<BotMember>> Members() => Task.FromResult<IReadOnlyList<BotMember>>([new("5", "Alex", "alex", ["Member"], null, false, null, null)]);

    public Task<string> Post(string channel, BotMessage message)
    {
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

    public Task WarnTrap(string channel, string act) => Do($"warn {channel} {act}");

    public Task SetCommands() => Do("commands");

    public Task Act(string member, BotAct act, string by) => Do($"{act.What} {member}");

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
        await Refused(await admin.PostAsJsonAsync("/api/bots/check", new { token = "wrong" }), "did not accept");
        await Refused(await admin.PostAsJsonAsync("/api/bots", new { token = FakeBotPlatform.Homeless }), "not in a server yet");
        Assert.Equal(2, (await Json(await admin.PostAsJsonAsync("/api/bots/check", new { token = $" {FakeBotPlatform.Good} " }))).GetProperty("servers").GetArrayLength());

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
    public async Task The_honeypot_and_the_commands_are_kept_and_given_to_Discord()
    {
        var admin = await app.SignedIn();
        var id = await Add(admin);
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "11", act = "shout", hours = 24 }), "Select a channel");
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "11", act = "kick", hours = 1 }));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/trap", new { channel = "11", act = "kick", hours = 168 }));
        Assert.Equal(("11", "kick", 168), (Store.Get(id).Trap.Channel, Store.Get(id).Trap.Act, Store.Get(id).Trap.Hours));
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/commands", new { command = "ban", on = false }));
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/commands", new { command = "nuke", on = false }), "Select a command");
        Assert.Equal(["ban"], Store.Get(id).CommandsOff);
        Assert.Equal(["warn 11 kick", "commands"], app.BotPlatform.Line.Did);

        // A stopped bot keeps its commands as they were.
        await Json(await admin.PostAsJsonAsync($"/api/bots/{id}/power", new { on = false }));
        await Refused(await admin.PostAsJsonAsync($"/api/bots/{id}/commands", new { command = "kick", on = false }), "stopped");
        Assert.Equal(["ban"], Store.Get(id).CommandsOff);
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
        Assert.Contains("Rule 1 is too long", BotRules.Problem([new BotRule("Long", new string('x', 1025))]));
        Assert.Equal("Ask in <#10>, not #nowhere", BotRules.LinkChannels("Ask in #help, not #nowhere", new Dictionary<string, string> { ["help"] = "10" }));
        Assert.Equal("Ask in #help", BotRules.NameChannels("Ask in <#10>", c => c == "10" ? "help" : null));
    }

    [Fact]
    public void A_workflow_is_told_about_once_when_the_last_computer_is_done()
    {
        var job = new DeviceJob { Workflow = "w1", Title = "New laptop", By = "admin", Targets = [new JobTarget { State = DeviceJobs.Done }, new JobTarget { State = DeviceJobs.Running }] };
        Assert.Null(BotsWorker.OfWorkflow(job));
        job.Targets[1].State = DeviceJobs.Done;
        Assert.Equal(Bots.FlowDone, BotsWorker.OfWorkflow(job)!.Event);
        job.Targets[1].State = DeviceJobs.Failed;
        Assert.Contains("1 of 2 computers", BotsWorker.OfWorkflow(job)!.Message.Text);
        job.Workflow = null;
        Assert.Null(BotsWorker.OfWorkflow(job));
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
