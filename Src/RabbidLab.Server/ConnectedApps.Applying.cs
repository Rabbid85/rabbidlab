namespace RabbidLab.Server;

public sealed partial class ConnectedApps
{
    // accounts first, then what goes in them, and what's taken away last
    private static readonly string[] Order = [AccessPlan.Create, AccessPlan.Add, AccessPlan.Drift];

    /// <summary>makes these changes from the plan as it stands now. stop is for the server going down, a closed page doesn't end it</summary>
    public Task<(int Done, int Failed)> Apply(IReadOnlyCollection<string> keys, string by, CancellationToken stop)
    {
        var picked = keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Apply(item => picked.Contains(item.Key), by, stop);
    }

    /// <summary>makes the changes that automatic rules owe</summary>
    public Task<(int Done, int Failed)> ApplyAutomatic(string by, CancellationToken stop) => Apply(item => item.Auto, by, stop);

    /// <summary>what a rule that was just saved owes</summary>
    public Task<(int Done, int Failed)> ApplyRule(string rule, string by, CancellationToken stop) =>
        Apply(item => item.Rule == rule && item.Kind != AccessPlan.Drift, by, stop);

    private async Task<(int Done, int Failed)> Apply(Func<PlanItem, bool> isPicked, string by, CancellationToken stop)
    {
        await oneAtATime.WaitAsync(stop);
        try
        {
            var now = await Look(stop);
            var items = now.Plan
                .Where(item => Order.Contains(item.Kind) && isPicked(item))
                .OrderBy(item => Array.IndexOf(Order, item.Kind))
                .ToList();
            if (items.Count == 0)
            {
                return (0, 0);
            }

            var run = new AccessRun(now, kinds, (kind, app) => LinkOf(kind, app.Settings, app.Secret));
            foreach (var item in items.TakeWhile(_ => !stop.IsCancellationRequested))
            {
                await run.Apply(item, stop);
            }

            Save(run, by);
            foreach (var app in items.Select(item => item.App).Distinct().TakeWhile(_ => !stop.IsCancellationRequested))
            {
                await SyncNow(app, by, stop);
            }

            return (run.Done, run.Failed);
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    // a new account keeps its match until the next sync brings it back under the same id
    private void Save(AccessRun run, string by) => Change(saved =>
    {
        foreach (var app in saved.Apps)
        {
            foreach (var line in run.Lines.Where(line => line.App == app.Id))
            {
                Note(app, by, line.Text, line.IsDone ? "done" : "failed");
            }

            app.Accounts.AddRange(run.NewAccounts.Where(made => made.App == app.Id).Select(made => made.Account));
        }

        return run;
    });
}
