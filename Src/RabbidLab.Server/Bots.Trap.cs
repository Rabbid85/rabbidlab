namespace RabbidLab.Server;

// the honeypot: where it is, what it says and when that changes
public sealed partial class Bots
{
    /// <summary>save where it is and what happens there. No channel leaves it where it is</summary>
    public async Task SetTrap(string id, BotTrapForm form, string by)
    {
        var trap = Get(id).Trap;
        var isNew = form.Channel == NewChannel;
        var moves = !string.IsNullOrEmpty(form.Channel) && form.Channel != trap.Channel;
        if (moves || (trap.Channel is not null && trap.Act != form.Act))
        {
            await PlaceTrap(id, trap, form, moves, by);
        }

        Change(id, bot =>
        {
            bot.Trap.Act = form.Act!;
            bot.Trap.Hours = form.Hours;
        });
        Wrote(id, by, isNew ? "Honeypot set up in a new channel" : "Honeypot changed");
    }

    private async Task PlaceTrap(string id, BotTrap trap, BotTrapForm form, bool moves, string by)
    {
        var line = Line(id);
        var isNew = form.Channel == NewChannel;
        var oldChannel = trap.Channel;
        var oldPost = trap.Post;
        var name = isNew ? NewTrapName(line, trap) : null;
        if (moves)
        {
            trap.Channel = isNew ? null : form.Channel;
            trap.Post = null;
        }

        trap.Act = form.Act!;
        if (!trap.Words.Own)
        {
            trap.Title = TrapWords.For(trap.Act, trap.Title);
            trap.Text = TrapWords.For(trap.Act, trap.Text);
        }
        await ShowTrap(id, line, trap, name, by);
        if (!moves)
        {
            return;
        }

        CountFromNow(id, words: true, name: true);
        if (oldChannel is not null && oldPost is not null)
        {
            await DeleteOldWarning(line, oldChannel, oldPost);
        }
    }

    // a name somebody chose goes along to the new channel
    private static string NewTrapName(IBotLine line, BotTrap trap)
    {
        var chosen = trap.Name.Own ? ChannelName(line, trap.Channel) : null;
        return chosen ?? AnotherTrapName(line);
    }

    private static string AnotherTrapName(IBotLine line) => TrapWords.Name(line.Channels().Select(channel => channel.Name));

    private static async Task DeleteOldWarning(IBotLine line, string channel, string post)
    {
        try
        {
            await line.Delete(channel, post);
        }
        catch (BotProblem)
        {
            // the old channel is gone, and its warning with it
        }
    }

    /// <summary>who the honeypot leaves alone, besides staff</summary>
    public void Spare(string id, IReadOnlyList<BotSpared> spared, string by)
    {
        Change(id, bot => bot.Trap.Spared = [.. spared.DistinctBy(one => one.Id)]);
        Wrote(id, by, "Changed who the honeypot leaves alone");
    }

    /// <summary>save who words the warning and when. A title and a text go in the channel right away</summary>
    public async Task SetTrapWords(string id, TrapTurn turn, BotTurnForm form, string by)
    {
        var trap = PlacedTrap(id);
        var isWritten = form.Title is not null && form.Text is not null;
        if (turn.Own && isWritten && (form.Title != trap.Title || form.Text != trap.Text))
        {
            trap.Title = form.Title!;
            trap.Text = form.Text!;
            await ShowTrap(id, Line(id), trap, null, by);
        }

        turn.Since = Now;
        Change(id, bot => bot.Trap.Words = turn);
        Wrote(id, by, form.Title is null ? "Honeypot message schedule changed" : "Honeypot message changed");
    }

    /// <summary>save who picks the channel's name and when. A name renames the channel right away</summary>
    public async Task SetTrapName(string id, TrapTurn turn, string? name, string by)
    {
        var trap = PlacedTrap(id);
        var isChosen = turn.Own && name is not null;
        if (isChosen)
        {
            var line = Line(id);
            if (name != ChannelName(line, trap.Channel))
            {
                await ShowTrap(id, line, trap, name, by);
            }
        }

        turn.Since = Now;
        Change(id, bot => bot.Trap.Name = turn);
        Wrote(id, by, isChosen ? $"Honeypot renamed to #{name}" : "Honeypot name schedule changed");
    }

    /// <summary>word the warning another way, give its channel another name, or both</summary>
    public async Task ChangeTrap(string id, bool words, bool name, string by)
    {
        var trap = PlacedTrap(id);
        var line = Line(id);
        var newName = name ? AnotherTrapName(line) : null;
        if (words)
        {
            var warning = TrapWords.Warning(trap.Act, trap.Title);
            trap.Title = warning.Title;
            trap.Text = warning.Text;
        }

        await ShowTrap(id, line, trap, newName, by);
        CountFromNow(id, words, name);
        var andWords = words ? ", with a new warning" : "";
        Wrote(id, by, newName is null ? "Honeypot warning worded another way" : $"Honeypot renamed to #{newName}{andWords}");
    }

    /// <summary>change every honeypot whose time has come, and post a warning with an older look again</summary>
    public async Task ChangeTraps()
    {
        foreach (var bot in All(bot => bot.Features.Contains(TrapFeature) && bot.Trap.Channel is not null))
        {
            if (Connected(bot.Id) is not { } line)
            {
                continue;
            }

            if (bot.Trap is { Post: not null, Look: < BotTrap.LookNow })
            {
                await RenewWarning(bot, line);
            }

            var words = bot.Trap.Words.IsDue(Now, clock.LocalTimeZone);
            var name = bot.Trap.Name.IsDue(Now, clock.LocalTimeZone);
            if (words || name)
            {
                await ChangeOnTime(bot.Id, words, name);
            }
        }
    }

    private async Task RenewWarning(Bot bot, IBotLine line)
    {
        // one try, or a warning that can't be posted would be tried every 30 seconds
        Change(bot.Id, saved => saved.Trap.Look = BotTrap.LookNow);
        try
        {
            await ShowTrap(bot.Id, line, bot.Trap, null, Product.Title);
        }
        catch (BotProblem e)
        {
            Failed(bot.Id, "The honeypot warning could not be posted again", e.Message);
        }
    }

    private async Task ChangeOnTime(string id, bool words, bool name)
    {
        try
        {
            await ChangeTrap(id, words, name, Product.Title);
        }
        catch (BotProblem e)
        {
            // next turn, not in 30 seconds
            CountFromNow(id, words, name);
            Failed(id, "The honeypot could not be changed", e.Message);
        }
    }

    /// <summary>when the bot changes it next, in UTC</summary>
    public DateTime NextOf(TrapTurn turn) => turn.Next(Now, clock.LocalTimeZone);

    private BotTrap PlacedTrap(string id) =>
        Get(id).Trap is { Channel: not null } trap ? trap : throw new BotProblem("Select a channel for the honeypot first.");

    private void CountFromNow(string id, bool words, bool name) => Change(id, bot =>
    {
        if (words)
        {
            bot.Trap.Words.Since = Now;
        }
        if (name)
        {
            bot.Trap.Name.Since = Now;
        }
    });

    private async Task ShowTrap(string id, IBotLine line, BotTrap trap, string? name, string by)
    {
        var (channel, post) = await line.ShowTrap(trap, name, by);
        Change(id, bot =>
        {
            bot.Trap.Channel = channel;
            bot.Trap.Post = post;
            bot.Trap.Title = trap.Title;
            bot.Trap.Text = trap.Text;
            bot.Trap.Look = BotTrap.LookNow;
        });
    }
}
