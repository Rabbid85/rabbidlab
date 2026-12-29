namespace RabbidLab.Server;

// The Welcome feature: what is saved, and what Discord is asked to do for it.
public sealed partial class Bots
{
    private const int MostWelcomeText = 1500;

    /// <summary>The first time, it takes over how the server greets people now, so nothing changes.</summary>
    private async Task TurnWelcome(string id, bool on, string by)
    {
        var welcome = Get(id).Welcome;
        if (on && welcome.Channel is null)
        {
            var line = Line(id);
            var now = line.Native();
            welcome.Channel = now.Channel;
            welcome.Typers = now.Channel is null ? BotWelcome.Everyone : line.Typers(now.Channel);
            welcome.Messages[BotWelcome.Join] = new BotGreeting { By = BotGreeting.Discord, On = now is { Channel: not null, Joins: true } };
            welcome.Messages[BotWelcome.Boost] = new BotGreeting { By = BotGreeting.Discord, On = now is { Channel: not null, Boosts: true } };
        }
        else if (BotWelcome.Native.Any(welcome.Writes))
        {
            await ShareWithDiscord(id, welcome, on, by);
        }
        Change(id, b => b.Welcome = welcome);
    }

    /// <summary>Saves where the messages go. NewChannel makes a channel.</summary>
    public async Task SetWelcomeChannel(string id, string channel, string by)
    {
        var welcome = Get(id).Welcome;
        var line = Line(id);
        var made = channel == NewChannel;
        if (!made)
        {
            CheckChannel(line, channel);
        }
        welcome.Channel = made ? await line.NewWelcomeChannel(by) : channel;
        welcome.Typers = made ? BotWelcome.Admins : line.Typers(channel);
        foreach (var message in welcome.Messages.Values.Where(m => m.Channel == welcome.Channel))
        {
            message.Channel = null;
        }
        await ShareWithDiscord(id, welcome, true, by);
        Change(id, b => b.Welcome = welcome);
        Wrote(id, by, made ? "Welcome set up in a new channel" : $"Welcome messages moved to #{NameOf(line, channel)}");
    }

    public async Task SetWelcomeTypers(string id, string typers, string by)
    {
        if (typers is not (BotWelcome.Admins or BotWelcome.Staff or BotWelcome.Everyone))
        {
            throw new BotProblem("Select who can type there.");
        }
        await Line(id).SetTypers(WelcomeChannel(id), typers, by);
        Change(id, b => b.Welcome.Typers = typers);
        Wrote(id, by, "Changed who can type in the welcome channel");
    }

    /// <summary>Saves one message, and gives back what changed, for the activity log.</summary>
    public async Task<string> SetGreeting(string id, string kind, BotGreeting message, string by)
    {
        var byDiscord = message.By == BotGreeting.Discord;
        if (!BotWelcome.Kinds.Contains(kind) || message.By is not (BotGreeting.Discord or BotGreeting.Bot or BotGreeting.You) || (byDiscord && !BotWelcome.Native.Contains(kind)))
        {
            throw new BotProblem("Select which message, and who writes it.");
        }
        message.Text = message.Text.Trim().ReplaceLineEndings("\n");
        if (message.By == BotGreeting.You && message.Text.Length is 0 or > MostWelcomeText)
        {
            throw new BotProblem(message.Text.Length == 0 ? "Write the message first." : "The message can be up to 1,500 characters with its formatting.");
        }
        var main = WelcomeChannel(id);
        var line = Line(id);
        if (message.On && kind is BotWelcome.Leave or BotWelcome.Kick && line.CannotTellKicks() is { } why)
        {
            throw new BotProblem(why);
        }
        // Discord posts its own in one channel only.
        message.Channel = byDiscord || string.IsNullOrEmpty(message.Channel) || message.Channel == main ? null : message.Channel;
        CheckChannel(line, message.Channel ?? main);
        var welcome = Get(id).Welcome;
        var was = welcome.Of(kind).On;
        welcome.Messages[kind] = message;
        if (BotWelcome.Native.Contains(kind))
        {
            await ShareWithDiscord(id, welcome, true, by);
        }
        Change(id, b => b.Welcome.Messages[kind] = message);
        return Wrote(id, by, $"Welcome message {(was == message.On ? "changed" : message.On ? "turned on" : "turned off")}: {About(kind)}");
    }

    private string WelcomeChannel(string id) => Get(id).Welcome.Channel ?? throw new BotProblem("Select a channel for the messages first.");

    private static void CheckChannel(IBotLine line, string channel)
    {
        var there = line.Channels().FirstOrDefault(c => c.Id == channel) ?? throw new BotProblem("That channel no longer exists.");
        if (there.Why is not null)
        {
            throw new BotProblem(there.Why);
        }
    }

    // Nobody is announced twice: what the bot writes, Discord does not.
    private async Task ShareWithDiscord(string id, BotWelcome welcome, bool on, string by)
    {
        if (welcome.Channel is not null)
        {
            await Line(id).SetNative(new BotNative(welcome.Channel, welcome.LeftToDiscord(BotWelcome.Join, on), welcome.LeftToDiscord(BotWelcome.Boost, on)), by);
        }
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
