using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>A post a bot wrote from Rabbid Lab, kept so it can be edited.</summary>
public sealed class BotPost
{
    public string Id { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string By { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>The rules post, and whether new members have to agree before they see the other channels.</summary>
public sealed class BotRulesPost
{
    public string? Channel { get; set; }
    public string? Post { get; set; }

    /// <summary>The rules as they were typed.</summary>
    public string Text { get; set; } = "";
    public bool Agree { get; set; }

    /// <summary>The role agreeing gives.</summary>
    public string? Role { get; set; }

    /// <summary>Channels that named @everyone before Agree was turned on, to put back when it is turned off.</summary>
    public List<string> Opened { get; set; } = [];
}

/// <summary>The honeypot: a channel nobody should post in, and what happens to whoever does.</summary>
public sealed class BotTrap
{
    public string? Channel { get; set; }
    public string Act { get; set; } = Ban;

    /// <summary>How many hours of the account's messages are deleted with it.</summary>
    public int Hours { get; set; } = 24;
    public int Caught { get; set; }

    /// <summary>The warning in the channel, and what it says now.</summary>
    public string? Post { get; set; }
    public string Title { get; set => field = value.Length > 0 ? value : TrapWords.Title; } = TrapWords.Title;
    public string Text { get; set => field = value.Length > 0 ? value : TrapWords.Text; } = TrapWords.Text;

    /// <summary>Whether someone wrote the warning. Only Switch wording replaces it then.</summary>
    public bool Own { get; set; }

    /// <summary>Which look the warning in the channel has. One with an older look is posted again (Bots.ChangeTraps).</summary>
    public int Look { get; set; }

    /// <summary>How often the channel gets a new name and warning, in days. 0 is never.</summary>
    public int Days { get; set; }
    public DateTime Changed { get; set; }

    public const int LookNow = 2;
    public const string Ban = "ban";
    public const string Kick = "kick";
}

public sealed record BotLogLine(DateTime At, string By, string Text, string Result = "ok");

public sealed class Bot
{
    public string Id { get; set; } = "";
    public string Platform { get; set; } = Bots.Discord;
    public string Name { get; set; } = "";

    /// <summary>Encrypted, and never sent to a browser.</summary>
    public string Token { get; set; } = "";

    /// <summary>The server it works in.</summary>
    public string Server { get; set; } = "";
    public string ServerName { get; set; } = "";

    /// <summary>Its picture on the platform, as a data address for the page, and the address it came from. Null until it has been read.</summary>
    public string? Icon { get; set; }
    public string? IconFrom { get; set; }
    public bool On { get; set; } = true;
    public List<string> Features { get; set; } = [];
    public BotRulesPost Rules { get; set; } = new();
    public BotTrap Trap { get; set; } = new();

    /// <summary>Which channel hears about what: the event, then the channel.</summary>
    public Dictionary<string, string> Tell { get; set; } = [];

    /// <summary>The commands that are turned off.</summary>
    public List<string> CommandsOff { get; set; } = [];
    public List<BotPost> Posts { get; set; } = [];

    /// <summary>What it did, newest first.</summary>
    public List<BotLogLine> Log { get; set; } = [];
    public string By { get; set; } = "";
    public DateTime Added { get; set; }
}

public sealed class BotsFile
{
    public List<Bot> Bots { get; set; } = [];
}

/// <summary>Something a bot could not do, said for the page.</summary>
public sealed class BotProblem(string message) : Exception(message);

/// <summary>A server a token's bot is in, with the text channels it can see.</summary>
public sealed record BotServer(string Id, string Name, IReadOnlyList<BotPlace> Channels);

/// <summary>A channel, before the bot is added. Why: why it cannot post there, or null when it can.</summary>
public sealed record BotPlace(string Id, string Name, string? Why = null);

/// <summary>What a token turned out to be: the bot's name, the servers it is in, and the link that adds it to one.</summary>
public sealed record BotFound(string Name, IReadOnlyList<BotServer> Servers, string Invite);

/// <summary>A channel in the bot's server. Why: why the bot cannot post there, or null when it can.</summary>
public sealed record BotChannel(string Id, string Name, string Category, string See, string? Why);

/// <summary>A member of the bot's server. Why: why the bot cannot remove them, or null when it can.</summary>
public sealed record BotMember(string Id, string Name, string Username, IReadOnlyList<string> Roles, DateTime? Joined, bool IsBot, DateTime? TimedOut, string? Why);

/// <summary>What a bot writes. Tone colours its edge: ok, bad, warn, or empty for a normal post.</summary>
public sealed record BotMessage(string Title, string Text, string Tone = "");

public sealed record BotAct(string What, string? Reason, int Minutes, int Hours);

/// <summary>A chat platform: checks a token, and opens a connection for a bot.</summary>
public interface IBotPlatform
{
    string Id { get; }
    string Name { get; }

    /// <summary>What a bot can do there (Bots.Features).</summary>
    IReadOnlyList<string> Can { get; }
    Task<BotFound> Check(string token, CancellationToken stop);
    IBotLine Open(string bot, string token, Bots bots);
}

/// <summary>One bot's connection to its platform. What only Discord has is refused by the others.</summary>
public interface IBotLine : IAsyncDisposable
{
    bool Online { get; }

    /// <summary>Why it cannot sign in, until its token or setup is changed; null when it only has to try again.</summary>
    string? Problem { get; }
    Task Start(CancellationToken stop);
    IReadOnlyList<BotChannel> Channels();
    Task<IReadOnlyList<BotMember>> Members() => throw OnlyDiscord();
    Task<string> Post(string channel, BotMessage message);
    Task Edit(string channel, string post, BotMessage message);
    Task Delete(string channel, string post);
    Task<string> NewChannel(string name, string by) => throw OnlyDiscord();
    Task SaveRules(string channel, string text, bool agree, string by) => throw OnlyDiscord();

    /// <summary>Opens the server again and takes the button off. The post stays.</summary>
    Task StopAgreeing(string by) => throw OnlyDiscord();

    /// <summary>Puts the honeypot's warning in its channel, and renames the channel when a name is given. With no channel yet, it makes one with that name.</summary>
    Task<(string Channel, string Post)> ShowTrap(BotTrap trap, string? name, string by) => throw OnlyDiscord();

    /// <summary>Gives the platform the commands that are on.</summary>
    Task SetCommands() => throw OnlyDiscord();
    Task Act(string member, BotAct act, string by) => throw OnlyDiscord();

    private static BotProblem OnlyDiscord() => new("Only a Discord bot can do this.");
}

/// <summary>Something Rabbid Lab tells about: which event (Bots.Events), and what to say.</summary>
public sealed record BotNews(string Event, BotMessage Message);

/// <summary>The bots in bots.json and their connections. BotsWorker keeps them connected and passes on the news.</summary>
public sealed class Bots(DataFolder folder, SettingsStore secrets, IEnumerable<IBotPlatform> platforms, TimeProvider clock, ILogger<Bots> log) : IAsyncDisposable
{
    public const string Discord = "discord";
    public const string Slack = "slack";
    public const string Teams = "teams";
    public const string Notify = "notify";
    public const string RulesFeature = "rules";
    public const string TrapFeature = "honeypot";
    public const string PostsFeature = "posts";
    public const string CommandsFeature = "commands";
    public static readonly string[] Features = [Notify, RulesFeature, TrapFeature, PostsFeature, CommandsFeature];

    public const string JobDone = "job.done";
    public const string JobFailed = "job.failed";
    public const string FlowDone = "workflow.done";
    public const string FlowFailed = "workflow.failed";
    public const string Alert = "alert";
    public const string AlertOver = "alert.over";
    public const string PcWaiting = "computer.waiting";

    /// <summary>What a channel can be told about, in the order the page lists it.</summary>
    public static readonly (string Id, string Group, string Name)[] Events =
    [
        (JobDone, "Jobs", "Job completed"), (JobFailed, "Jobs", "Job failed"),
        (FlowDone, "Workflows", "Workflow completed"), (FlowFailed, "Workflows", "Workflow failed"),
        (Alert, "Alerts", "Alert"), (AlertOver, "Alerts", "Alert resolved"),
        (PcWaiting, "Devices", "New computer waiting for approval"),
    ];

    private const int Most = 20;
    private const int KeepLog = 200;
    private const int KeepPosts = 100;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<BotsFile> file = folder.Json<BotsFile>("bots.json", Json);
    private readonly ConcurrentDictionary<string, IBotLine> lines = [];
    private readonly SemaphoreSlim connecting = new(1);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static Bot Copy(Bot b) => JsonSerializer.Deserialize<Bot>(JsonSerializer.Serialize(b, Json), Json)!;

    public IReadOnlyList<Bot> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Bots.Select(Copy)];
        }
    }

