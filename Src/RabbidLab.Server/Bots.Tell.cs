namespace RabbidLab.Server;

/// <summary>Something a channel can be told about. OnlyDiscord: only a Discord bot does it.</summary>
public sealed record BotEvent(string Id, string Group, string Name, bool OnlyDiscord = false);

/// <summary>Something to tell about: which event (Bots.Events), what to say, and the bot that did it, if one did.</summary>
public sealed record BotNews(string Event, BotMessage Message, string? Bot = null);

// What a bot tells its channels: what Rabbid Lab does, and what the bot does itself.
public sealed partial class Bots
{
    public const string Trapped = "bot.honeypot";
    public const string Moderated = "bot.moderated";
    public const string Cleared = "bot.cleared";
    public const string Agreed = "bot.agreed";
    public const string Edited = "bot.changed";
    public const string Broken = "bot.problem";

    /// <summary>In place of an event: everything the bot does itself.</summary>
    public const string Own = "bot";
    private const string OwnGroup = "This bot";

    public const string JobDone = "job.done";
    public const string JobFailed = "job.failed";
    public const string FlowDone = "workflow.done";
    public const string FlowFailed = "workflow.failed";
    public const string Alert = "alert";
    public const string AlertOver = "alert.over";
    public const string PcWaiting = "computer.waiting";

    /// <summary>What a channel can be told about, in the order the page lists it.</summary>
    public static readonly BotEvent[] Events =
    [
        new(Trapped, OwnGroup, "Honeypot", OnlyDiscord: true),
        new(Moderated, OwnGroup, "Kicks, bans and timeouts", OnlyDiscord: true),
        new(Cleared, OwnGroup, "Deleted posts", OnlyDiscord: true),
        new(Agreed, OwnGroup, "Members who agree to the rules", OnlyDiscord: true),
        new(Edited, OwnGroup, "Changes to the bot"),
        new(Broken, OwnGroup, "Problems"),
        new(JobDone, "Jobs", "Job completed"),
        new(JobFailed, "Jobs", "Job failed"),
        new(FlowDone, "Workflows", "Workflow completed"),
        new(FlowFailed, "Workflows", "Workflow failed"),
        new(Alert, "Alerts", "Alert"),
        new(AlertOver, "Alerts", "Alert resolved"),
        new(PcWaiting, "Devices", "New computer waiting for approval"),
    ];

    private const int KeepLog = 200;

    /// <summary>A bot did something. BotsWorker passes it on to Tell.</summary>
    public event Action<BotNews>? Did;

    private static bool CanTell(string platform, BotEvent e) => !e.OnlyDiscord || platform == Discord;

    /// <summary>Keeps what the bot did in its activity log, and tells its channel. Without news, it is a change to the bot.</summary>
    public string Wrote(string id, string by, string text, BotNews? news = null)
    {
        Keep(id, by, text);
        var where = by == Product.Title ? $"By {by}." : $"By {by}, in {Product.Title}.";
        news ??= new BotNews(Edited, new BotMessage(text, where));
        Did?.Invoke(news with { Bot = id });
        return text;
    }

    /// <summary>The same for something that went wrong. Shown: what the channel gets to read, when that is not the same.</summary>
    public void Failed(string id, string what, string why, string? shown = null)
    {
        Keep(id, Product.Title, $"{what}. {why}", "failed");
        Did?.Invoke(new BotNews(Broken, new BotMessage(shown ?? what, why, "bad"), id));
    }

    private void Keep(string id, string by, string text, string result = "ok") => Change(id, b =>
    {
        b.Log.Insert(0, new BotLogLine(Now, by, text, result));
        if (b.Log.Count > KeepLog)
        {
            b.Log.RemoveRange(KeepLog, b.Log.Count - KeepLog);
        }
    });

    /// <summary>Posts the news in the channel each bot has for it.</summary>
    public async Task Tell(BotNews news)
    {
        var bots = All().Where(b => b.On && b.Features.Contains(Notify) && (news.Bot ?? b.Id) == b.Id);
        foreach (var b in bots.Where(b => b.Tell.ContainsKey(news.Event)))
        {
            if (news.Bot is not null && !await IsConnected(b.Id))
            {
                continue; // its activity log has it
            }
            try
            {
                await Line(b.Id).Post(b.Tell[news.Event], news.Message);
            }
            catch (BotProblem e)
            {
                var what = $"Could not post “{news.Message.Title}”";
                if (news.Bot is null)
                {
                    Failed(b.Id, what, e.Message);
                }
                else
                {
                    Keep(b.Id, Product.Title, $"{what}. {e.Message}", "failed"); // telling this too would never end
                }
            }
        }
    }

    // Right after a restart the bot is still connecting.
    private async Task<bool> IsConnected(string id)
    {
        for (var tries = 0; tries < 40 && Find(id) is { } b && StateOf(b).State == "connecting"; tries++)
        {
            await Task.Delay(500);
        }
        return Find(id) is { } now && StateOf(now).State == "online";
    }

    /// <summary>Saves which channel hears about an event, or about all the bot does (Own). NewChannel makes one.</summary>
    public async Task SetTell(string id, string? what, string? channel, string by)
    {
        var platform = Get(id).Platform;
        var events = Events.Where(e => (e.Id == what || (what == Own && e.Group == OwnGroup)) && CanTell(platform, e)).ToList();
        if (events.Count == 0 || (channel == NewChannel && events[0].Group != OwnGroup))
        {
            throw new BotProblem("Select what to post.");
        }
        var where = "not sent";
        if (!string.IsNullOrEmpty(channel))
        {
            var line = Line(id);
            channel = channel == NewChannel ? await line.NewLogChannel(by) : channel;
            CheckChannel(line, channel);
            where = $"posted in #{NameOf(line, channel)}";
        }
        Change(id, b =>
        {
            foreach (var e in events)
            {
                b.Tell.Remove(e.Id);
                if (!string.IsNullOrEmpty(channel))
                {
                    b.Tell[e.Id] = channel;
                }
            }
        });
        Wrote(id, by, $"{(what == Own ? "Everything the bot does" : events[0].Name)}: {where}");
    }
}
