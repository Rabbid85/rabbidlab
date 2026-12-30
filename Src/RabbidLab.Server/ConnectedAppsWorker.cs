namespace RabbidLab.Server;

/// <summary>reads every app that isn't paused every 15 minutes, gives what automatic rules owe, and reports what somebody gave by hand</summary>
public sealed class ConnectedAppsWorker(
    ConnectedApps apps,
    ActivityLog log,
    TimeProvider clock,
    ILogger<ConnectedAppsWorker> logger) : BackgroundService
{
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(15);

    // null until the first look, that one only notes what's there already
    private HashSet<string>? known;

    /// <summary>one round</summary>
    public async Task Tick(CancellationToken stop)
    {
        var saved = apps.Read();
        if (saved.Apps.Count == 0)
        {
            known ??= [];
            return;
        }

        await apps.People(stop, fresh: true);
        foreach (var app in saved.Apps.Where(app => !app.Paused))
        {
            await apps.Sync(app.Id, Product.Title, stop);
        }

        if (saved.Rules.Exists(rule => rule.Mode == AccessRule.Automatic))
        {
            await apps.ApplyAutomatic(Product.Title, stop);
        }

        if (apps.HasPeople)
        {
            ReportGivenByHand(await apps.Plan(stop));
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var wait = FirstWait;
        while (!stop.IsCancellationRequested)
        {
            await Task.Delay(wait, clock, stop);
            wait = Every;
            try
            {
                await Tick(stop);
            }
            catch (Exception problem) when (problem is not OperationCanceledException)
            {
                logger.LogWarning(problem, "Connected apps could not be synced");
            }
        }
    }

    // each one goes in the activity log once, its alert comes from there
    private void ReportGivenByHand(List<PlanItem> plan)
    {
        var drift = plan.FindAll(item => item.Kind == AccessPlan.Drift);
        foreach (var item in drift)
        {
            if (known is not null && !known.Contains(item.Key))
            {
                var title = $"{item.UserName} has {item.GroupName} in {item.AppName} without a rule";
                log.Record(Product.Title, null, "apps", "apps.hand", title, "warning", item.Why, target: item.UserName);
            }
        }

        known = [.. drift.Select(item => item.Key)];
    }
}