    public Bot? Find(string id)
    {
        lock (file.Gate)
        {
            return file.Read().Bots.FirstOrDefault(b => b.Id == id) is { } b ? Copy(b) : null;
        }
    }

    public Bot Get(string id) => Find(id) ?? throw new BotProblem("This bot was removed.");

    public void Change(string id, Action<Bot> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Bots.FirstOrDefault(b => b.Id == id) is { } b)
            {
                change(b);
                file.Save(f);
            }
        }
    }

    /// <summary>Keeps what the bot did, for its own activity log.</summary>
    public void Wrote(string id, string by, string text, string result = "ok") => Change(id, b =>
    {
        b.Log.Insert(0, new BotLogLine(Now, by, text, result));
        if (b.Log.Count > KeepLog)
        {
            b.Log.RemoveRange(KeepLog, b.Log.Count - KeepLog);
        }
    });

    public (string State, string? Problem) StateOf(Bot b)
    {
        if (!b.On)
        {
            return ("off", null);
        }
        var line = lines.GetValueOrDefault(b.Id);
        return line is { Online: true } ? ("online", null) : line?.Problem is { } why ? ("failed", why) : ("connecting", null);
    }

    /// <summary>The bot's connection, for something that needs it now.</summary>
    public IBotLine Line(string id) => lines.GetValueOrDefault(id) is { Online: true } line ? line
        : throw new BotProblem(Find(id) is { On: false } ? "The bot is stopped. Start it first." : "The bot is not connected right now.");

    public IBotPlatform Platform(string? id) => platforms.FirstOrDefault(p => p.Id == id) ?? throw new BotProblem("Select which bot to add.");

    public Task<BotFound> Check(string? platform, string? token, CancellationToken stop) =>
        Platform(platform).Check(string.IsNullOrWhiteSpace(token) ? throw new BotProblem("Paste the bot token.") : token.Trim(), stop);

    public async Task<Bot> Add(string? platform, string? token, string? server, string? name, IReadOnlyDictionary<string, string>? tell, string by, CancellationToken stop)
    {
        var found = await Check(platform, token, stop);
        var called = string.IsNullOrWhiteSpace(name) ? found.Name : name.Trim();
        if (called.Length > 80)
        {
            throw new BotProblem("The name can be up to 80 characters.");
        }
        var into = (string.IsNullOrEmpty(server) ? found.Servers.FirstOrDefault() : found.Servers.FirstOrDefault(s => s.Id == server))
            ?? throw new BotProblem($"{found.Name} is not in a server yet. Add it to one first.");
        var bot = new Bot
        {
            Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant(), Platform = platform!, Name = called, Token = secrets.Encrypt(token!.Trim()), Server = into.Id, ServerName = into.Name,
            Features = [Notify], Tell = (tell ?? new Dictionary<string, string>()).Where(t => Events.Any(e => e.Id == t.Key) && into.Channels.Any(c => c.Id == t.Value && c.Why is null)).ToDictionary(), By = by, Added = Now, Log = [new BotLogLine(Now, by, "Bot added")],
        };
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Bots.Count >= Most)
            {
                throw new BotProblem($"There can be up to {Most} bots.");
            }
            if (f.Bots.Any(b => secrets.TryDecrypt(b.Token) == token.Trim()))
            {
                throw new BotProblem($"{called} is already in the list.");
            }
            f.Bots.Add(bot);
            file.Save(f);
        }
        await Connect(bot.Id, stop);
        return Copy(bot);
    }

    /// <summary>Adds a channel to a Teams bot, gives one a new address, or takes one away when the address is null.</summary>
    public async Task SetHook(string id, string name, string? url, string by, CancellationToken stop)
    {
        var bot = Get(id);
        if (bot.Platform != Teams)
        {
            throw new BotProblem("Only a Teams bot has webhook addresses.");
        }
        var hooks = TeamsPlatform.Read(secrets.TryDecrypt(bot.Token) ?? "[]").Where(h => h.Name != name).ToList();
        if (url is not null)
        {
            hooks.Add(new BotHook(name, url));
        }
        var token = TeamsPlatform.Write(hooks);
        var found = await Check(Teams, token, stop);
        Change(id, b =>
        {
            (b.Token, b.ServerName) = (secrets.Encrypt(token), found.Servers[0].Name);
            foreach (var gone in b.Tell.Where(t => found.Servers[0].Channels.All(c => c.Id != t.Value)).Select(t => t.Key).ToList())
            {
                b.Tell.Remove(gone);
            }
        });
        Wrote(id, by, url is null ? $"Removed the channel {name}" : $"Saved the webhook address of {name}");
        await Restart(id, stop);
    }

    public async Task NewToken(string id, string? token, CancellationToken stop)
    {
        var bot = Get(id);
        var found = await Check(bot.Platform, token, stop);
        if (found.Servers.All(s => s.Id != bot.Server))
        {
            throw new BotProblem($"This token is for {found.Name}, which is not in {bot.ServerName}.");
        }
        Change(id, b => (b.Token, b.Name) = (secrets.Encrypt(token!.Trim()), found.Name));
        await Restart(id, stop);
    }

    public async Task Turn(string id, bool on, CancellationToken stop)
    {
        Change(id, b => b.On = on);
        await Restart(id, stop);
    }

    public async Task Restart(string id, CancellationToken stop)
    {
        await Disconnect(id);
        await Connect(id, stop);
    }

    public async Task Remove(string id)
    {
        await Disconnect(id);
        lock (file.Gate)
        {
            var f = file.Read();
            f.Bots.RemoveAll(b => b.Id == id);
            file.Save(f);
        }
    }

    /// <summary>Connects every bot that is on and has no connection. One whose sign-in was refused waits for a new token.</summary>
    public async Task ConnectAll(CancellationToken stop)
    {
        foreach (var b in All().Where(b => b.On && !lines.ContainsKey(b.Id)))
        {
            await Connect(b.Id, stop);
        }
    }

    private async Task Connect(string id, CancellationToken stop)
    {
        await connecting.WaitAsync(stop);
        try
        {
            if (lines.ContainsKey(id) || Find(id) is not { On: true } bot)
            {
                return;
            }
            var line = Platform(bot.Platform).Open(id, secrets.TryDecrypt(bot.Token) ?? "", this);
            lines[id] = line;
            try
            {
                await line.Start(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning("The bot {Name} could not connect: {Why}", bot.Name, line.Problem ?? e.Message);
                if (line.Problem is null)
                {
                    // Not refused, so it is tried again: the network may be down.
                    await Close(id);
                }
            }
        }
        finally
        {
            connecting.Release();
        }
    }

    private async Task Disconnect(string id)
    {
        await connecting.WaitAsync();
        try
        {
            await Close(id);
        }
        finally
        {
            connecting.Release();
        }
    }

    private async Task Close(string id)
    {
        if (lines.TryRemove(id, out var line))
        {
            await line.DisposeAsync();
        }
    }

    /// <summary>Posts the news in the channel each bot has for it.</summary>
    public async Task Tell(BotNews news)
    {
        foreach (var b in All().Where(b => b.On && b.Features.Contains(Notify) && b.Tell.ContainsKey(news.Event)))
        {
            try
            {
                await Line(b.Id).Post(b.Tell[news.Event], news.Message);
            }
            catch (BotProblem e)
            {
                Wrote(b.Id, Product.Title, $"Could not post “{news.Message.Title}”. {e.Message}", "failed");
            }
        }
    }

    public async Task<string> Write(string id, string? post, string channel, string? title, string? text, string by)
    {
        var (head, words) = ((title ?? "").Trim(), (text ?? "").Trim());
        if (words.Length == 0)
        {
            throw new BotProblem("Write the text first.");
        }
        if (head.Length > 256 || words.Length > 4000)
        {
            throw new BotProblem(head.Length > 256 ? "The title can be up to 256 characters." : "The text can be up to 4,000 characters.");
        }
        var line = Line(id);
        var message = new BotMessage(head, words);
        if (string.IsNullOrEmpty(post))
        {
            post = await line.Post(channel, message);
            Change(id, b =>
            {
                b.Posts.Insert(0, new BotPost { Id = post, Channel = channel, Title = head, Text = words, By = by, At = Now });
                if (b.Posts.Count > KeepPosts)
                {
                    b.Posts.RemoveRange(KeepPosts, b.Posts.Count - KeepPosts);
                }
            });
            Wrote(id, by, $"Posted “{Short(head, words)}”");
            return post;
        }
        var old = Get(id).Posts.FirstOrDefault(p => p.Id == post) ?? throw new BotProblem("This post is no longer in the list.");
        await line.Edit(old.Channel, post, message);
        Change(id, b =>
        {
            if (b.Posts.FirstOrDefault(p => p.Id == post) is { } p)
            {
                (p.Title, p.Text, p.At) = (head, words, Now);
            }
        });
        Wrote(id, by, $"Changed the post “{Short(head, words)}”");
        return post;
    }

    public async Task DeletePost(string id, string post, string by)
    {
        if (Get(id).Posts.FirstOrDefault(p => p.Id == post) is not { } old)
        {
            return;
        }
        await Line(id).Delete(old.Channel, post);
        Change(id, b => b.Posts.RemoveAll(p => p.Id == post));
        Wrote(id, by, $"Deleted the post “{Short(old.Title, old.Text)}”");
    }

    /// <summary>Turns a feature on or off, and does what that means in the server.</summary>
    public async Task Feature(string id, string feature, bool on, string by)
    {
        var bot = Get(id);
        if (!Platform(bot.Platform).Can.Contains(feature))
        {
            throw new BotProblem($"A {Platform(bot.Platform).Name} bot cannot do this.");
        }
        var line = feature == CommandsFeature ? Line(id) : null;
        // A server that hides its channels until people agree must open again, or new members would be stuck.
        if (feature == RulesFeature && !on && bot.Rules.Agree)
        {
            await Line(id).StopAgreeing(by);
        }
        Change(id, b =>
        {
            b.Features.Remove(feature);
            if (on)
            {
                b.Features.Add(feature);
            }
        });
        if (line is not null)
        {
            await line.SetCommands();
        }
        Wrote(id, by, $"{Name(feature)} turned {(on ? "on" : "off")}");
    }

    /// <summary>Saves the honeypot. With no channel, the bot makes one with a random name.</summary>
    public async Task SetTrap(string id, string? channel, string act, int hours, int days, string? title, string? text, string by)
    {
        var was = Get(id).Trap;
        var written = title is not null && text is not null && (title, text) != (was.Title, was.Text);
        if (channel is null || was.Channel != channel || was.Act != act || was.Post is null || written)
        {
            var line = Line(id);
            var name = channel is null ? TrapWords.Name(line.Channels().Select(c => c.Name)) : null;
            var next = new BotTrap { Channel = channel, Act = act, Caught = was.Caught, Post = channel == was.Channel ? was.Post : null, Own = written || was.Own };
            (next.Title, next.Text) = written ? (title!, text!) : was.Own ? (was.Title, was.Text) : (TrapWords.For(act, was.Title), TrapWords.For(act, was.Text));
            await Show(id, line, next, name, by);
            Change(id, b => b.Trap.Changed = Now);
            if (was is { Channel: { } old, Post: { } post } && old != channel)
            {
                try
                {
                    await line.Delete(old, post);
                }
                catch (BotProblem)
                {
                    // The old channel is gone, and its warning with it.
                }
            }
        }
        Change(id, b => (b.Trap.Act, b.Trap.Hours, b.Trap.Days) = (act, hours, days));
        Wrote(id, by, channel is null ? "Honeypot set up in a new channel" : "Honeypot changed");
    }

    /// <summary>Gives the honeypot's channel another name, and another wording with words.</summary>
    public async Task ChangeTrap(string id, bool words, string by)
    {
        var trap = Get(id).Trap;
        if (trap.Channel is null)
        {
            throw new BotProblem("Set up the honeypot first.");
        }
        var line = Line(id);
        var name = TrapWords.Name(line.Channels().Select(c => c.Name));
        words &= !trap.Own;
        if (words)
        {
            (trap.Title, trap.Text) = TrapWords.Warning(trap.Act, trap.Title);
        }
        await Show(id, line, trap, name, by);
        Change(id, b => b.Trap.Changed = Now);
        Wrote(id, by, $"Honeypot renamed to #{name}{(words ? ", with a new warning" : "")}");
    }

    /// <summary>Words the warning another way: in its channel, or before there is one, for when it is set up.</summary>
    public async Task<BotTrap> SwitchWording(string id, string act, string by)
    {
        var trap = Get(id).Trap;
        (trap.Title, trap.Text) = TrapWords.Warning(trap.Channel is null ? act : trap.Act, trap.Title);
        trap.Own = false;
        if (trap.Channel is null)
        {
            Change(id, b => (b.Trap.Title, b.Trap.Text, b.Trap.Own) = (trap.Title, trap.Text, false));
            return trap;
        }
        await Show(id, Line(id), trap, null, by);
        Wrote(id, by, "Honeypot warning worded another way");
        return trap;
    }

    private async Task Show(string id, IBotLine line, BotTrap trap, string? name, string by)
    {
        var (channel, post) = await line.ShowTrap(trap, name, by);
        Change(id, b => (b.Trap.Channel, b.Trap.Post, b.Trap.Title, b.Trap.Text, b.Trap.Own, b.Trap.Look) = (channel, post, trap.Title, trap.Text, trap.Own, BotTrap.LookNow));
    }

    /// <summary>Changes every honeypot whose day has come, and posts a warning with an older look again.</summary>
    public async Task ChangeTraps()
    {
        foreach (var b in All().Where(b => b.Features.Contains(TrapFeature) && b.Trap is { Post: not null, Look: < BotTrap.LookNow } && StateOf(b).State == "online"))
        {
            Change(b.Id, x => x.Trap.Look = BotTrap.LookNow); // tried once
            try
            {
                await Show(b.Id, Line(b.Id), b.Trap, null, Product.Title);
            }
            catch (BotProblem e)
            {
                Wrote(b.Id, Product.Title, $"The honeypot warning could not be posted again. {e.Message}", "failed");
            }
        }
        foreach (var b in All().Where(b => b.Features.Contains(TrapFeature) && b.Trap is { Channel: not null, Days: > 0 } && Now - b.Trap.Changed >= TimeSpan.FromDays(b.Trap.Days) && StateOf(b).State == "online"))
        {
            try
            {
                await ChangeTrap(b.Id, true, Product.Title);
            }
            catch (BotProblem e)
            {
                // Tried again next time, not every 30 seconds.
                Change(b.Id, x => x.Trap.Changed = Now);
                Wrote(b.Id, Product.Title, $"The honeypot could not be changed. {e.Message}", "failed");
            }
        }
    }

    public async Task SetCommand(string id, string command, bool on, string by)
    {
        var line = Line(id);
        Change(id, b =>
        {
            b.CommandsOff.Remove(command);
            if (!on)
            {
                b.CommandsOff.Add(command);
            }
        });
        await line.SetCommands();
        Wrote(id, by, $"/{command} turned {(on ? "on" : "off")}");
    }

    private static string Name(string feature) => feature == Notify ? "Notifications" : char.ToUpperInvariant(feature[0]) + feature[1..];

    private static string Short(string title, string text)
    {
        var s = title.Length > 0 ? title : text.ReplaceLineEndings(" ");
        return s.Length > 60 ? s[..60] + "…" : s;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var id in lines.Keys)
        {
            await Close(id);
        }
    }
}
