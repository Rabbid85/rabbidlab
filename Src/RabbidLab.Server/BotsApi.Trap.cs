using System.Text.RegularExpressions;

namespace RabbidLab.Server;

// the honeypot of a bot
public static partial class BotsApi
{
    private const int MostSpared = 200;

    private static Task<IResult> SetTrap(string id, BotTrapForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        if (form.Act is not (BotTrap.Ban or BotTrap.Kick) || form.Hours is not (1 or 24 or 168))
        {
            throw new BotProblem("Select what happens to whoever posts there.");
        }
        if (!string.IsNullOrEmpty(form.Channel) && bots.Get(id).Rules.Channel == form.Channel)
        {
            throw new BotProblem("The rules are in that channel. Select another one.");
        }

        await bots.SetTrap(id, form, by);
        RecordTrap(context, bots, id, "Changed");
    });

    private static Task<IResult> Spare(string id, BotSparedForm form, HttpContext context, Bots bots) => Change(context, by =>
    {
        var spared = form.Spared ?? [];
        if (spared.Count > MostSpared || !spared.All(IsMemberOrRole))
        {
            throw new BotProblem("Select a member or a role of the server.");
        }

        bots.Spare(id, spared, by);
        var who = spared.Count == 0 ? "Only staff." : $"Staff, {string.Join(", ", spared.Select(one => one.Name))}.";
        Record(context, bots.Get(id), "honeypot", $"Changed who the honeypot of the bot {bots.Get(id).Name} leaves alone", who);
        return Task.CompletedTask;
    });

    private static bool IsMemberOrRole(BotSpared? one) => ulong.TryParse(one?.Id, out _) && one?.Name is { Length: > 0 and <= 100 };

    private static Task<IResult> SetTrapWords(string id, BotTurnForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        var words = form with { Title = form.Title?.Trim(), Text = form.Text?.Trim().Replace("\r\n", "\n") };
        if (words.Title is "" || words.Text is "")
        {
            throw new BotProblem("Write a title and a text for the message.");
        }
        if (words.Title?.Length > 200 || words.Text?.Length > 2000)
        {
            throw new BotProblem("The title can have 200 characters, and the text 2,000 with its formatting.");
        }

        await bots.SetTrapWords(id, TurnOf(form), words, by);
        RecordTrap(context, bots, id, "Changed the message of");
    });

    private static Task<IResult> SetTrapName(string id, BotTurnForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        if (form.Name is not null && !ChannelName().IsMatch(form.Name))
        {
            throw new BotProblem("A channel name has small letters, numbers and dashes, up to 100 characters.");
        }

        await bots.SetTrapName(id, TurnOf(form), form.Name, by);
        RecordTrap(context, bots, id, form.Name is null ? "Changed" : "Renamed");
    });

    private static Task<IResult> ChangeTrap(string id, BotChangeForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        var isWords = form.What == "words";
        if (!isWords && form.What != "name")
        {
            throw new BotProblem("Select what to change.");
        }

        await bots.ChangeTrap(id, words: isWords, name: !isWords, by);
        RecordTrap(context, bots, id, isWords ? "Changed the message of" : "Renamed");
    });

    private static TrapTurn TurnOf(BotTurnForm form)
    {
        var turn = new TrapTurn
        {
            Own = form.Own,
            Often = form.Often ?? "",
            On = (DayOfWeek) form.On,
            Date = form.Date,
            At = form.At ?? "",
        };
        return turn.Fits ? turn : throw new BotProblem("Select how often it changes, and at what time.");
    }

    private static void RecordTrap(HttpContext context, Bots bots, string id, string did) =>
        Record(context, bots.Get(id), "honeypot", $"{did} the honeypot of the bot {bots.Get(id).Name}");

    [GeneratedRegex(@"^[\p{L}\p{N}_-]{1,100}$")]
    private static partial Regex ChannelName();
}
