using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace RabbidLab.Server;

public sealed record BotTokenForm(string? Token, string? Platform = null, string? Server = null, string? Name = null, List<BotHook>? Hooks = null, Dictionary<string, string>? Tell = null)
{
    /// <summary>What signs the bot in: its token, or the channels of a Teams bot.</summary>
    public string? Secret() => Platform == Bots.Teams ? TeamsPlatform.Write(Hooks ?? []) : Token;
}

public sealed record BotHookForm(string? Name, string? Url);

public sealed record BotFeatureForm(string? Feature, bool On);

public sealed record BotRulesForm(string? Channel, string? Text, bool Agree);

public sealed record BotTrapForm(string? Channel, string? Act, int Hours);

/// <summary>When the bot changes the honeypot's message or name, and with own, the words or the name in place of its own.</summary>
public sealed record BotTurnForm(bool Own, string? Often = null, int On = 1, int Date = 1, string? At = null, string? Title = null, string? Text = null, string? Name = null);

public sealed record BotChangeForm(string? What);

public sealed record BotSparedForm(IReadOnlyList<BotSpared>? Spared);

public sealed record BotTellForm(string? Event, string? Channel);

public sealed record BotCommandForm(string? Command, bool On);

public sealed record BotPostForm(string? Post, string? Channel, string? Title, string? Text);

public sealed record BotChannelForm(string? Name);

public sealed record BotActForm(string? What, string? Reason, int Minutes, int Hours);

/// <summary>Bots API. Viewing needs View bots, changes need Manage bots, and Confirm it's you for a token and for removing a bot.</summary>
public static partial class BotsApi
{
    public static void AddBots(this IServiceCollection services)
    {
        services.AddSingleton(new BotHttp());
        services.AddSingleton<IBotPlatform, DiscordPlatform>();
        services.AddSingleton<IBotPlatform, SlackPlatform>();
        services.AddSingleton<IBotPlatform, TeamsPlatform>();
        services.AddSingleton<Bots>();
        services.AddHostedService<BotsWorker>();
    }

