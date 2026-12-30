namespace RabbidLab.Server;

public sealed partial class Workflows
{
    /// <summary>a computer that keeps dropping off doesn't start the same one every time</summary>
    public static readonly TimeSpan Again = TimeSpan.FromMinutes(10);

    /// <summary>everything reconnects after a server restart, that's not coming online</summary>
    public static readonly TimeSpan Settling = TimeSpan.FromMinutes(5);

    private readonly Dictionary<(string Workflow, string Client), DateTime> started = [];
    private readonly DateTime since = clock.GetUtcNow().UtcDateTime;

    /// <summary>its policy can leave a workflow out too</summary>
    public bool Fits(Workflow workflow, Client client) =>
        jobs.Takes(workflow, client) && !policies.For(client).NoWorkflows.Contains(workflow.Id);

    /// <summary>something happened to a computer, run what starts on it</summary>
    public void Happened(string trigger, Client client, Func<Workflow, bool>? only = null)
    {
        if (client.Approved is null)
        {
            return;
        }

        var waiting = All().Where(workflow => workflow is { On: true, Unpublished: false } && workflow.When == trigger);
        foreach (var workflow in waiting.Where(workflow => only is null || only(workflow)))
        {
            if (Fits(workflow, client) && IsNotTooSoon(workflow, client))
            {
                Run(workflow, [client]);
            }
        }
    }

    private bool IsNotTooSoon(Workflow workflow, Client client)
    {
        lock (started)
        {
            if (started.TryGetValue((workflow.Id, client.Id), out var last) && Now - last < Again)
            {
                return false;
            }

            started[(workflow.Id, client.Id)] = Now;
            return true;
        }
    }

    public void CameOnline(Client client)
    {
        if (Now - since >= Settling)
        {
            Happened(Online, client);
        }
    }

    /// <summary>only what's new since the last inventory starts anything</summary>
    public void InventoryChanged(Client client, DeviceInventory? before, DeviceInventory after)
    {
        if (after.MissingChecked is not null && IsMissingUpdates(after) && !IsMissingUpdates(before))
        {
            Happened(NeedsUpdates, client);
        }

        if (after.RestartNeeded && before?.RestartNeeded != true)
        {
            Happened(NeedsRestart, client);
        }

        if (after.FreeOnC() is { } free)
        {
            var freeBefore = before?.FreeOnC();
            Happened(LowDisk, client, workflow => free < workflow.Below && !(freeBefore < workflow.Below));
        }
    }

    // antivirus definitions come out all day, those don't count
    private static bool IsMissingUpdates(DeviceInventory? inventory) =>
        inventory?.Missing.Any(update => !update.Definition) == true;

    /// <summary>the approved computers it's for, of the ones this person works on</summary>
    public IReadOnlyList<Client> For(Workflow workflow, Func<Client, bool> isTheirs) =>
        [.. clients.All().Where(client => client.Approved is not null && Fits(workflow, client) && isTheirs(client))];

    /// <summary>run it by hand, null when there was nothing to run or nowhere to run it</summary>
    public string? RunNow(Workflow workflow, string by, Func<Client, bool> isTheirs) => Run(workflow, For(workflow, isTheirs), by);

    private string? Run(Workflow workflow, IReadOnlyList<Client> computers, string? by = null)
    {
        if (computers.Count == 0)
        {
            return null;
        }

        var picked = workflow.Steps.Select(step => jobs.Find(step.Job)).OfType<Job>().ToList();
        if (picked.Count < workflow.Steps.Count)
        {
            RecordNotRun(workflow, "one of its jobs was deleted");
            return null;
        }

        // the job may have got its reimage step after it went into the workflow
        List<JobPart> steps = [.. picked.SelectMany(job => job.Steps)];
        if (Jobs.Reimages(steps) && by is null && workflow.When != Approved)
        {
            RecordNotRun(workflow, "its job reimages computers, which only an approval may start");
            return null;
        }

        var wanted = new StepsToRun(RunPrefix + workflow.Id, workflow.Name, steps);
        var run = runner.RunSteps(wanted, [.. computers.Select(client => client.Id)], by ?? JobRunner.ByWorkflow);
        Change(workflow.Id, saved =>
        {
            saved.LastRun = Now;
            saved.LastJobRun = run.Id;
        });

        var what = $"The workflow {workflow.Name} started on {Computers(computers)}";
        log.Record(by ?? "Workflow", null, "clients", "workflow.run", what, "ok", $"Run {run.Id}", target: Computers(computers));
        return run.Id;
    }

    private void RecordNotRun(Workflow workflow, string why) => log.Record(
        "Workflow",
        null,
        "clients",
        "workflow.failed",
        $"The workflow {workflow.Name} did not run because {why}",
        "failed",
        target: workflow.Name);

    /// <summary>by name when there are a few, a number when there are many</summary>
    public static string Computers(IReadOnlyList<Client> computers)
    {
        if (computers.Count is > 0 and <= 3)
        {
            return string.Join(", ", computers.Select(client => client.Computer));
        }

        return computers.Count == 0 ? "no computers" : $"{computers.Count} computers";
    }
}
