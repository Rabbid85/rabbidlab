namespace RabbidLab.Server;

// a bot as the pages show it, its token never leaves the server
public static partial class BotsApi
{
    private static object View(Bots bots, Bot bot, bool isWhole)
    {
        var (state, problem) = bots.StateOf(bot);
        var platform = bots.Platform(bot.Platform);
        var line = isWhole ? bots.Connected(bot.Id) : null;
        return new
        {
            bot.Id,
            bot.Platform,
            platformName = platform.Name,
            can = platform.Can,
            bot.Name,
            bot.ServerName,
            state,
            problem,
            features = Bots.Features.Where(bot.Features.Contains),
            last = bot.Log.FirstOrDefault(),
            bot.By,
            bot.Added,

            // the list has no use for the rest
            icon = isWhole ? bot.Icon : null,
            channels = line?.Channels(),
            rules = isWhole ? RulesView(bot.Rules) : null,
            welcome = isWhole ? WelcomeView(bot.Welcome, line?.MemberCount() ?? 0) : null,
            trap = isWhole ? TrapView(bots, bot.Trap) : null,
            tell = isWhole ? bot.Tell : null,
            posts = isWhole ? bot.Posts : null,
            log = isWhole ? bot.Log : null,
            commands = isWhole && bot.Platform == Bots.Discord ? CommandsView(bot) : null,
        };
    }

    private static object RulesView(BotRulesPost rules) => new
    {
        rules.Channel,
        rules.Text,
        rules.Agree,
        posted = rules.Post is not null,
    };

    private static object WelcomeView(BotWelcome welcome, int members) => new
    {
        welcome.Channel,
        welcome.Typers,
        members,
        messages = BotWelcome.Kinds.Select(kind => GreetingView(kind, welcome.Of(kind))),
    };

    private static object GreetingView(string kind, BotGreeting message) => new
    {
        kind,
        message.On,
        message.By,
        message.Text,
        message.Channel,
        native = BotWelcome.Native.Contains(kind),
        example = WelcomeWords.First(kind),
    };

    private static object TrapView(Bots bots, BotTrap trap) => new
    {
        trap.Channel,
        trap.Act,
        trap.Hours,
        trap.Caught,
        trap.Title,
        trap.Text,
        trap.Spared,
        words = TurnView(bots, trap.Words),
        name = TurnView(bots, trap.Name),
    };

    private static object TurnView(Bots bots, TrapTurn turn) => new
    {
        turn.Own,
        turn.Often,
        on = (int) turn.On,
        turn.Date,
        turn.At,
        next = bots.NextOf(turn),
    };

    private static IEnumerable<object> CommandsView(Bot bot) => DiscordPlatform.Commands.Select(command => new
    {
        command.Name,
        command.About,
        command.Who,
        on = !bot.CommandsOff.Contains(command.Name),
    });
}