    private static async Task<IResult> Changing(HttpContext context, bool confirm, Func<string, Task<object>> work)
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
            return Results.BadRequest(new { error = e.Message });
        }
    }

    // The bot as the pages show it. Its token never leaves the server.
    private static object View(Bots bots, Bot b, bool whole)
    {
        var (state, problem) = bots.StateOf(b);
        var line = state == "online" ? bots.Line(b.Id) : null;
        return new
        {
            b.Id, b.Platform, platformName = bots.Platform(b.Platform).Name, can = bots.Platform(b.Platform).Can, b.Name, b.ServerName, state, problem, features = Bots.Features.Where(b.Features.Contains), last = b.Log.FirstOrDefault(), b.By, b.Added,
            icon = whole ? b.Icon : null, channels = whole ? line?.Channels() : null,
            rules = whole ? new { b.Rules.Channel, b.Rules.Text, b.Rules.Agree, posted = b.Rules.Post is not null } : null,
            welcome = whole ? WelcomeView(b.Welcome, line?.MemberCount() ?? 0) : null,
            trap = whole ? new { b.Trap.Channel, b.Trap.Act, b.Trap.Hours, b.Trap.Caught, b.Trap.Title, b.Trap.Text, b.Trap.Spared, words = Turn(bots, b.Trap.Words), name = Turn(bots, b.Trap.Name) } : null,
            tell = whole ? b.Tell : null, posts = whole ? b.Posts : null, log = whole ? b.Log : null,
            commands = whole && b.Platform == Bots.Discord ? DiscordPlatform.Commands.Select(c => new { c.Name, c.About, c.Who, on = !b.CommandsOff.Contains(c.Name) }) : null,
        };
    }

    private static object Turn(Bots bots, TrapTurn t) => new { t.Own, t.Often, on = (int) t.On, t.Date, t.At, next = bots.NextOf(t) };

    // The activity log line of a change to the honeypot.
    private static void Honeypot(HttpContext context, Bots bots, ActivityLog log, string id, string did) => log.Record(context, "bots", "bots.honeypot", $"{did} the honeypot of the bot {bots.Get(id).Name}");

    [GeneratedRegex(@"^[\p{L}\p{N}_-]{1,100}$")]
    private static partial Regex ChannelName();

    private static TrapTurn Turn(BotTurnForm form)
    {
        var turn = new TrapTurn { Own = form.Own, Often = form.Often ?? "", On = (DayOfWeek) form.On, Date = form.Date, At = form.At ?? "" };
        return turn.Fits ? turn : throw new BotProblem("Select how often it changes, and at what time.");
    }

    public static void MapBotsApi(this WebApplication app)
    {
        MapWelcome(app);

        app.MapGet("/api/bots", (HttpContext context, Bots bots) => !Access.Can(context, Permissions.BotsView) ? Access.NotAllowed() : Results.Ok(new
        {
            canManage = Access.Can(context, Permissions.BotsManage),
            events = Bots.Events.Select(e => new { e.Id, e.Group, e.Name }),
            bots = bots.All().Select(b => View(bots, b, whole: false)),
        }));

        app.MapGet("/api/bots/{id}", (string id, HttpContext context, Bots bots) => !Access.Can(context, Permissions.BotsView) ? Access.NotAllowed()
            : bots.Find(id) is { } b ? Results.Ok(View(bots, b, whole: true)) : Results.NotFound(new { error = "This bot was removed." }));

        app.MapGet("/api/bots/{id}/members", async (string id, HttpContext context, Bots bots) =>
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
                return Results.BadRequest(new { error = e.Message });
            }
        });

        // What a token is, before anything is saved.
        app.MapPost("/api/bots/check", (BotTokenForm form, HttpContext context, Bots bots) => Changing(context, confirm: false, async _ => await bots.Check(form.Platform, form.Secret(), context.RequestAborted)));

        // A webhook can only be tried by posting with it.
        app.MapPost("/api/bots/test", (BotTokenForm form, HttpContext context, Bots bots) => Changing(context, confirm: false, async by =>
        {
            var found = await bots.Check(Bots.Teams, form.Secret(), context.RequestAborted);
            await using var line = bots.Platform(Bots.Teams).Open("", form.Secret()!, bots);
            foreach (var c in found.Servers[0].Channels)
            {
                await line.Post(c.Id, new BotMessage("Test post", $"{Product.Lab} can post here. Sent by {by}."));
            }
            return new { sent = found.Servers[0].Name };
        }));

        app.MapPost("/api/bots", (BotTokenForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: true, async by =>
        {
            var b = await bots.Add(form.Platform ?? Bots.Discord, form.Secret(), form.Server, form.Name, form.Tell, by, context.RequestAborted);
            log.Record(context, "bots", "bots.add", $"Added the bot {b.Name}", detail: $"{bots.Platform(b.Platform).Name}: {b.ServerName}.");
            return new { b.Id, b.Name, b.ServerName };
        }));

        app.MapPost("/api/bots/{id}/token", (string id, BotTokenForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: true, async _ =>
        {
            if (bots.Get(id).Platform == Bots.Teams)
            {
                throw new BotProblem("A Teams bot has no token. Change its channels instead.");
            }
            await bots.NewToken(id, form.Token, context.RequestAborted);
            log.Record(context, "bots", "bots.token", $"Replaced the token of the bot {bots.Get(id).Name}");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/power", (string id, OnForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            await bots.Turn(id, form.On, context.RequestAborted);
            bots.Wrote(id, by, form.On ? "Bot started" : "Bot stopped");
            log.Record(context, "bots", "bots.power", $"{(form.On ? "Started" : "Stopped")} the bot {bots.Get(id).Name}");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/restart", (string id, HttpContext context, Bots bots) => Changing(context, confirm: false, async by =>
        {
            await bots.Restart(id, context.RequestAborted);
            bots.Wrote(id, by, "Bot restarted");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/delete", (string id, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: true, async _ =>
        {
            var gone = bots.Get(id);
            await bots.Remove(id);
            log.Record(context, "bots", "bots.remove", $"Removed the bot {gone.Name}", detail: $"Its posts stay in {gone.ServerName}. Its saved token was deleted.");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/feature", (string id, BotFeatureForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            if (!Bots.Features.Contains(form.Feature))
            {
                throw new BotProblem("Select a feature.");
            }
            await bots.Feature(id, form.Feature!, form.On, by);
            log.Record(context, "bots", "bots.feature", $"Turned {(form.On ? "on" : "off")} {form.Feature} for the bot {bots.Get(id).Name}");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/rules", (string id, BotRulesForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            await bots.Line(id).SaveRules(form.Channel ?? "", form.Text ?? "", form.Agree, by);
            log.Record(context, "bots", "bots.rules", $"Changed the rules of the bot {bots.Get(id).Name}", detail: form.Agree ? "New members must agree." : null);
            return new { };
        }));

        app.MapPost("/api/bots/{id}/trap", (string id, BotTrapForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            if (form.Act is not (BotTrap.Ban or BotTrap.Kick) || form.Hours is not (1 or 24 or 168))
            {
                throw new BotProblem("Select what happens to whoever posts there.");
            }
            var channel = string.IsNullOrEmpty(form.Channel) ? null : form.Channel;
            if (channel is not null && bots.Get(id).Rules.Channel == channel)
            {
                throw new BotProblem("The rules are in that channel. Select another one.");
            }
            await bots.SetTrap(id, channel, form.Act, form.Hours, by);
            Honeypot(context, bots, log, id, "Changed");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/trap/spared", (string id, BotSparedForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, by =>
        {
            var all = form.Spared ?? [];
            if (all.Count > 200 || all.Any(s => !ulong.TryParse(s.Id, out _) || s.Name is not { Length: > 0 and <= 100 }))
            {
                throw new BotProblem("Select a member or a role of the server.");
            }
            bots.Spare(id, all, by);
            log.Record(context, "bots", "bots.honeypot", $"Changed who the honeypot of the bot {bots.Get(id).Name} leaves alone", detail: all.Count == 0 ? "Only staff." : $"Staff, {string.Join(", ", all.Select(s => s.Name))}.");
            return Task.FromResult<object>(new { });
        }));

        app.MapPost("/api/bots/{id}/trap/words", (string id, BotTurnForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            var (title, text) = (form.Title?.Trim(), form.Text?.Trim().Replace("\r\n", "\n"));
            if (title is "" || text is "")
            {
                throw new BotProblem("Write a title and a text for the message.");
            }
            if (title?.Length > 200 || text?.Length > 2000)
            {
                throw new BotProblem("The title can have 200 characters, and the text 2,000 with its formatting.");
            }
            await bots.SetTrapWords(id, Turn(form), title, text, by);
            Honeypot(context, bots, log, id, "Changed the message of");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/trap/name", (string id, BotTurnForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            if (form.Name is not null && !ChannelName().IsMatch(form.Name))
            {
                throw new BotProblem("A channel name has small letters, numbers and dashes, up to 100 characters.");
            }
            await bots.SetTrapName(id, Turn(form), form.Name, by);
            Honeypot(context, bots, log, id, form.Name is null ? "Changed" : "Renamed");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/trap/change", (string id, BotChangeForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            await bots.ChangeTrap(id, form.What == "words", form.What == "name", by);
            Honeypot(context, bots, log, id, form.What == "name" ? "Renamed" : "Changed the message of");
            return new { };
        }));

        app.MapPost("/api/bots/{id}/tell", (string id, BotTellForm form, HttpContext context, Bots bots) => Changing(context, confirm: false, by =>
        {
            var e = Bots.Events.FirstOrDefault(x => x.Id == form.Event);
            var channel = string.IsNullOrEmpty(form.Channel) ? null : bots.Line(id).Channels().FirstOrDefault(c => c.Id == form.Channel) ?? throw new BotProblem("That channel no longer exists.");
            if (e.Id is null || channel?.Why is not null)
            {
                throw new BotProblem(channel?.Why ?? "Select what to post.");
            }
            bots.Change(id, b =>
            {
                b.Tell.Remove(e.Id);
                if (channel is not null)
                {
                    b.Tell[e.Id] = channel.Id;
                }
            });
            bots.Wrote(id, by, channel is null ? $"{e.Name} is no longer posted" : $"{e.Name} is posted in #{channel.Name}");
            return Task.FromResult<object>(new { });
        }));

        app.MapPost("/api/bots/{id}/commands", (string id, BotCommandForm form, HttpContext context, Bots bots) => Changing(context, confirm: false, async by =>
        {
            await bots.SetCommand(id, DiscordPlatform.Commands.FirstOrDefault(c => c.Name == form.Command)?.Name ?? throw new BotProblem("Select a command."), form.On, by);
            return new { };
        }));

        app.MapPost("/api/bots/{id}/posts", (string id, BotPostForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            var post = await bots.Write(id, form.Post, form.Channel ?? "", form.Title, form.Text, by);
            log.Record(context, "bots", "bots.post", $"{(string.IsNullOrEmpty(form.Post) ? "Wrote" : "Changed")} a post as the bot {bots.Get(id).Name}", detail: form.Title);
            return new { id = post };
        }));

        app.MapPost("/api/bots/{id}/posts/{post}/delete", (string id, string post, HttpContext context, Bots bots) => Changing(context, confirm: false, async by =>
        {
            await bots.DeletePost(id, post, by);
            return new { };
        }));

        app.MapPost("/api/bots/{id}/channels", (string id, BotChannelForm form, HttpContext context, Bots bots) => Changing(context, confirm: false, async by =>
        {
            var name = (form.Name ?? "").Trim();
            if (name.Length is 0 or > 100)
            {
                throw new BotProblem(name.Length == 0 ? "Type a name." : "The name can be up to 100 characters.");
            }
            var made = await bots.Line(id).NewChannel(name, by);
            bots.Wrote(id, by, $"Made the channel #{name}");
            return new { id = made };
        }));

        // A Teams channel and its webhook address: added, given a new address, or removed.
        app.MapPost("/api/bots/{id}/hooks", (string id, BotHookForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            await bots.SetHook(id, (form.Name ?? "").Trim(), form.Url ?? "", by, context.RequestAborted);
            log.Record(context, "bots", "bots.channel", $"Saved a Teams channel of the bot {bots.Get(id).Name}", detail: form.Name);
            return new { };
        }));

        app.MapPost("/api/bots/{id}/hooks/delete", (string id, BotHookForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            await bots.SetHook(id, form.Name ?? "", null, by, context.RequestAborted);
            log.Record(context, "bots", "bots.channel", $"Removed a Teams channel of the bot {bots.Get(id).Name}", detail: form.Name);
            return new { };
        }));

        app.MapPost("/api/bots/{id}/members/{member}", (string id, string member, BotActForm form, HttpContext context, Bots bots, ActivityLog log) => Changing(context, confirm: false, async by =>
        {
            await bots.Line(id).Act(member, new BotAct(form.What ?? "", form.Reason, form.Minutes, form.Hours), by);
            log.Record(context, "bots", $"bots.{form.What}", bots.Get(id).Log[0].Text, detail: $"In {bots.Get(id).ServerName}, through {bots.Get(id).Name}.");
            return new { };
        }));
    }
}

