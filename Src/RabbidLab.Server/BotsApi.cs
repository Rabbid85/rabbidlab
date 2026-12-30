namespace RabbidLab.Server;

/// <summary>the bots pages. Reading needs View bots, changing needs Manage bots</summary>
public static partial class BotsApi
{
    private const string Gone = "This bot was removed.";

    public static void AddBots(this IServiceCollection services)
    {
        services.AddSingleton(new BotHttp());
        services.AddSingleton<IBotPlatform, DiscordPlatform>();
        services.AddSingleton<IBotPlatform, SlackPlatform>();
        services.AddSingleton<IBotPlatform, TeamsPlatform>();
        services.AddSingleton<Bots>();
        services.AddHostedService<BotsWorker>();
    }

    public static void MapBotsApi(this WebApplication app)
    {
        app.MapGet("/api/bots", List);
        app.MapGet("/api/bots/{id}", Read);
        app.MapGet("/api/bots/{id}/members", Members);

        app.MapPost("/api/bots/check", Check);
        app.MapPost("/api/bots/test", Test);
        app.MapPost("/api/bots", Add);
        app.MapPost("/api/bots/{id}/token", ReplaceToken);
        app.MapPost("/api/bots/{id}/power", Turn);
        app.MapPost("/api/bots/{id}/restart", Restart);
        app.MapPost("/api/bots/{id}/delete", Remove);
        app.MapPost("/api/bots/{id}/hooks", SaveHook);
        app.MapPost("/api/bots/{id}/hooks/delete", RemoveHook);

        app.MapPost("/api/bots/{id}/feature", SetFeature);
        app.MapPost("/api/bots/{id}/tell", SetTell);
        app.MapPost("/api/bots/{id}/commands", SetCommand);
        app.MapPost("/api/bots/{id}/rules", SaveRules);
        app.MapPost("/api/bots/{id}/posts", SavePost);
        app.MapPost("/api/bots/{id}/posts/{post}/delete", DeletePost);
        app.MapPost("/api/bots/{id}/channels", AddChannel);
        app.MapPost("/api/bots/{id}/members/{member}", ActOnMember);

        app.MapPost("/api/bots/{id}/trap", SetTrap);
        app.MapPost("/api/bots/{id}/trap/spared", Spare);
        app.MapPost("/api/bots/{id}/trap/words", SetTrapWords);
        app.MapPost("/api/bots/{id}/trap/name", SetTrapName);
        app.MapPost("/api/bots/{id}/trap/change", ChangeTrap);

        app.MapPost("/api/bots/{id}/welcome", SetWelcome);
        app.MapPost("/api/bots/{id}/welcome/{kind}", SetGreeting);
    }

    private static IResult List(HttpContext context, Bots bots)
    {
        if (!Access.Can(context, Permissions.BotsView))
        {
            return Access.NotAllowed();
        }

        return Results.Ok(new
        {
            canManage = Access.Can(context, Permissions.BotsManage),
            events = Bots.Events,
            bots = bots.All().Select(bot => View(bots, bot, isWhole: false)),
        });
    }

    private static IResult Read(string id, HttpContext context, Bots bots)
    {
        if (!Access.Can(context, Permissions.BotsView))
        {
            return Access.NotAllowed();
        }
        return bots.Find(id) is { } bot
            ? Results.Ok(View(bots, bot, isWhole: true))
            : Results.NotFound(new { error = Gone });
    }

    private static async Task<IResult> Members(string id, HttpContext context, Bots bots)
    {
        if (!Access.Can(context, Permissions.BotsView))
        {
            return Access.NotAllowed();
        }

        try
        {
            var line = bots.Line(id);
            return Results.Ok(new { members = await line.Members(), roles = line.Roles() });
        }
        catch (BotProblem e)
        {
            return Bad(e);
        }
    }

    private static IResult Bad(BotProblem problem) => Results.BadRequest(new { error = problem.Message });

    private static void Record(HttpContext context, Bot bot, string action, string title, string? detail = null)
    {
        var log = context.RequestServices.GetRequiredService<ActivityLog>();
        log.Record(context, "bots", $"bots.{action}", title, detail: detail, target: bot.Name);
    }

    // runs it for somebody who may manage bots, with their name, and answers what it gives back
    private static async Task<IResult> Answer(HttpContext context, Func<string, Task<object>> work, bool confirm = false)
    {
        if (Access.RefuseUnless(context, Permissions.BotsManage) is { } refused)
        {
            return refused;
        }
        if (confirm && context.RequestServices.GetRequiredService<Confirmations>().Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        try
        {
            return Results.Ok(await work(ActivityLog.Who(context)));
        }
        catch (BotProblem e)
        {
            return Bad(e);
        }
    }

    private static Task<IResult> Change(HttpContext context, Func<string, Task> work, bool confirm = false)
    {
        return Answer(
            context,
            async by =>
            {
                await work(by);
                return new { };
            },
            confirm);
    }
}
