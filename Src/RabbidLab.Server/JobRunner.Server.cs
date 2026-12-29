namespace RabbidLab.Server;

public sealed partial class JobRunner
{
    internal const string WaitingForScan = "Waiting for the scan running now to finish.";

    private readonly HashSet<string> onServer = []; // runs with a scan or wake-up going, empty after a restart

    private bool StepOnServer(JobRun run)
    {
        var step = run.Steps[run.At];
        var isScan = run.Parts[run.At].Kind == Jobs.Scan;
        if (step.State == Waiting)
        {
            return BeginOnServer(run, step, isScan);
        }

        if (step.State == Running)
        {
            if (!IsHere(run))
            {
                step.State = Failed;
                step.Note = $"{Product.Title} restarted while this step ran.";
            }
            else if (!isScan || network.Busy)
            {
                return false; // a wake-up marks itself done
            }
            else
            {
                var found = network.LastFound == 1 ? "1 device" : $"{network.LastFound} devices";
                step.State = Done;
                step.Note = $"The scan finished: {found} answered. What it found is on the Network page.";
            }
        }

        NoLongerHere(run);
        step.Finished ??= Utc;
        if (step.State == Failed)
        {
            StopAfterFailure(run);
            return true;
        }

        run.At++;
        history.Save(run);
        return true;
    }

    private bool BeginOnServer(JobRun run, RunStep step, bool isScan)
    {
        if (isScan && network.Busy)
        {
            WaitForScan(run, step);
            return false;
        }

        if (!isScan)
        {
            step.State = Running;
            step.Started = Utc;
            StartWake(run);
            history.Save(run);
            return false;
        }

        var scan = run.Parts[run.At].Scan;
        if (ScanSteps.Problem(scan) is { } problem)
        {
            step.State = Failed;
            step.Started = Utc;
            step.Note = problem;
            StopAfterFailure(run);
            return true;
        }

        if (!network.Start(Starter(run), ScanSteps.Ranges(scan!), ScanSteps.Options(scan!)))
        {
            // somebody else's scan got in first
            WaitForScan(run, step);
            return false;
        }

        Here(run);
        step.State = Running;
        step.Started = Utc;
        step.Note = null;
        history.Save(run);
        return false;
    }

    private void WaitForScan(JobRun run, RunStep step)
    {
        if (step.Note == WaitingForScan)
        {
            return;
        }

        step.Note = WaitingForScan;
        history.Save(run);
    }

    private void Here(JobRun run)
    {
        lock (onServer)
        {
            onServer.Add(run.Id);
        }
    }

    private bool IsHere(JobRun run)
    {
        lock (onServer)
        {
            return onServer.Contains(run.Id);
        }
    }

    private void NoLongerHere(JobRun run)
    {
        lock (onServer)
        {
            onServer.Remove(run.Id);
        }
    }

    private void StartWake(JobRun run)
    {
        var computers = run.Clients.Select(clients.Find).OfType<Client>().ToList();
        Here(run);
        _ = Task.Run(() => Wake(run.Id, computers));
    }

    // never fails the run, computers that are already on don't care
    private async Task Wake(string id, List<Client> computers)
    {
        string note;
        try
        {
            note = await SendWakeUps(computers);
        }
        catch (Exception e)
        {
            note = $"The wake-up could not be sent: {e.Message}";
        }

        lock (moving)
        {
            if (history.Find(id) is { } run && run.At < run.Steps.Count)
            {
                run.Steps[run.At].End(Done, Utc, note);
            }
        }

        Poke();
    }

    private async Task<string> SendWakeUps(List<Client> computers)
    {
        if (computers.Count == 0)
        {
            return "No computers to wake.";
        }

        List<WakeResult> results = [];
        foreach (var some in computers.Chunk(Waker.Most))
        {
            results.AddRange(await waker.Wake(some, CancellationToken.None));
        }

        var sent = results.Count(result => result.Problem is null);
        var note = $"A wake-up was sent to {sent} of {computers.Count}.";
        if (results.Find(result => result.Problem is not null) is { } notSent)
        {
            note += $" {notSent.Computer}: {notSent.Problem}";
        }

        return note;
    }
}
