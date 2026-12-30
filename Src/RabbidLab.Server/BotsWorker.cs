using System.Threading.Channels;

namespace RabbidLab.Server;

/// <summary>keeps the bots connected, and passes on what Rabbid Lab and the bots do</summary>
public sealed class BotsWorker(
    Bots bots,
    JobRunner runner,
    Alerts alerts,
    ActivityLog activity,
    DataFolder folder,
    ILogger<BotsWorker> log) : BackgroundService
{
    private static readonly TimeSpan Round = TimeSpan.FromSeconds(30);

    // alerts that say the same as an event of their own here
    private static readonly string[] SaidAlready =
    [
        "alert:rl.job",
        "alert:rl.flow",
        "alert:dev.new",
        "alert:test",
    ];

    private readonly Channel<BotNews> queue = System.Threading.Channels.Channel.CreateBounded<BotNews>(new BoundedChannelOptions(500)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
    });

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        runner.Ended += (run, name) => Queue(OfJob(run, name));
        alerts.Sent += (key, note) => Queue(OfAlert(key, note));
        activity.Recorded += entry => Queue(OfActivity(entry));
        bots.Did += Queue;
        await Task.WhenAll(KeepConnected(stop), PassOnNews(stop));
    }

    private void Queue(BotNews? news)
    {
        if (news is not null)
        {
            queue.Writer.TryWrite(news);
        }
    }

    private async Task KeepConnected(CancellationToken stop)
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
            await Task.Delay(Round, stop);
        }
    }

    private async Task PassOnNews(CancellationToken stop)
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
        var hasFailed = run.State == JobRunner.Failed;

        // a workflow's jobs run as one job run
        var isWorkflow = run.Job.StartsWith(Workflows.RunPrefix);
        var what = isWorkflow ? "Workflow" : "Job";
        var by = $"Started by {PersonName.Shown(run.By)}.";
        var lines = Lines(WhereRan(run, hasFailed), hasFailed ? run.Problem : null, HowLong(run), by);
        if (hasFailed)
        {
            return new BotNews(isWorkflow ? Bots.FlowFailed : Bots.JobFailed, new BotMessage($"{what} failed: {name}", lines, "bad"));
        }
        return new BotNews(isWorkflow ? Bots.FlowDone : Bots.JobDone, new BotMessage($"{what} completed: {name}", lines, "ok"));
    }

    private static string? WhereRan(JobRun run, bool hasFailed)
    {
        if (run.Of == 0)
        {
            return null;
        }

        var computers = run.Of == 1 ? "1 computer" : $"{run.Of} computers";
        return hasFailed && run.FailedOn.Count > 0
            ? $"It failed on {run.FailedOn.Count} of {computers}."
            : $"It ran on {computers}.";
    }

    private static string? HowLong(JobRun run)
    {
        var took = run.Finished - run.Started;
        return took >= TimeSpan.FromMinutes(1) ? $"It took {(int) took.Value.TotalMinutes} min." : null;
    }

    public static BotNews? OfAlert(string key, MailNote note)
    {
        if (SaidAlready.Contains(key))
        {
            return null;
        }

        var line = note.Card?.Line.Replace(" {when}", "").Replace("{when}", "");
        var lines = Lines([line, .. note.Facts.Select(fact => $"{fact.Label}: {fact.Value}")]);
        var title = note.Card?.Title ?? note.Subject;
        return note.Tone switch
        {
            "up" => new BotNews(Bots.AlertOver, new BotMessage(title, lines, "ok")),
            "down" => new BotNews(Bots.Alert, new BotMessage(title, lines, "bad")),
            _ => new BotNews(Bots.Alert, new BotMessage(title, lines, "warn")),
        };
    }

    private static string WhoDid(ActivityEntry entry) => $"{PersonName.Shown(entry.By)}: {entry.Title}.";

    // people workflows and computers that ask to be let in are in the activity log as they happen
    public static BotNews? OfActivity(ActivityEntry entry) => entry.Action switch
    {
        "ad.workflow.run" when entry.Result == "ok" =>
            new BotNews(Bots.FlowDone, new BotMessage("Workflow completed", WhoDid(entry), "ok")),
        "ad.workflow.run" =>
            new BotNews(Bots.FlowFailed, new BotMessage("Workflow failed", Lines(WhoDid(entry), entry.Detail), "bad")),
        "workflow.failed" =>
            new BotNews(Bots.FlowFailed, new BotMessage("Workflow failed", Lines($"{entry.Title}.", entry.Detail), "bad")),
        "client.join" when entry.Title.EndsWith("pending approval", StringComparison.Ordinal) =>
            new BotNews(Bots.PcWaiting, new BotMessage("New computer waiting for approval", $"{entry.Title}.", "warn")),
        _ => null,
    };

    private static string Lines(params string?[] lines) => string.Join("\n", lines.Where(line => !string.IsNullOrWhiteSpace(line)));
}
