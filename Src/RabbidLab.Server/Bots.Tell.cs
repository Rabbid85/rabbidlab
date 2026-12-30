namespace RabbidLab.Server;

// what a bot tells its channels: what Rabbid Lab does, and what the bot does itself
public sealed partial class Bots
{
    public const string Trapped = "bot.honeypot";
    public const string Moderated = "bot.moderated";
    public const string Cleared = "bot.cleared";
    public const string Agreed = "bot.agreed";
    public const string Edited = "bot.changed";
    public const string Broken = "bot.problem";

    /// <summary>in place of an event: everything the bot does itself</summary>
    public const string Own = "bot";
    private const string OwnGroup = "This bot";

    public const string JobDone = "job.done";
    public const string JobFailed = "job.failed";
    public const string FlowDone = "workflow.done";
    public const string FlowFailed = "workflow.failed";
    public const string Alert = "alert";
    public const string AlertOver = "alert.over";
    public const string PcWaiting = "computer.waiting";

    /// <summary>in the order the page lists them</summary>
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
    private static readonly TimeSpan LookAgain = TimeSpan.FromMilliseconds(500);
    private const int MostLooks = 40;

    /// <summary>a bot did something, BotsWorker passes it on to Tell</summary>
    public event Action<BotNews>? Did;

    private static bool CanTell(string platform, BotEvent news) => !news.OnlyDiscord || platform == Discord;

    /// <summary>keep what the bot did in its log and tell its channel. Without news it counts as a change to the bot</summary>
    public void Wrote(string id, string by, string text, BotNews? news = null)
    {
        KeepInLog(id, by, text);
        var where = by == Product.Title ? $"By {by}." : $"By {PersonName.Shown(by)}, in {Product.Title}.";
        news ??= new BotNews(Edited, new BotMessage(text, where));
        Did?.Invoke(news with { Bot = id });
    }

    /// <summary>the same for something that went wrong. Shown is what the channel reads, when that isn't the same</summary>
    public void Failed(string id, string what, string why, string? shown = null)
    {
        KeepFailure(id, what, why);
        Did?.Invoke(new BotNews(Broken, new BotMessage(shown ?? what, why, "bad"), id));
    }

    private void KeepFailure(string id, string what, string why) => KeepInLog(id, Product.Title, $"{what}. {why}", "failed");

    private void KeepInLog(string id, string by, string text, string result = "ok")
    {
        var line = new BotLogLine(Now, by, text, result);
        Change(id, bot => bot.Log = [line, .. bot.Log.Take(KeepLog - 1)]);
    }

    /// <summary>post the news in the channel each bot has for it</summary>
    public async Task Tell(BotNews news)
    {
        foreach (var bot in All(bot => Tells(bot, news)))
        {
            // a bot that isn't connected has its own news in its log
            if (news.Bot is null || await IsConnected(bot.Id))
            {
                await Tell(bot, news);
            }
        }
    }

    private static bool Tells(Bot bot, BotNews news) =>
        bot.On && bot.Features.Contains(Notify) && bot.Tell.ContainsKey(news.Event) && (news.Bot is null || news.Bot == bot.Id);

    private async Task Tell(Bot bot, BotNews news)
    {
        try
        {
            await Line(bot.Id).Post(bot.Tell[news.Event], news.Message);
        }
        catch (BotProblem e)
        {
            var what = $"Could not post “{news.Message.Title}”";
            if (news.Bot is null)
            {
                Failed(bot.Id, what, e.Message);
                return;
            }

            // telling its own channel about this would go round for ever
            KeepFailure(bot.Id, what, e.Message);
        }
    }

    // right after a restart the bot is still connecting
    private async Task<bool> IsConnected(string id)
    {
        for (var looks = 0; looks < MostLooks && Find(id) is { } bot && StateOf(bot).State == "connecting"; looks++)
        {
            await Task.Delay(LookAgain);
        }
        return Connected(id) is not null;
    }

    /// <summary>save which channel hears about an event, or about everything the bot does itself</summary>
    public async Task SetTell(string id, string? what, string? channel, string by)
    {
        var platform = Get(id).Platform;
        var isOwn = what == Own;
        var events = Events
            .Where(news => news.Id == what || (isOwn && news.Group == OwnGroup))
            .Where(news => CanTell(platform, news))
            .ToList();
        if (events.Count == 0 || (channel == NewChannel && events[0].Group != OwnGroup))
        {
            throw new BotProblem("Select what to post.");
        }

        var to = string.IsNullOrEmpty(channel) ? null : channel;
        var where = "not sent";
        if (to is not null)
        {
            var line = Line(id);
            if (to == NewChannel)
            {
                to = await line.NewLogChannel(by);
            }
            CheckChannel(line, to);
            where = $"posted in #{ChannelName(line, to)}";
        }

        Change(id, bot =>
        {
            foreach (var news in events)
            {
                bot.Tell.Remove(news.Id);
                if (to is not null)
                {
                    bot.Tell[news.Id] = to;
                }
            }
        });
        Wrote(id, by, $"{(isOwn ? "Everything the bot does" : events[0].Name)}: {where}");
    }
}
