using System.Security.Cryptography;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>What a workflow runs, in its order: a job, with all its steps.</summary>
public sealed class WorkflowStep
{
    public string Kind { get; set; } = Workflows.RunJob;

    /// <summary>The job's id. Its steps run on the computer that started the workflow; the job's own computers and schedule are not used.</summary>
    public string? Job { get; set; }

    // From when a workflow had steps of its own: the script and its options, or the app. Read once (WorkflowJobs.cs).
    public string? Script { get; set; }
    public string? App { get; set; }
    public Dictionary<string, List<string>>? Set { get; set; }
}

/// <summary>A workflow for computers: what starts it, which computers can, and the jobs that run then, on the computer that started it.</summary>
public sealed class Workflow : IRunsOn
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public bool On { get; set; }

    /// <summary>What starts it (Workflows.Approved and the rest).</summary>
    public string When { get; set; } = Workflows.Approved;

    /// <summary>Free space on C: below this many percent.</summary>
    public int Below { get; set; } = 10;

    /// <summary>The computers that can start it (IRunsOn).</summary>
    public List<string>? Groups { get; set; }
    public List<string>? Clients { get; set; }
    public string If { get; set; } = RunsOn.Always;
    public string? IfText { get; set; }

    public List<WorkflowStep> Steps { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
    public DateTime? LastRun { get; set; }
    public string? LastJobRun { get; set; }

    /// <summary>Changes saved but not published: computers keep running the fields above until it is published. Null when there are none.</summary>
    public WorkflowDraft? Draft { get; set; }

    /// <summary>Made but never published: it runs nowhere, not even by hand, until it is.</summary>
    public bool Unpublished { get; set; }

    // From when a workflow could run on a schedule, and from before groups: read once (WorkflowJobs.cs, Workflows.TiersToGroups).
    public List<int>? Days { get; set; }
    public string? Time { get; set; }
    public string? LastSlot { get; set; }
    public int? Tier { get; set; }
}

/// <summary>What a workflow will be once its draft is published: everything that can be edited, and who saved it when.</summary>
public sealed class WorkflowDraft : IRunsOn
{
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public string When { get; set; } = Workflows.Approved;
    public int Below { get; set; } = 10;
    public List<string>? Groups { get; set; }
    public List<string>? Clients { get; set; }
    public string If { get; set; } = RunsOn.Always;
    public string? IfText { get; set; }
    public List<WorkflowStep> Steps { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }

    // From when a workflow could run on a schedule.
    public List<int>? Days { get; set; }
    public string? Time { get; set; }
}

public sealed class WorkflowsFile
{
    public List<Workflow> Workflows { get; set; } = [];
}

/// <summary>What the page sends to add or change a workflow. All asks for every computer, in place of Groups and Clients. Publish false keeps the changes a draft; left out, they go live at once.</summary>
public sealed record WorkflowForm(string? Id, string? Name, string? About, bool On, string? When, int? Below, List<string>? Jobs, bool All = false, List<string>? Groups = null, List<string>? Clients = null,
    string? If = null, string? IfText = null, bool? Publish = null);

/// <summary>Workflows for computers (workflows.json). One starts when something happens to a computer (approved, back online, updates missing, restart needed, C: low) and runs its jobs there, in order, as one job run (JobRunner).</summary>
public sealed class Workflows(DataFolder folder, TimeProvider clock, Jobs jobs, JobRunner runner, Clients clients, ActivityLog log, DevicePolicies policies)
{
    /// <summary>What its job runs are kept under, before the workflow's id.</summary>
    public const string RunPrefix = "workflow-";

    public const string Approved = "approved";
    public const string Online = "online";
    public const string NeedsUpdates = "updates";
    public const string NeedsRestart = "restart";
    public const string LowDisk = "disk";
    public static readonly IReadOnlyList<string> Triggers = [Approved, Online, NeedsUpdates, NeedsRestart, LowDisk];

    public const string RunJob = "job";

    public const int MaxWorkflows = 100;
    public const int MaxJobs = 20;

    /// <summary>Minimum gap before the same workflow starts again on the same computer, so a flapping computer doesn't run it over and over.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromMinutes(10);

