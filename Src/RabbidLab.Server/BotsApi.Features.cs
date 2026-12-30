namespace RabbidLab.Server;

// what a bot does: notifications, commands, rules, posts, channels and members
public static partial class BotsApi
{
    private const int LongestChannelName = 100;

    private static Task<IResult> SetFeature(string id, BotFeatureForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        if (!Bots.Features.Contains(form.Feature))
        {
            throw new BotProblem("Select a feature.");
        }

        await bots.Feature(id, form.Feature!, form.On, by);
        var turned = form.On ? "on" : "off";
        Record(context, bots.Get(id), "feature", $"Turned {turned} {form.Feature} for the bot {bots.Get(id).Name}");
    });

    private static Task<IResult> SetTell(string id, BotTellForm form, HttpContext context, Bots bots) =>
        Change(context, by => bots.SetTell(id, form.Event, form.Channel, by));

    private static Task<IResult> SetCommand(string id, BotCommandForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        if (!DiscordPlatform.Commands.Any(command => command.Name == form.Command))
        {
            throw new BotProblem("Select a command.");
        }
        await bots.SetCommand(id, form.Command!, form.On, by);
    });

    private static Task<IResult> SaveRules(string id, BotRulesForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        var channel = form.Channel ?? "";
        if (channel.Length > 0 && bots.Get(id).Trap.Channel == channel)
        {
            throw new BotProblem("The honeypot is in that channel. Select another one.");
        }

        await bots.Line(id).SaveRules(channel, form.Text ?? "", form.Agree, by);
        var detail = form.Agree ? "New members must agree." : null;
        Record(context, bots.Get(id), "rules", $"Changed the rules of the bot {bots.Get(id).Name}", detail);
    });

    private static Task<IResult> SavePost(string id, BotPostForm form, HttpContext context, Bots bots) => Answer(context, async by =>
    {
        var post = await bots.Write(id, form, by);
        var did = string.IsNullOrEmpty(form.Post) ? "Wrote" : "Changed";
        Record(context, bots.Get(id), "post", $"{did} a post as the bot {bots.Get(id).Name}", form.Title);
        return new { id = post };
    });

    private static Task<IResult> DeletePost(string id, string post, HttpContext context, Bots bots) =>
        Change(context, by => bots.DeletePost(id, post, by));

    private static Task<IResult> AddChannel(string id, BotChannelForm form, HttpContext context, Bots bots) => Answer(context, async by =>
    {
        var name = (form.Name ?? "").Trim();
        if (name.Length == 0)
        {
            throw new BotProblem("Type a name.");
        }
        if (name.Length > LongestChannelName)
        {
            throw new BotProblem($"The name can be up to {LongestChannelName} characters.");
        }

        var made = await bots.Line(id).NewChannel(name, by);
        bots.Wrote(id, by, $"Made the channel #{name}");
        return new { id = made };
    });

    private static Task<IResult> ActOnMember(string id, string member, BotActForm form, HttpContext context, Bots bots)
    {
        return Change(context, Act);

        async Task Act(string by)
        {
            var act = new BotAct(form.What ?? "", form.Reason, form.Minutes, form.Hours);
            var did = await bots.Line(id).Act(member, act, by);
            var bot = bots.Get(id);
            Record(context, bot, act.What, did, $"In {bot.ServerName}, through {bot.Name}.");
        }
    }
}
