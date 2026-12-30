namespace RabbidLab.Server;

// turning features and commands on and off
public sealed partial class Bots
{
    /// <summary>turn a feature on or off, and do what that means in the server</summary>
    public async Task Feature(string id, string feature, bool on, string by)
    {
        var bot = Get(id);
        var platform = Platform(bot.Platform);
        if (!platform.Can.Contains(feature))
        {
            throw new BotProblem($"A {platform.Name} bot cannot do this.");
        }

        // before anything is saved, so it fails early
        var line = feature == CommandsFeature ? Line(id) : null;

        // or new members would be stuck in a server that hides its channels
        if (feature == RulesFeature && !on && bot.Rules.Agree)
        {
            await Line(id).StopAgreeing(by);
        }
        if (feature == WelcomeFeature)
        {
            await TurnWelcome(id, on, by);
        }

        Change(id, saved =>
        {
            saved.Features.Remove(feature);
            if (on)
            {
                saved.Features.Add(feature);
            }
        });
        if (line is not null)
        {
            await line.SetCommands();
        }
        Wrote(id, by, $"{NameOf(feature)} turned {OnOrOff(on)}");
    }

    public async Task SetCommand(string id, string command, bool on, string by)
    {
        var line = Line(id);
        Change(id, bot =>
        {
            bot.CommandsOff.Remove(command);
            if (!on)
            {
                bot.CommandsOff.Add(command);
            }
        });
        await line.SetCommands();
        Wrote(id, by, $"/{command} turned {OnOrOff(on)}");
    }

    private static string NameOf(string feature) => feature == Notify ? "Notifications" : PlainText.UpperFirst(feature);

    private static string OnOrOff(bool on) => on ? "on" : "off";
}
