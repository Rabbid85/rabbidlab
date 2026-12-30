namespace RabbidLab.Server;

/// <summary>Microsoft 365, through our client on the server Entra Connect runs on</summary>
public sealed partial class SyncEngine
{
    private const string NotYet = "notyet";

    private static readonly TimeSpan StartWithin = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan KeepSentFor = TimeSpan.FromDays(7);

    private async Task SyncM365(SyncRun current, SyncScan scan, DateTime since, CancellationToken stop)
    {
        if (await tools.EntraServer(stop) is not { } server)
        {
            current.SkipM365();
            return;
        }

        var client = FindClient(server);
        if (NotReady(server, client) is { } notReady)
        {
            current.Fail(SyncRun.M365, notReady.Label, notReady.Error, notReady.Advice);
            current.AddProblem($"Microsoft 365: {notReady.Error}");
            return;
        }

        var started = DateTime.UtcNow;
        var said = await RunOn(client!, server, current, stop);
        Update(saved => saved.Entra = new SyncEntraFile
        {
            Server = server,
            At = started,
            Ok = said.Ok,
            Error = said.Error,
            Next = said.Next,
            Sent = said.Sent,
            Full = current.Full,
        });
        if (!said.Ok)
        {
            current.Fail(SyncRun.M365, $"Failed: {said.Error}", said.Error);
            current.AddProblem($"Microsoft 365: {said.Error}");
            return;
        }

        RecordSent(scan, started, since);
        var exported = said.Sent is { } sent ? $" ({Changes(sent)} exported)" : "";
        current.Succeed(SyncRun.M365, $"Synced at {{at}}{exported}");
    }

    private Client? FindClient(string server) =>
        clients.All().FirstOrDefault(client =>
            client.Approved is not null && SyncWhy.Short(client.Computer).Equals(server, StringComparison.OrdinalIgnoreCase));

    private SyncPart? NotReady(string server, Client? client)
    {
        if (client is null)
        {
            return SyncPart.Bad(
                "Client not installed",
                $"{Product.Title} syncs Microsoft 365 through its client on {server}.",
                $"Install the {Product.Title} client on {server} from Devices.");
        }

        return clients.IsOnline(client)
            ? null
            : SyncPart.Bad(
                "Client offline",
                $"The client on {server} has not checked in recently.",
                $"Check that {server} is online and the {Product.Title} client service is running.");
    }

    private async Task<SyncEntra.Said> RunOn(Client client, string server, SyncRun current, CancellationToken stop)
    {
        var step = new JobStep
        {
            Title = "Sync Entra Connect",
            Text = SyncEntra.Script(current.Full),
            Minutes = current.Full ? 180 : 20,
        };
        var title = $"Sync Microsoft 365 ({(current.Full ? "full" : "delta")})";
        var job = jobs.Add(new NewDeviceJob(current.By, DeviceJobs.Script, title, [step], StartWithin), [client]);
        var state = await WaitFor(job.Id, server, current, step.Minutes + StartWithin.TotalMinutes, stop);
        return state switch
        {
            DeviceJobs.Done or DeviceJobs.Failed => SyncEntra.Read(jobs.Output(job.Id, client.Id)?.FirstOrDefault()),
            DeviceJobs.Waiting or DeviceJobs.Running => new SyncEntra.Said(false, $"The sync on {server} timed out."),
            _ => new SyncEntra.Said(false, $"The client on {server} did not run the job ({state})."),
        };
    }

    private async Task<string> WaitFor(string job, string server, SyncRun current, double minutes, CancellationToken stop)
    {
        // nobody says how far it is, so the flask creeps up and never quite gets there
        var usualSeconds = current.Full ? 600 : 60;
        var started = DateTime.UtcNow;
        while (true)
        {
            var state = jobs.Read(all => all.FirstOrDefault(one => one.Id == job)?.Targets.FirstOrDefault()?.State) ?? DeviceJobs.Failed;
            var waited = DateTime.UtcNow - started;
            if (!DeviceJobs.IsOpen(state) || waited.TotalMinutes > minutes)
            {
                return state;
            }

            var label = state == DeviceJobs.Waiting ? $"Waiting for the client on {server}" : $"Running sync on {server}";
            current.Move(SyncRun.M365, 0.95 * (1 - Math.Exp(-waited.TotalSeconds / usualSeconds)), label);
            await Task.Delay(1000, stop);
        }
    }

    // it could only send what was made before it started and had reached every DC
    private void RecordSent(SyncScan scan, DateTime started, DateTime since)
    {
        var events = new List<SyncEvent>();
        Update(saved =>
        {
            foreach (var change in scan.Changes.Where(change => change.At <= started && GoesToM365(change)))
            {
                var key = KeyOf(change);
                if (saved.Sent.GetValueOrDefault(key) == SyncCompare.Ok)
                {
                    continue;
                }

                var isEverywhere = change.Places.Values.All(place => place is SyncCompare.Ok or SyncCompare.Origin);
                saved.Sent[key] = isEverywhere ? SyncCompare.Ok : NotYet;
                var why = isEverywhere
                    ? null
                    : "This change had not replicated to every domain controller yet, so Entra Connect may not have exported it.";
                var sent = NewEvent(change, "Entra Connect", "Microsoft 365", saved.Sent[key], why);
                sent.M = true;
                events.Add(sent);
            }

            foreach (var old in saved.Sent.Keys.Where(key => TimeIn(key) < since - KeepSentFor).ToList())
            {
                saved.Sent.Remove(old);
            }
        });
        Keep(events);
    }
}
