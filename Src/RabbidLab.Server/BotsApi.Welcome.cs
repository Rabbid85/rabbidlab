namespace RabbidLab.Server;

/// <summary>Where the welcome messages go, or who can type there. Only one of the two is sent.</summary>
public sealed record BotWelcomeForm(string? Channel = null, string? Typers = null);

public sealed record BotGreetingForm(bool On, string? By = null, string? Text = null, string? Channel = null);

public static partial class BotsApi
{
    private static object WelcomeView(BotWelcome welcome, int members) => new
    {
        welcome.Channel,
        welcome.Typers,
        members,
        messages = BotWelcome.Kinds.Select(kind =>
        {
            var message = welcome.Of(kind);
            return new
            {
                kind,
                message.On,
                message.By,
                message.Text,
                message.Channel,
                native = BotWelcome.Native.Contains(kind),
                example = WelcomeWords.First(kind),
            };
        }),
    };

    private static void MapWelcome(WebApplication app)
    {
        app.MapPost("/api/bots/{id}/welcome", (string id, BotWelcomeForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            if (form.Typers is not null)
            {
                await bots.SetWelcomeTypers(id, form.Typers, by);
            }
            else
            {
                await bots.SetWelcomeChannel(id, form.Channel ?? "", by);
            }
            log.Record(context, "bots", "bots.welcome", $"Changed the welcome channel of the bot {bots.Get(id).Name}");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/welcome/{kind}", (string id, string kind, BotGreetingForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            var message = new BotGreeting { On = form.On, By = form.By ?? "", Text = form.Text ?? "", Channel = form.Channel };
            await bots.SetGreeting(id, kind, message, by);
            log.Record(context, "bots", "bots.welcome", $"Changed a welcome message of the bot {bots.Get(id).Name}", detail: bots.Get(id).Log[0].Text);
            return new { };
        }));
    }
}