    /// <summary>After this server starts, every computer comes back at once: that isn't each of them coming online.</summary>
    public static readonly TimeSpan Settling = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<WorkflowsFile> file = folder.Json<WorkflowsFile>("workflows.json", Json);
    private readonly Dictionary<(string Workflow, string Client), DateTime> started = [];
    private readonly DateTime since = clock.GetUtcNow().UtcDateTime;

    /// <summary>The file itself, for turning what other versions kept into jobs (WorkflowJobs.cs).</summary>
    internal JsonFile<WorkflowsFile> File => file;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public IReadOnlyList<Workflow> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Workflows.OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public Workflow? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Workflows.FirstOrDefault(w => w.Id == id);
        }
    }

    /// <summary>The workflows that run a job, published or in a draft.</summary>
    public IReadOnlyList<Workflow> Including(string job) => [.. All().Where(w => w.Steps.Concat(w.Draft?.Steps ?? []).Any(s => s.Job == job))];

    /// <summary>The names of the jobs it runs, in order.</summary>
    public IReadOnlyList<string> JobNames(IEnumerable<WorkflowStep> steps) => [.. steps.Select(s => jobs.Find(s.Job)?.Name ?? "(deleted job)")];

    /// <summary>Whether these jobs erase the computers they run on.</summary>
    public bool Reimages(IEnumerable<WorkflowStep> steps) => steps.Any(s => jobs.Find(s.Job) is { } job && Jobs.Reimages(job.Steps));

    // Why these can't be a workflow's jobs, or null.
    private string? JobsProblem(WorkflowForm form)
    {
        var ids = form.Jobs ?? [];
        if (ids.Count is 0 or > MaxJobs)
        {
            return ids.Count == 0 ? "Add at least one job." : $"Workflows can run up to {MaxJobs} jobs.";
        }
        var its = ids.Select(jobs.Find).ToList();
        if (its.Contains(null))
        {
            return "One of the jobs no longer exists. Remove it from the workflow.";
        }
        if (its.FirstOrDefault(j => !Jobs.UsesComputers(j!)) is { } scans)
        {
            return $"The job {scans.Name} only scans the network, so a workflow for computers cannot run it.";
        }
        var erasing = its.Where(j => Jobs.Reimages(j!.Steps)).ToList();
        if (erasing.Count > 1)
        {
            return "A workflow can run one job that reimages computers.";
        }
        return erasing.Count == 1 && form.When != Approved ? $"The job {erasing[0]!.Name} reimages computers. A workflow that runs it can only start when a computer is approved." : null;
    }

    /// <summary>Adds a workflow, or changes the one with this id. make: the id a new one gets, from an import. A disabled one can wait for its computers.</summary>
    public (Workflow? Workflow, string? Problem) Save(WorkflowForm form, string by, string? make = null)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > Jobs.MaxName)
        {
            return (null, name.Length == 0 ? "Name is required." : $"Names can be up to {Jobs.MaxName} characters.");
        }
        var about = form.About?.Trim() ?? "";
        if (about.Length > Jobs.MaxAbout)
        {
            return (null, $"The description can be up to {Jobs.MaxAbout} characters.");
        }
        if (!Triggers.Contains(form.When))
        {
            return (null, "Select what starts the workflow.");
        }
        var (inGroups, single) = jobs.On(form.All, form.Groups, form.Clients);
        if (form.On && !form.All && inGroups!.Count + single!.Count == 0)
        {
            return (null, "Add at least one computer or group.");
        }
        if (single?.Count > Jobs.MaxPicked)
        {
            return (null, $"You can add up to {Jobs.MaxPicked} computers one by one. Add a group for more.");
        }
        if ((RunsOn.Problem(form.If, form.IfText) ?? JobsProblem(form)) is { } problem)
        {
            return (null, problem);
        }
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Workflows.Any(w => w.Id != form.Id && (string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase) || string.Equals(w.Draft?.Name, name, StringComparison.OrdinalIgnoreCase))))
            {
                return (null, $"A workflow named {name} already exists.");
            }
            var w = f.Workflows.FirstOrDefault(x => x.Id == form.Id);
            if (w is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, "That workflow no longer exists.");
                }
                if (f.Workflows.Count >= MaxWorkflows)
                {
                    return (null, $"You can have up to {MaxWorkflows} workflows.");
                }
                w = new Workflow { Id = make ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(), Unpublished = true };
                f.Workflows.Add(w);
            }
            var draft = new WorkflowDraft
            {
                Name = name, About = about.Length > 0 ? about : null, When = form.When!, Below = Math.Clamp(form.Below ?? 10, 1, 90), Groups = inGroups, Clients = single,
                If = form.If ?? RunsOn.Always, IfText = RunsOn.Kept(form.If, form.IfText), Steps = [.. form.Jobs!.Select(id => new WorkflowStep { Job = id })], By = by, Changed = Now,
            };
            // Turning it on or off is never a draft. The rest goes live now when published, or when nothing of it is live yet; otherwise it waits as the draft.
            w.On = form.On;
            if (form.Publish != false || w.Unpublished)
            {
                Apply(w, draft);
                w.Unpublished &= form.Publish == false;
            }
            else
            {
                w.Draft = draft;
            }
            file.Save(f);
            return (w, null);
        }
    }

    /// <summary>The draft becomes what computers run.</summary>
    internal static void Apply(Workflow w, WorkflowDraft d)
    {
        (w.Name, w.About, w.When, w.Below, w.If, w.IfText) = (d.Name, d.About, d.When, d.Below, d.If, d.IfText);
        (w.Steps, w.Groups, w.Clients, w.By, w.Changed, w.Draft) = (d.Steps, d.Groups, d.Clients, d.By, d.Changed, null);
    }

    /// <summary>Throws the draft away: computers go on running what is published.</summary>
    public Workflow? Discard(string id) => Change(id, w => w.Draft = null);

    /// <summary>How many things the draft changes: the name, the description, what starts it, which computers, each job added or taken out, and the order of the jobs.</summary>
    public static int Changes(Workflow w)
    {
        if (w.Draft is not { } d)
        {
            return 0;
        }
        List<string?> before = [.. w.Steps.Select(s => s.Job)], after = [.. d.Steps.Select(s => s.Job)];
        var added = after.ToList(); // what is left once each job the published version has is taken out
        var removed = before.Count(job => !added.Remove(job));
        var its = added.Count + removed;
        if (its == 0 && !before.SequenceEqual(after))
        {
            its = 1; // the same jobs in another order
        }
        static string Computers(IRunsOn on) => RunsOn.Everywhere(on) ? "all" : string.Join(",", (on.Groups ?? []).Order()) + "|" + string.Join(",", (on.Clients ?? []).Order());
        return (w.Name != d.Name ? 1 : 0) + (w.About != d.About ? 1 : 0) + (w.When != d.When || (d.When == LowDisk && w.Below != d.Below) ? 1 : 0)
            + (w.If != d.If || w.IfText != d.IfText ? 1 : 0) + (Computers(w) != Computers(d) ? 1 : 0) + its;
    }

    public Workflow? Enable(string id, bool on) => Change(id, w => w.On = on);

    public Workflow? Delete(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Workflows.FirstOrDefault(w => w.Id == id) is not { } gone)
            {
                return null;
            }
            f.Workflows.Remove(gone);
            file.Save(f);
            return gone;
        }
    }

    /// <summary>Tiers became groups: a workflow that ran on tier 2 runs on Workstations and Laptops, one that ran on tier 1 also on tier 1's group, and one that ran on every tier on every group.</summary>
    public void TiersToGroups()
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var old = f.Workflows.Where(w => w.Tier is not null).ToList();
            foreach (var w in old)
            {
                (w.Groups, w.Tier) = (w.Tier <= 0 ? null : w.Tier == 1 ? [DeviceGroups.WasTierOne, DeviceGroups.Workstations, DeviceGroups.Laptops] : [DeviceGroups.Workstations, DeviceGroups.Laptops], null);
            }
            if (old.Count > 0)
            {
                file.Save(f);
            }
        }
    }

    /// <summary>A deleted group leaves every workflow and draft.</summary>
    public void ForgetGroup(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var had = f.Workflows.Count(w => w.Groups?.Remove(id) == true) + f.Workflows.Count(w => w.Draft?.Groups?.Remove(id) == true);
            if (had > 0)
            {
                file.Save(f);
            }
        }
    }

    /// <summary>Whether a computer can start a workflow: it is one of its computers, and its device policy has the workflow ticked.</summary>
    public bool Fits(Workflow w, Client c) => jobs.Takes(w, c) && !policies.For(c).NoWorkflows.Contains(w.Id);

    /// <summary>Something happened to a computer: the workflows that start on it, and fit it, run on it.</summary>
    public void Happened(string trigger, Client c, Func<Workflow, bool>? which = null)
    {
        if (c.Approved is null)
        {
            return;
        }
        foreach (var w in All().Where(w => w.On && !w.Unpublished && w.When == trigger && (which?.Invoke(w) ?? true) && Fits(w, c)))
        {
            lock (started)
            {
                if (started.TryGetValue((w.Id, c.Id), out var last) && Now - last < Again)
                {
                    continue;
                }
                started[(w.Id, c.Id)] = Now;
            }
            Run(w, [c]);
        }
    }

    /// <summary>A computer checked in after being away. Not counted while everything comes back after this server started.</summary>
    public void CameOnline(Client c)
    {
        if (Now - since >= Settling)
        {
            Happened(Online, c);
        }
    }

    /// <summary>A computer sent its inventory: what's newly wrong with it since the one before starts its workflows.</summary>
    public void InventoryChanged(Client c, DeviceInventory? before, DeviceInventory after)
    {
        if (after.MissingChecked is not null && after.Missing.Any(u => !u.Definition) && before?.Missing.Any(u => !u.Definition) != true)
        {
            Happened(NeedsUpdates, c);
        }
        if (after.RestartNeeded && before?.RestartNeeded != true)
        {
            Happened(NeedsRestart, c);
        }
        if (FreeOnC(after) is { } free)
        {
            var was = before is null ? null : FreeOnC(before);
            Happened(LowDisk, c, w => free < w.Below && (was is null || was >= w.Below));
        }
    }

    /// <summary>Free space on the Windows drive, as a percentage; null when the computer didn't say.</summary>
    public static double? FreeOnC(DeviceInventory i) =>
        i.Disks.FirstOrDefault(d => d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase)) is { Total: > 0 } c ? 100.0 * c.Free / c.Total : null;

    /// <summary>The approved computers it is for now, of the ones someone works on.</summary>
    public IReadOnlyList<Client> For(Workflow w, Func<Client, bool>? mine = null) => [.. clients.All().Where(c => c.Approved is not null && Fits(w, c) && (mine?.Invoke(c) ?? true))];

    /// <summary>Runs it now on every approved computer it's for. The run's id, or null when there are no computers or one of its jobs is gone.</summary>
    public string? RunNow(Workflow w, string by, Func<Client, bool>? mine = null) => Run(w, For(w, mine), by);

    private string? Run(Workflow w, IReadOnlyList<Client> on, string? by = null)
    {
        if (on.Count == 0)
        {
            return null;
        }
        string? NotRun(string why, string? detail = null)
        {
            log.Record("Workflow", null, "clients", "workflow.failed", $"The workflow {w.Name} did not run{why}", "failed", detail);
            return null;
        }
        var its = w.Steps.Select(s => jobs.Find(s.Job)).ToList();
        if (its.Contains(null))
        {
            return NotRun(" because one of its jobs was deleted");
        }
        List<JobPart> parts = [.. its.SelectMany(j => j!.Steps)];
        // A job can change after a workflow includes it, so what starts one that reimages is checked again here.
        if (Jobs.Reimages(parts) && by is null && w.When != Approved)
        {
            return NotRun(" because its job reimages computers, which only an approval may start");
        }
        var (run, problem) = runner.RunSteps(RunPrefix + w.Id, w.Name, parts, [.. on.Select(c => c.Id)], by ?? JobRunner.ByWorkflow);
        if (run is null)
        {
            return NotRun("", problem);
        }
        Change(w.Id, x => (x.LastRun, x.LastJobRun) = (Now, run.Id));
        log.Record(by ?? "Workflow", null, "clients", "workflow.run", $"The workflow {w.Name} started on {Computers(on)}", "ok", $"Run {run.Id}");
        return run.Id;
    }

    /// <summary>The computers by name when they're few, otherwise how many.</summary>
    public static string Computers(IReadOnlyList<Client> on) => on.Count <= 3 ? string.Join(", ", on.Select(c => c.Computer)) : $"{on.Count} computers";

    private Workflow? Change(string id, Action<Workflow> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Workflows.FirstOrDefault(w => w.Id == id) is not { } w)
            {
                return null;
            }
            change(w);
            file.Save(f);
            return w;
        }
    }
}
