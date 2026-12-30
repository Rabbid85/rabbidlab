namespace RabbidLab.Server;

// Welcome: what is saved, and what Discord is asked to do for it
public sealed partial class Bots
{
    private const int LongestWelcome = 1500;

    // the first time it takes over how the server greets people now, so nothing changes
    private async Task TurnWelcome(string id, bool on, string by)
    {
        var welcome = Get(id).Welcome;
        if (on && welcome.Channel is null)
        {
            var line = Line(id);
            var now = line.Native();
            welcome.Channel = now.Channel;
            welcome.Typers = now.Channel is null ? BotWelcome.Everyone : line.Typers(now.Channel);
            welcome.Messages[BotWelcome.Join] = FromDiscord(now.Channel is not null && now.Joins);
            welcome.Messages[BotWelcome.Boost] = FromDiscord(now.Channel is not null && now.Boosts);
        }
        else if (BotWelcome.Native.Any(welcome.Writes))
        {
            await ShareWithDiscord(id, welcome, on, by);
        }
        Change(id, bot => bot.Welcome = welcome);
    }

    private static BotGreeting FromDiscord(bool on) => new() { By = BotGreeting.Discord, On = on };

    /// <summary>save where the messages go, NewChannel makes a channel</summary>
    public async Task SetWelcomeChannel(string id, string channel, string by)
    {
        var welcome = Get(id).Welcome;
        var line = Line(id);
        var isNew = channel == NewChannel;
        if (isNew)
        {
            welcome.Channel = await line.NewWelcomeChannel(by);
            welcome.Typers = BotWelcome.Admins;
        }
        else
        {
            CheckChannel(line, channel);
            welcome.Channel = channel;
            welcome.Typers = line.Typers(channel);
        }

        foreach (var message in welcome.Messages.Values.Where(message => message.Channel == welcome.Channel))
        {
            message.Channel = null;
        }
        await ShareWithDiscord(id, welcome, true, by);
        Change(id, bot => bot.Welcome = welcome);
        Wrote(id, by, isNew ? "Welcome set up in a new channel" : $"Welcome messages moved to #{ChannelName(line, channel)}");
    }

    public async Task SetWelcomeTypers(string id, string typers, string by)
    {
        if (typers is not (BotWelcome.Admins or BotWelcome.Staff or BotWelcome.Everyone))
        {
            throw new BotProblem("Select who can type there.");
        }

        await Line(id).SetTypers(WelcomeChannel(id), typers, by);
        Change(id, bot => bot.Welcome.Typers = typers);
        Wrote(id, by, "Changed who can type in the welcome channel");
    }

    /// <summary>save one message, and say what changed for the activity log</summary>
    public async Task<string> SetGreeting(string id, string kind, BotGreeting message, string by)
    {
        CheckGreeting(kind, message);

        var main = WelcomeChannel(id);
        var line = Line(id);
        if (message.On && kind is BotWelcome.Leave or BotWelcome.Kick && line.CannotTellKicks() is { } why)
        {
            throw new BotProblem(why);
        }

        // Discord posts its own in one channel only
        if (message.By == BotGreeting.Discord || string.IsNullOrEmpty(message.Channel) || message.Channel == main)
        {
            message.Channel = null;
        }
        CheckChannel(line, message.Channel ?? main);

        var welcome = Get(id).Welcome;
        var wasOn = welcome.Of(kind).On;
        welcome.Messages[kind] = message;
        if (BotWelcome.Native.Contains(kind))
        {
            await ShareWithDiscord(id, welcome, true, by);
        }

        Change(id, bot => bot.Welcome.Messages[kind] = message);
        var did = wasOn == message.On ? "changed" : $"turned {OnOrOff(message.On)}";
        var text = $"Welcome message {did}: {About(kind)}";
        Wrote(id, by, text);
        return text;
    }

    private static void CheckGreeting(string kind, BotGreeting message)
    {
        var isByDiscord = message.By == BotGreeting.Discord;
        var isWriter = message.By is BotGreeting.Discord or BotGreeting.Bot or BotGreeting.You;
        if (!BotWelcome.Kinds.Contains(kind) || !isWriter || (isByDiscord && !BotWelcome.Native.Contains(kind)))
        {
            throw new BotProblem("Select which message, and who writes it.");
        }

        message.Text = message.Text.Trim().ReplaceLineEndings("\n");
        if (message.By != BotGreeting.You)
        {
            return;
        }
        if (message.Text.Length == 0)
        {
            throw new BotProblem("Write the message first.");
        }
        if (message.Text.Length > LongestWelcome)
        {
            throw new BotProblem("The message can be up to 1,500 characters with its formatting.");
        }
    }

    private string WelcomeChannel(string id) =>
        Get(id).Welcome.Channel ?? throw new BotProblem("Select a channel for the messages first.");

    // nobody is announced twice: what the bot writes, Discord does not
    private async Task ShareWithDiscord(string id, BotWelcome welcome, bool on, string by)
    {
        if (welcome.Channel is null)
        {
            return;
        }

        var joins = welcome.LeftToDiscord(BotWelcome.Join, on);
        var boosts = welcome.LeftToDiscord(BotWelcome.Boost, on);
        await Line(id).SetNative(new BotNative(welcome.Channel, joins, boosts), by);
    }

    private static string About(string kind) => kind switch
    {
        BotWelcome.Join => "someone joins",
        BotWelcome.Agree => "someone agrees to the rules",
        BotWelcome.Leave => "someone leaves",
        BotWelcome.Kick => "someone is kicked or banned",
        _ => "someone boosts the server",
    };
}
