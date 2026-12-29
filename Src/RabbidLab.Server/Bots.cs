using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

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
public sealed class BotTrap : IJsonOnDeserialized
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

    /// <summary>Which look the warning in the channel has. One with an older look is posted again (Bots.ChangeTraps).</summary>
    public int Look { get; set; }

    public TrapTurn Words { get; set; } = new();
    public TrapTurn Name { get; set; } = new() { Often = TrapTurn.Week };

    /// <summary>Who is never banned or kicked, besides staff.</summary>
    public List<BotSpared> Spared { get; set; } = [];

    // From before 1.1.595: one schedule in days for both, where 0 was never, and whether someone wrote the warning.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Days { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Changed { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Own { get; set; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Days is not { } days)
        {
            return;
        }
        if (Channel is not null)
        {
            var since = Changed ?? default;
            var local = since.ToLocalTime();
            TrapTurn Turn(bool own) => new() { Own = own, Often = days == 7 ? TrapTurn.Week : TrapTurn.Day, On = local.DayOfWeek, At = $"{local.Hour:00}:{local.Minute / 30 * 30:00}", Since = since };
            (Words, Name) = (Turn(days == 0 || Own == true), Turn(days == 0));
        }
        else
        {
            Words.Own = Own == true;
        }
        (Days, Changed, Own) = (null, null, null);
    }

    public const int LookNow = 2;
    public const string Ban = "ban";
    public const string Kick = "kick";
}

/// <summary>A member or a role the honeypot leaves alone. The name is what it was called when it was added.</summary>
public sealed record BotSpared(string Id, string Name, bool Role);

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
    public BotWelcome Welcome { get; set; } = new();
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