/// <summary>Keeps the bots connected, and passes on what Rabbid Lab does: jobs, workflows, alerts and new computers.</summary>
public sealed class BotsWorker(Bots bots, JobRunner runner, Alerts alerts, ActivityLog activity, DataFolder folder, ILogger<BotsWorker> log) : BackgroundService
{
    private readonly System.Threading.Channels.Channel<BotNews> queue = System.Threading.Channels.Channel.CreateBounded<BotNews>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite });

    // Event alerts that say the same as an event of their own here.
    private static readonly string[] Told = ["alert:rl.job", "alert:rl.flow", "alert:dev.new", "alert:test"];

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        runner.Ended += (run, name) => Say(OfJob(run, name));
        alerts.Sent += (key, note) => Say(OfAlert(key, note));
        activity.Recorded += e => Say(OfActivity(e));
        await Task.WhenAll(Connecting(stop), Telling(stop));
    }

    private void Say(BotNews? news)
    {
        if (news is not null)
        {
            queue.Writer.TryWrite(news);
        }
    }

    private async Task Connecting(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await BotCommandLine.Take(folder, bots, activity, stop);
                await bots.ConnectAll(stop);
                await bots.ChangeTraps();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "The bots could not be connected");
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stop);
        }
    }

    private async Task Telling(CancellationToken stop)
    {
        await foreach (var news in queue.Reader.ReadAllAsync(stop))
        {
            try
            {
                await bots.Tell(news);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "A bot could not post {Event}", news.Event);
            }
        }
    }

    public static BotNews OfJob(JobRun run, string name)
    {
        var failed = run.State == JobRunner.Failed;
        var on = run.Of > 0 ? failed && run.FailedOn.Count > 0 ? $"It failed on {run.FailedOn.Count} of {Computers(run.Of)}." : $"It ran on {Computers(run.Of)}." : "";
        var took = run.Finished is { } end && end - run.Started >= TimeSpan.FromMinutes(1) ? $"It took {(int) (end - run.Started).TotalMinutes} min." : "";
        var flow = run.Job.StartsWith(Workflows.RunPrefix); // a workflow's jobs run as one job run
        return new BotNews(flow ? failed ? Bots.FlowFailed : Bots.FlowDone : failed ? Bots.JobFailed : Bots.JobDone, new BotMessage($"{(flow ? "Workflow" : "Job")} {(failed ? "failed" : "completed")}: {name}", Lines(on, failed ? run.Problem : null, took, $"Started by {run.By}."), failed ? "bad" : "ok"));
    }

    public static BotNews? OfAlert(string key, MailNote note)
    {
        if (Told.Contains(key))
        {
            return null;
        }
        var over = note.Tone == "up";
        var line = note.Card?.Line.Replace(" {when}", "").Replace("{when}", "");
        return new BotNews(over ? Bots.AlertOver : Bots.Alert, new BotMessage(note.Card?.Title ?? note.Subject, Lines([line, .. note.Facts.Select(f => $"{f.Label}: {f.Value}")]), over ? "ok" : note.Tone == "down" ? "bad" : "warn"));
    }

    // People workflows and computers that ask to be let in are in the activity log as they happen.
    public static BotNews? OfActivity(ActivityEntry e) => e.Action switch
    {
        "ad.workflow.run" => e.Result == "ok" ? new BotNews(Bots.FlowDone, new BotMessage("Workflow completed", Lines($"{e.By}: {e.Title}."), "ok"))
            : new BotNews(Bots.FlowFailed, new BotMessage("Workflow failed", Lines($"{e.By}: {e.Title}.", e.Detail), "bad")),
        "workflow.failed" => new BotNews(Bots.FlowFailed, new BotMessage("Workflow failed", Lines($"{e.Title}.", e.Detail), "bad")),
        "client.join" when e.Title.EndsWith("pending approval", StringComparison.Ordinal) => new BotNews(Bots.PcWaiting, new BotMessage("New computer waiting for approval", Lines($"{e.Title}."), "warn")),
        _ => null,
    };

    private static string Computers(int n) => n == 1 ? "1 computer" : $"{n} computers";

    private static string Lines(params string?[] all) => string.Join("\n", all.Where(l => !string.IsNullOrWhiteSpace(l)));
}
