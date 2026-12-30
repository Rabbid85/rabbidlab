namespace RabbidLab.Server;

/// <summary>every DC gets everything from every other, up to three times until nobody misses anything</summary>
public sealed partial class SyncEngine
{
    private const int Passes = 3;

    private sealed record DcRound(List<SyncDc> Dcs, SyncLogin Login, DateTime Since);

    private async Task<SyncScan> SyncDcs(SyncRun current, DcRound round, SyncScan before, CancellationToken stop)
    {
        var open = new Dictionary<string, IReplicaDc>(StringComparer.OrdinalIgnoreCase);
        try
        {
            // all of them first, so nobody gets asked to copy from one that's down
            foreach (var dc in round.Dcs)
            {
                if (await TryOpen(current, dc, round.Login, stop) is { } replica)
                {
                    open[dc.Name] = replica;
                }
            }

            var after = before;
            for (var pass = 1; pass <= Passes; pass++)
            {
                foreach (var name in open.Keys.Where(name => !current.IsBad(name)))
                {
                    await PullAll(current, name, open, pass, stop);
                }

                after = await tools.SyncScan(round.Dcs, round.Since, stop);
                if (!open.Keys.Any(name => !current.IsBad(name) && CountOn(after, name, SyncCompare.Pending) > 0))
                {
                    break;
                }
            }

            foreach (var dc in round.Dcs.Where(dc => !current.IsBad(dc.Name)))
            {
                Conclude(current, dc.Name, before, after);
            }

            Record(current, before, after, round.Dcs);
            return after;
        }
        finally
        {
            foreach (var replica in open.Values)
            {
                replica.Dispose();
            }
        }
    }

    private async Task<IReplicaDc?> TryOpen(SyncRun current, SyncDc dc, SyncLogin login, CancellationToken stop)
    {
        current.Move(dc.Name, 0.05, "Connecting");
        try
        {
            return await Task.Run(() => replicator.Open(dc.Host, login.User, login.Password), stop);
        }
        catch (Exception e)
        {
            var (said, advice) = SyncWhy.Explain(e);
            current.Fail(dc.Name, $"Unreachable: {said}", said, advice);
            current.AddProblem($"{dc.Name}: {said}.");
            return null;
        }
    }

    // one partner that fails doesn't stop the others
    private static async Task PullAll(SyncRun current, string name, Dictionary<string, IReplicaDc> open, int pass, CancellationToken stop)
    {
        string? problem = null;
        try
        {
            var replica = open[name];
            var steps = await Task.Run(() => StepsOf(replica, open), stop);
            for (var i = 0; i < steps.Count; i++)
            {
                var (partition, partner) = steps[i];
                var what = $"{SyncWhy.Part(partition)} from {SyncWhy.Short(partner)}";
                current.Move(name, (i + 0.5) / steps.Count, $"Replicating {what}{(pass > 1 ? $" (pass {pass})" : "")}");
                try
                {
                    await Task.Run(() => replica.Pull(partition, partner), stop);
                }
                catch (Exception e)
                {
                    var (said, advice) = SyncWhy.Explain(e);
                    problem ??= said;
                    current.Note(name, $"{said} (replicating {what})", advice);
                }
            }
        }
        catch (Exception e)
        {
            // it wouldn't even say who its partners are
            var (said, advice) = SyncWhy.Explain(e);
            problem = said;
            current.Note(name, said, advice);
        }

        if (problem is null)
        {
            current.Move(name, 1, "Verifying");
            return;
        }

        current.Fail(name, $"Failed: {problem}");
        current.AddProblem($"{name}: {problem}.");
    }

    private static List<(string Partition, string Partner)> StepsOf(IReplicaDc replica, Dictionary<string, IReplicaDc> open) =>
    [
        .. replica.Partitions.SelectMany(partition => replica
            .From(partition)
            .Where(partner => open.ContainsKey(SyncWhy.Short(partner)))
            .Select(partner => (partition, partner))),
    ];

    private static void Conclude(SyncRun current, string name, SyncScan before, SyncScan after)
    {
        var missing = CountOn(after, name, SyncCompare.Pending);
        if (missing > 0)
        {
            var changes = Changes(missing);
            current.Fail(
                name,
                $"{changes} still pending",
                $"{changes} {(missing == 1 ? "was" : "were")} still pending after three replication passes.",
                "Its replication partners may not have these changes yet. Run repadmin /showrepl on this domain controller to check its inbound partners.");
            current.AddProblem($"{name} is still missing {missing}.");
            return;
        }

        var got = CountOn(before, name, SyncCompare.Pending) + CountOn(before, name, SyncCompare.Unknown);
        current.Succeed(name, got == 0 ? "Already in sync" : $"Replicated {Changes(got)}");
    }

    private void Record(SyncRun current, SyncScan before, SyncScan after, List<SyncDc> dcs)
    {
        var events = new List<SyncEvent>();
        var old = before.Changes.ToDictionary(change => change.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var change in after.Changes)
        {
            var then = old.GetValueOrDefault(change.Id)?.Places;
            foreach (var dc in dcs)
            {
                var wasMissing = IsMissing(then?.GetValueOrDefault(dc.Name));
                var now = change.Places.GetValueOrDefault(dc.Name);
                if (wasMissing && now == SyncCompare.Ok)
                {
                    events.Add(NewEvent(change, change.On ?? "?", dc.Name, SyncCompare.Ok, null));
                }
                else if (IsMissing(now) && current.Part(dc.Name) is { IsBad: true } part)
                {
                    events.Add(NewEvent(change, change.On ?? "?", dc.Name, "bad", part.Error));
                }
            }
        }

        current.AddCopied(events.Count(copy => copy.S == SyncCompare.Ok));
        Keep(events);
    }

    private static bool IsMissing(string? place) => place is SyncCompare.Pending or SyncCompare.Unknown;

    private static int CountOn(SyncScan scan, string dc, string place) =>
        scan.Changes.Count(change => change.Places.GetValueOrDefault(dc) == place);

    private static string Changes(int count) => PlainText.Count(count, "change", "changes");
}