public sealed record BotRole(string Id, string Name);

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

    /// <summary>The server's roles, highest first, without @everyone.</summary>
    IReadOnlyList<BotRole> Roles() => throw OnlyDiscord();
    Task<string> Post(string channel, BotMessage message);
    Task Edit(string channel, string post, BotMessage message);
    Task Delete(string channel, string post);
    Task<string> NewChannel(string name, string by) => throw OnlyDiscord();
    Task SaveRules(string channel, string text, bool agree, string by) => throw OnlyDiscord();

    /// <summary>Opens the server again and takes the button off. The post stays.</summary>
    Task StopAgreeing(string by) => throw OnlyDiscord();

    /// <summary>How the server greets people by itself now.</summary>
    BotNative Native() => throw OnlyDiscord();
    Task SetNative(BotNative wanted, string by) => throw OnlyDiscord();

    /// <summary>Why the bot cannot tell a kick from a leave, or null when it can.</summary>
    string? CannotTellKicks() => throw OnlyDiscord();

    /// <summary>How many members the server has. 0 where that is not known.</summary>
    int MemberCount() => 0;

    /// <summary>Who can type in a channel (BotWelcome).</summary>
    string Typers(string channel) => throw OnlyDiscord();
    Task SetTypers(string channel, string typers, string by) => throw OnlyDiscord();

    /// <summary>Makes a channel under the rules where only admins can type.</summary>
    Task<string> NewWelcomeChannel(string by) => throw OnlyDiscord();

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
public sealed partial class Bots(DataFolder folder, SettingsStore secrets, IEnumerable<IBotPlatform> platforms, TimeProvider clock, ILogger<Bots> log) : IAsyncDisposable
{
    public const string Discord = "discord";
    public const string Slack = "slack";
    public const string Teams = "teams";
    public const string Notify = "notify";
    public const string RulesFeature = "rules";
    public const string WelcomeFeature = "welcome";
    /// <summary>In place of a channel: the bot makes one.</summary>
    public const string NewChannel = "new";
    public const string TrapFeature = "honeypot";
    public const string PostsFeature = "posts";
    public const string CommandsFeature = "commands";
    public static readonly string[] Features = [Notify, RulesFeature, WelcomeFeature, TrapFeature, PostsFeature, CommandsFeature];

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
        if (feature == WelcomeFeature)
        {
            await TurnWelcome(id, on, by);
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

    /// <summary>Saves where the honeypot is and what happens there. NewChannel makes a channel, and no channel leaves it where it is.</summary>
    public async Task SetTrap(string id, string? channel, string act, int hours, string by)
    {
        var trap = Get(id).Trap;
        var (old, post) = (trap.Channel, trap.Post);
        var made = channel == NewChannel;
        var moved = made || (channel is not null && channel != old);
        if (moved || (old is not null && trap.Act != act))
        {
            var line = Line(id);
            var name = !made ? null : trap.Name.Own && NameOf(line, old) is { } own ? own : TrapWords.Name(line.Channels().Select(c => c.Name));
            if (moved)
            {
                (trap.Channel, trap.Post) = (made ? null : channel, null);
            }
            if (!trap.Words.Own)
            {
                (trap.Title, trap.Text) = (TrapWords.For(act, trap.Title), TrapWords.For(act, trap.Text));
            }
            trap.Act = act;
            await Show(id, line, trap, name, by);
            if (moved)
            {
                Change(id, b => b.Trap.Words.Since = b.Trap.Name.Since = Now);
            }
            if (moved && old is not null && post is not null)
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
        Change(id, b => (b.Trap.Act, b.Trap.Hours) = (act, hours));
        Wrote(id, by, made ? "Honeypot set up in a new channel" : "Honeypot changed");
    }

    /// <summary>Who the honeypot leaves alone, besides staff.</summary>
    public void Spare(string id, IReadOnlyList<BotSpared> all, string by)
    {
        Change(id, b => b.Trap.Spared = [.. all.DistinctBy(s => s.Id)]);
        Wrote(id, by, "Changed who the honeypot leaves alone");
    }

    /// <summary>Saves who words the warning and when, and with a title and a text, puts those in the channel.</summary>
    public async Task SetTrapWords(string id, TrapTurn turn, string? title, string? text, string by)
    {
        var trap = Placed(id);
        if (turn.Own && title is not null && text is not null && (title, text) != (trap.Title, trap.Text))
        {
            (trap.Title, trap.Text) = (title, text);
            await Show(id, Line(id), trap, null, by);
        }
        turn.Since = Now;
        Change(id, b => b.Trap.Words = turn);
        Wrote(id, by, title is null ? "Honeypot message schedule changed" : "Honeypot message changed");
    }

    /// <summary>Saves who picks the channel's name and when, and with a name, renames the channel.</summary>
    public async Task SetTrapName(string id, TrapTurn turn, string? name, string by)
    {
        var trap = Placed(id);
        if (turn.Own && name is not null && Line(id) is var line && name != NameOf(line, trap.Channel))
        {
            await Show(id, line, trap, name, by);
        }
        turn.Since = Now;
        Change(id, b => b.Trap.Name = turn);
        Wrote(id, by, turn.Own && name is not null ? $"Honeypot renamed to #{name}" : "Honeypot name schedule changed");
    }

    /// <summary>Words the warning another way, gives its channel another name, or both.</summary>
    public async Task ChangeTrap(string id, bool words, bool name, string by)
    {
        var trap = Placed(id);
        var line = Line(id);
        var called = name ? TrapWords.Name(line.Channels().Select(c => c.Name)) : null;
        if (words)
        {
            (trap.Title, trap.Text) = TrapWords.Warning(trap.Act, trap.Title);
        }
        await Show(id, line, trap, called, by);
        Changed(id, words, name);
        Wrote(id, by, $"Honeypot {(called is null ? "warning worded another way" : $"renamed to #{called}{(words ? ", with a new warning" : "")}")}");
    }

    private BotTrap Placed(string id) => Get(id).Trap is { Channel: not null } trap ? trap : throw new BotProblem("Select a channel for the honeypot first.");

    private static string? NameOf(IBotLine line, string? channel) => line.Channels().FirstOrDefault(c => c.Id == channel)?.Name;

    // Counts the next change from now.
    private void Changed(string id, bool words, bool name) => Change(id, b =>
    {
        b.Trap.Words.Since = words ? Now : b.Trap.Words.Since;
        b.Trap.Name.Since = name ? Now : b.Trap.Name.Since;
    });

    private async Task Show(string id, IBotLine line, BotTrap trap, string? name, string by)
    {
        var (channel, post) = await line.ShowTrap(trap, name, by);
        Change(id, b => (b.Trap.Channel, b.Trap.Post, b.Trap.Title, b.Trap.Text, b.Trap.Look) = (channel, post, trap.Title, trap.Text, BotTrap.LookNow));
    }

    /// <summary>Changes every honeypot whose time has come, and posts a warning with an older look again.</summary>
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
        foreach (var b in All().Where(b => b.Features.Contains(TrapFeature) && b.Trap.Channel is not null && StateOf(b).State == "online"))
        {
            var (words, name) = (b.Trap.Words.IsDue(Now, clock.LocalTimeZone), b.Trap.Name.IsDue(Now, clock.LocalTimeZone));
            if (!words && !name)
            {
                continue;
            }
            try
            {
                await ChangeTrap(b.Id, words, name, Product.Title);
            }
            catch (BotProblem e)
            {
                // Tried again next time, not every 30 seconds.
                Changed(b.Id, words, name);
                Wrote(b.Id, Product.Title, $"The honeypot could not be changed. {e.Message}", "failed");
            }
        }
    }

    /// <summary>When the bot changes it next.</summary>
    public DateTime NextOf(TrapTurn turn) => turn.Next(Now, clock.LocalTimeZone);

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
