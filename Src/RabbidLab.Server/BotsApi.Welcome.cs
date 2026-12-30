namespace RabbidLab.Server;

// the welcome messages of a bot
public static partial class BotsApi
{
    private static Task<IResult> SetWelcome(string id, BotWelcomeForm form, HttpContext context, Bots bots) => Change(context, async by =>
    {
        if (form.Typers is not null)
        {
            await bots.SetWelcomeTypers(id, form.Typers, by);
        }
        else
        {
            await bots.SetWelcomeChannel(id, form.Channel ?? "", by);
        }
        Record(context, bots.Get(id), "welcome", $"Changed the welcome channel of the bot {bots.Get(id).Name}");
    });

    private static Task<IResult> SetGreeting(string id, string kind, BotGreetingForm form, HttpContext context, Bots bots)
    {
        return Change(context, Save);

        async Task Save(string by)
        {
            var message = new BotGreeting
            {
                On = form.On,
                By = form.By ?? "",
                Text = form.Text ?? "",
                Channel = form.Channel,
            };
            var did = await bots.SetGreeting(id, kind, message, by);
            Record(context, bots.Get(id), "welcome", $"Changed a welcome message of the bot {bots.Get(id).Name}", did);
        }
    }
}
