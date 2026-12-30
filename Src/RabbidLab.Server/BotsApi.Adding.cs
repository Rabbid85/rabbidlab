namespace RabbidLab.Server;

// adding a bot, what signs it in, and starting and stopping it
public static partial class BotsApi
{
    // what a token is, before anything is saved
    private static Task<IResult> Check(BotTokenForm form, HttpContext context, Bots bots) =>
        Answer(context, async _ => await bots.Check(form.Platform, form.Secret(), context.RequestAborted));

    // a webhook can only be tried by posting with it
    private static Task<IResult> Test(BotTokenForm form, HttpContext context, Bots bots) => Answer(context, async by =>
    {
        var found = await bots.Check(Bots.Teams, form.Secret(), context.RequestAborted);
        await using var line = bots.Platform(Bots.Teams).Open("", form.Secret()!, bots);
        var server = found.Servers[0];
        foreach (var channel in server.Channels)
        {
            await line.Post(channel.Id, new BotMessage("Test post", $"{Product.Lab} can post here. Sent by {PersonName.Shown(by)}."));
        }
        return new { sent = server.Name };
    });

    private static Task<IResult> Add(BotTokenForm form, HttpContext context, Bots bots)
    {
        return Answer(context, AddBot, confirm: true);

        async Task<object> AddBot(string by)
        {
            var wanted = new NewBot(form.Platform ?? Bots.Discord, form.Secret(), form.Server, form.Name, form.Tell);
            var bot = await bots.Add(wanted, by, context.RequestAborted);
            var where = $"{bots.Platform(bot.Platform).Name}: {bot.ServerName}.";
            Record(context, bot, "add", $"Added the bot {bot.Name}", where);
            return new { bot.Id, bot.Name, bot.ServerName };
        }
    }

    private static Task<IResult> ReplaceToken(string id, BotTokenForm form, HttpContext context, Bots bots)
    {
        return Change(context, Replace, confirm: true);

        async Task Replace(string by)
        {
            if (bots.Get(id).Platform == Bots.Teams)
            {
                throw new BotProblem("A Teams bot has no token. Change its channels instead.");
            }

            await bots.NewToken(id, form.Token, context.RequestAborted);
            Record(context, bots.Get(id), "token", $"Replaced the token of the bot {bots.Get(id).Name}");
        }
    }

    private static Task<IResult> Turn(string id, OnForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        await bots.Turn(id, form.On, context.RequestAborted);
        bots.Wrote(id, by, form.On ? "Bot started" : "Bot stopped");
        Record(context, bots.Get(id), "power", $"{(form.On ? "Started" : "Stopped")} the bot {bots.Get(id).Name}");
    });

    private static Task<IResult> Restart(string id, HttpContext context, Bots bots) => Change(context, async by =>
    {
        await bots.Restart(id, context.RequestAborted);
        bots.Wrote(id, by, "Bot restarted");
    });

    private static Task<IResult> Remove(string id, HttpContext context, Bots bots)
    {
        return Change(context, RemoveBot, confirm: true);

        async Task RemoveBot(string by)
        {
            var bot = bots.Get(id);
            await bots.Remove(id);
            var detail = $"Its posts stay in {bot.ServerName}. Its saved token was deleted.";
            Record(context, bot, "remove", $"Removed the bot {bot.Name}", detail);
        }
    }

    // a Teams channel: added, or given a new webhook address
    private static Task<IResult> SaveHook(string id, BotHookForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        await bots.SaveHook(id, new BotHook((form.Name ?? "").Trim(), form.Url ?? ""), by, context.RequestAborted);
        Record(context, bots.Get(id), "channel", $"Saved a Teams channel of the bot {bots.Get(id).Name}", form.Name);
    });

    private static Task<IResult> RemoveHook(string id, BotHookForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        await bots.RemoveHook(id, form.Name ?? "", by, context.RequestAborted);
        Record(context, bots.Get(id), "channel", $"Removed a Teams channel of the bot {bots.Get(id).Name}", form.Name);
    });
}
