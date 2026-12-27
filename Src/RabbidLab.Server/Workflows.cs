using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>One step of a workflow: a script from the library, one of the built-in actions, or a job with all its steps.</summary>
public sealed class WorkflowStep
{
    public string Kind { get; set; } = Workflows.RunScript;

    /// <summary>The library script's id, for a script step.</summary>
    public string? Script { get; set; }

    /// <summary>The app's id on the Installs page, for an install step.</summary>
    public string? App { get; set; }

    /// <summary>The job's id, for a job step. Its steps run where the workflow runs; the job's own computers and schedule are not used.</summary>
    public string? Job { get; set; }

    /// <summary>What a script's options are set to (ScriptOptions.cs).</summary>
    public Dictionary<string, List<string>>? Set { get; set; }
}

/// <summary>A workflow: steps that run on computers automatically, on a trigger or a schedule, and only on computers that match.</summary>
public sealed class Workflow
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool On { get; set; }

    /// <summary>What starts it (Workflows.Approved and the rest).</summary>
    public string When { get; set; } = Workflows.Approved;

    /// <summary>On a schedule: the days of the week (0 is Sunday) and the time, by this server's clock.</summary>
    public List<int> Days { get; set; } = [];
    public string? Time { get; set; }

    /// <summary>Free space on C: below this many percent.</summary>
    public int Below { get; set; } = 10;

    /// <summary>Which computers it's for (Workflows.Always and the rest), and the words that takes.</summary>
    public string If { get; set; } = Workflows.Always;
    public string? IfText { get; set; }

    public List<WorkflowStep> Steps { get; set; } = [];
    public string? By { get; set; }
    public DateTime Changed { get; set; }
    public DateTime? LastRun { get; set; }

    /// <summary>The Devices job of its last run, or the job run when it has a job step.</summary>
    public string? LastJob { get; set; }
    public string? LastJobRun { get; set; }

    /// <summary>The scheduled time it last ran for, so one time runs once.</summary>
    public string? LastSlot { get; set; }

    /// <summary>The groups of computers it runs on: where every one of its steps worked for whoever saved it (DeviceGroups.cs). Null = every group, also the ones made later.</summary>
    public List<string>? Groups { get; set; }

    /// <summary>From before groups: the highest tier it ran on. Read once, when tiers become groups (Workflows.TiersToGroups).</summary>
    public int? Tier { get; set; }

    /// <summary>Changes saved but not published: computers keep running the fields above until it is published. Null when there are none.</summary>
    public WorkflowDraft? Draft { get; set; }

    /// <summary>Made but never published: it runs nowhere, not even by hand or from a job, until it is.</summary>
    public bool Unpublished { get; set; }
}

/// <summary>What a workflow will be once its draft is published: everything that can be edited, and who saved it when.</summary>
public sealed class WorkflowDraft
{
    public string Name { get; set; } = "";
    public string When { get; set; } = Workflows.Approved;
    public List<int> Days { get; set; } = [];
    public string? Time { get; set; }
    public int Below { get; set; } = 10;
    public string If { get; set; } = Workflows.Always;
    public string? IfText { get; set; }
    public List<WorkflowStep> Steps { get; set; } = [];
    public List<string>? Groups { get; set; }
    public string? By { get; set; }
    public DateTime Changed { get; set; }
}

public sealed class WorkflowsFile
{
    public List<Workflow> Workflows { get; set; } = [];
}

/// <summary>What the page sends to add or change a workflow. Publish false keeps the changes a draft; left out, they go live at once, as before drafts.</summary>
public sealed record WorkflowForm(string? Id, string? Name, bool On, string? When, List<int>? Days, string? Time, int? Below, string? If, string? IfText, List<WorkflowStep>? Steps, bool? Publish = null);

/// <summary>Workflows (workflows.json). One starts on a trigger (approved, back online, updates missing, restart needed, C: low) or on a schedule. Its steps are queued as one job (DeviceJobs) and stop at the first failure.
/// One with a job step runs as a job run instead (JobRunner), which can wait for a restart or for Windows to be installed again.</summary>
public sealed class Workflows(DataFolder folder, TimeProvider clock, DeviceScripts scripts, DeviceApps apps, DeviceJobs jobs, Clients clients, ActivityLog log, DeviceGroups groups, DevicePolicies policies,
    SetupStore setups, Func<Jobs> library, Func<JobRunner> runner)
{
    /// <summary>What its job runs are kept under, before the workflow's id.</summary>
    public const string RunPrefix = "workflow-";

    public const string Approved = "approved";
    public const string Schedule = "schedule";
    public const string Online = "online";
    public const string NeedsUpdates = "updates";
    public const string NeedsRestart = "restart";
    public const string LowDisk = "disk";
    public static readonly IReadOnlyList<string> Triggers = [Approved, Schedule, Online, NeedsUpdates, NeedsRestart, LowDisk];

    public const string Always = "always";
    public const string NameLike = "name";
    public const string WindowsHas = "windows";
    public const string WindowsHasNot = "notwindows";
    public const string NobodySignedIn = "nobody";
    public static readonly IReadOnlyList<string> Conditions = [Always, NameLike, WindowsHas, WindowsHasNot, NobodySignedIn];

    public const string RunScript = "script";
    public const string InstallUpdates = "updates";
    public const string Restart = "restart";
    public const string RestartIfNeeded = "restart-if-needed";
    public const string InstallApp = "install";
    public const string RunJob = "job";
    public static readonly IReadOnlyList<string> StepKinds = [RunScript, InstallUpdates, Restart, RestartIfNeeded, InstallApp, RunJob];

    public const int MaxWorkflows = 100;
    public const int MaxSteps = 20;

    /// <summary>How long a computer that was offline has to take what a workflow queued for it.</summary>
    public static readonly TimeSpan EventLife = TimeSpan.FromHours(24);
    public static readonly TimeSpan ScheduleLife = TimeSpan.FromHours(4);

    /// <summary>Minimum gap before the same workflow starts again on the same computer, so a flapping computer doesn't run it over and over.</summary>
    public static readonly TimeSpan Again = TimeSpan.FromMinutes(10);

    /// <summary>After this server starts, every computer comes back at once: that isn't each of them coming online.</summary>
    public static readonly TimeSpan Settling = TimeSpan.FromMinutes(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<WorkflowsFile> file = folder.Json<WorkflowsFile>("workflows.json", Json);
    private readonly Dictionary<(string Workflow, string Client), DateTime> started = [];
    private readonly DateTime since = clock.GetUtcNow().UtcDateTime;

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

    /// <summary>The workflows a library script is a step of, published or in a draft.</summary>
    public IReadOnlyList<Workflow> Using(string script) => [.. All().Where(w => w.Steps.Concat(w.Draft?.Steps ?? []).Any(s => s.Kind == RunScript && s.Script == script))];

    /// <summary>The workflows that install an app from the Installs page.</summary>
    public IReadOnlyList<Workflow> Installing(string app) => [.. All().Where(w => w.Steps.Concat(w.Draft?.Steps ?? []).Any(s => s.Kind == InstallApp && s.App == app))];

    /// <summary>The workflows that run a job, published or in a draft.</summary>
    public IReadOnlyList<Workflow> Including(string job) => [.. All().Where(w => w.Steps.Concat(w.Draft?.Steps ?? []).Any(s => s.Kind == RunJob && s.Job == job))];

    private Job? JobOf(WorkflowStep s) => s.Kind == RunJob ? library().Find(s.Job) : null;

    /// <summary>The name of the job a step runs, or null when it was deleted or the step runs no job.</summary>
    public string? JobName(WorkflowStep s) => JobOf(s)?.Name;

    /// <summary>Whether these steps erase the computers they run on: a job among them does.</summary>
    public bool Reimages(IEnumerable<WorkflowStep> steps) => steps.Any(s => JobOf(s) is { } job && Jobs.Reimages(job.Steps));

    // Why these steps can't be a workflow's because of the jobs in them, or null.
    private string? JobProblem(WorkflowForm form, List<WorkflowStep> steps)
    {
        if (!steps.Any(s => s.Kind == RunJob))
        {
            return null;
        }
        foreach (var step in steps.Where(s => s.Kind == RunJob))
        {
            if (JobOf(step) is not { } job)
            {
                return "Select a job for each Run a job step.";
            }
            if (job.Steps.Any(s => s.Kind == Jobs.RunWorkflow))
            {
                return $"The job {job.Name} runs a workflow, so a workflow cannot run it.";
            }
        }
        bool Runs(JobPart s) => s.Kind == Jobs.RunWorkflow && s.Pick == form.Id;
        if (library().All().FirstOrDefault(j => j.Steps.Any(Runs)) is { } user)
        {
            return $"The job {user.Name} runs this workflow, so this workflow cannot run a job.";
        }
        if (setups.Blocks().FirstOrDefault(b => b.Steps.Any(Runs)) is { } block)
        {
            return $"The block {block.Name} under Imaging runs this workflow, so this workflow cannot run a job.";
        }
        if (steps.Where(s => JobOf(s) is { } job && Jobs.Reimages(job.Steps)).ToList() is not { Count: > 0 } erasing)
        {
            return null;
        }
        if (erasing.Count > 1)
        {
            return "A workflow can run one job that reimages computers.";
        }
        if (form.When is not (Approved or Schedule))
        {
            return $"The job {JobOf(erasing[0])!.Name} reimages computers. A workflow that runs it can start when a computer is approved, or on a schedule.";
        }
        return form.When == Schedule && form.If is null or Always or NobodySignedIn
            ? $"The job {JobOf(erasing[0])!.Name} reimages computers. On a schedule, choose which computers by name or Windows edition." : null;
    }

    /// <summary>Adds a workflow, or changes the one with this id.</summary>
    public (Workflow? Workflow, string? Problem) Save(WorkflowForm form, string by, IReadOnlyList<string>? on = null)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length is 0 or > 80)
        {
            return (null, name.Length == 0 ? "Workflow name is required." : "Names can be up to 80 characters.");
        }
        if (!Triggers.Contains(form.When))
        {
            return (null, "Select a trigger.");
        }
        var days = (form.Days ?? []).Where(d => d is >= 0 and <= 6).Distinct().Order().ToList();
        if (form.When == Schedule && (days.Count == 0 || !TimeOnly.TryParseExact(form.Time, "HH:mm", out _)))
        {
            return (null, days.Count == 0 ? "Select at least one day." : "Enter the time as HH:mm, for example 02:00.");
        }
        if (!Conditions.Contains(form.If ?? Always))
        {
            return (null, "Select which computers the workflow applies to.");
        }
        var words = form.IfText?.Trim() ?? "";
        if (form.If is (NameLike or WindowsHas or WindowsHasNot) && words.Length is 0 or > 100)
        {
            return (null, form.If == NameLike ? "Enter a computer name pattern, for example SHOP-* or *-LT." : "Enter text to match in the Windows edition, for example Server.");
        }
        var steps = form.Steps ?? [];
        if (steps.Count is 0 or > MaxSteps)
        {
            return (null, steps.Count == 0 ? "Add at least one step." : $"Workflows can have up to {MaxSteps} steps.");
        }
        foreach (var step in steps)
        {
            if (!StepKinds.Contains(step.Kind) || (step.Kind == RunScript && scripts.Find(step.Script) is null))
            {
                return (null, step.Kind == RunScript ? "Select a script for each Run script step." : "One of the steps is not supported in a workflow.");
            }
            if (step.Kind == RunScript && ScriptOptions.Problem(scripts.Find(step.Script)!, step.Set) is { } wrong)
            {
                return (null, wrong);
            }
            if (step.Kind == InstallApp && apps.Find(step.App) is null)
            {
                return (null, "Select an app for each Install an app step.");
            }
        }
        if (JobProblem(form, steps) is { } jobs)
        {
            return (null, jobs);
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
                w = new Workflow { Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(), Unpublished = true };
                f.Workflows.Add(w);
            }
            var draft = new WorkflowDraft
            {
                Name = name, When = form.When!, Days = days, Time = form.When == Schedule ? form.Time : null, Below = Math.Clamp(form.Below ?? 10, 1, 90),
                If = form.If ?? Always, IfText = words.Length > 0 ? words : null, Groups = on is null ? null : [.. on], By = by, Changed = Now,
                Steps = [.. steps.Select(s => new WorkflowStep { Kind = s.Kind, Script = s.Kind == RunScript ? s.Script : null, App = s.Kind == InstallApp ? s.App : null, Job = s.Kind == RunJob ? s.Job : null,
                    Set = s.Kind == RunScript ? ScriptOptions.Kept(scripts.Find(s.Script), s.Set) : null })],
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
    private static void Apply(Workflow w, WorkflowDraft d)
    {
        (w.Name, w.When, w.Days, w.Time, w.Below, w.If, w.IfText) = (d.Name, d.When, d.Days, d.Time, d.Below, d.If, d.IfText);
        (w.Steps, w.Groups, w.By, w.Changed, w.Tier, w.Draft) = (d.Steps, d.Groups, d.By, d.Changed, null, null);
    }

    /// <summary>Throws the draft away: computers go on running what is published.</summary>
    public Workflow? Discard(string id) => Change(id, w => w.Draft = null);

    /// <summary>How many things the draft changes: the name, the trigger, which computers, where it runs, each step added or taken out, and the order of the steps.</summary>
    public static int Changes(Workflow w)
    {
        if (w.Draft is not { } d)
        {
            return 0;
        }
        static string Step(WorkflowStep s) => $"{s.Kind}:{s.Script}:{s.App}{s.Job}:{(s.Set is null ? "" : JsonSerializer.Serialize(s.Set))}";
        List<string> before = [.. w.Steps.Select(Step)], after = [.. d.Steps.Select(Step)];
        var added = after.ToList(); // what is left once each step the published version has is taken out
        var removed = 0;
        foreach (var s in before)
        {
            if (!added.Remove(s))
            {
                removed++;
            }
        }
        var steps = added.Count + removed;
        if (steps == 0 && !before.SequenceEqual(after))
        {
            steps = 1; // the same steps in another order
        }
        return (w.Name != d.Name ? 1 : 0) + (w.When != d.When || !w.Days.SequenceEqual(d.Days) || w.Time != d.Time || w.Below != d.Below ? 1 : 0)
            + (w.If != d.If || w.IfText != d.IfText ? 1 : 0) + (string.Join(",", w.Groups ?? []) != string.Join(",", d.Groups ?? []) || (w.Groups is null) != (d.Groups is null) ? 1 : 0) + steps;
    }

    /// <summary>A published workflow, for jobs and Run now: one never published runs nowhere.</summary>
    public Workflow? Live(string? id) => Find(id) is { Unpublished: false } w ? w : null;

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

    /// <summary>A group made inside another joins every workflow that runs on the one it is inside.</summary>
    public void GroupMade(string id, string parent)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var inside = f.Workflows.Where(w => w.Groups?.Contains(parent) == true && !w.Groups.Contains(id)).ToList();
            inside.ForEach(w => w.Groups!.Add(id));
            if (inside.Count > 0)
            {
                file.Save(f);
            }
        }
    }

    /// <summary>A deleted group leaves every workflow.</summary>
    public void ForgetGroup(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Workflows.Count(w => w.Groups?.Remove(id) == true) > 0)
            {
                file.Save(f);
            }
        }
    }

    /// <summary>A workflow's steps in words, for a list that only names it.</summary>
    public IReadOnlyList<string> StepWords(Workflow w) => [.. w.Steps.Select(s => s.Kind switch
    {
        RunScript => $"Run script: {(scripts.Find(s.Script) is { } script ? ScriptOptions.Title(script, s.Set) : "(deleted script)")}",
        InstallApp => $"Install {apps.Find(s.App)?.Name ?? "(deleted app)"}",
        InstallUpdates => "Install missing Windows updates",
        Restart => "Restart",
        RunJob => $"Run the job {JobOf(s)?.Name ?? "(deleted job)"}",
        _ => "Restart if a restart is pending",
    })];

    /// <summary>Whether a workflow is for this computer: one in a group it runs on, whose device policy has it ticked, that its condition takes in.</summary>
    public bool Fits(Workflow w, Client c) => (w.Groups is null || w.Groups.Contains(groups.Of(c))) && !policies.For(c).NoWorkflows.Contains(w.Id) && w.If switch
    {
        NameLike => Regex.IsMatch(c.Computer, "^" + Regex.Escape(w.IfText ?? "").Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)),
        WindowsHas => (c.Os ?? "").Contains(w.IfText ?? "", StringComparison.OrdinalIgnoreCase),
        WindowsHasNot => !(c.Os ?? "").Contains(w.IfText ?? "", StringComparison.OrdinalIgnoreCase),
        NobodySignedIn => string.IsNullOrWhiteSpace(c.User),
        _ => true,
    };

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
            Run(w, [c], EventLife);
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

    /// <summary>The scheduled workflows whose time has come, each once. Called every half minute.</summary>
    public void Tick()
    {
        var now = clock.GetLocalNow();
        foreach (var w in All().Where(w => w.On && !w.Unpublished && w.When == Schedule && w.Days.Contains((int) now.DayOfWeek)))
        {
            if (!TimeOnly.TryParseExact(w.Time, "HH:mm", out var at))
            {
                continue;
            }
            // A time this server slept through by more than a few minutes isn't made up for later in the day.
            var late = now.TimeOfDay - at.ToTimeSpan();
            var slot = $"{now:yyyy-MM-dd}T{w.Time}";
            if (late < TimeSpan.Zero || late > TimeSpan.FromMinutes(5) || w.LastSlot == slot)
            {
                continue;
            }
            Change(w.Id, x => x.LastSlot = slot);
            Run(w, [.. clients.All().Where(c => c.Approved is not null && Fits(w, c))], ScheduleLife);
        }
    }

    /// <summary>When a scheduled workflow runs next, in UTC; null for one that is off, a draft or started by something else.</summary>
    public DateTime? NextUtc(Workflow w)
    {
        if (!w.On || w.Unpublished || w.When != Schedule || !TimeOnly.TryParseExact(w.Time, "HH:mm", out var at))
        {
            return null;
        }
        var now = clock.GetLocalNow().DateTime;
        var next = Enumerable.Range(0, 8).Select(d => now.Date.AddDays(d) + at.ToTimeSpan()).FirstOrDefault(t => t > now && w.Days.Contains((int) t.DayOfWeek));
        if (next == default)
        {
            return null;
        }
        return TimeZoneInfo.ConvertTimeToUtc(clock.LocalTimeZone.IsInvalidTime(next) ? next.AddHours(1) : next, clock.LocalTimeZone);
    }

    /// <summary>The approved computers it is for now, of the ones someone works on.</summary>
    public IReadOnlyList<Client> For(Workflow w, Func<Client, bool>? mine = null) => [.. clients.All().Where(c => c.Approved is not null && Fits(w, c) && (mine?.Invoke(c) ?? true))];

    /// <summary>Runs it now on every approved computer it's for: the Devices job, or the job run when it has a job step. Null when there are no computers, or something it runs is gone.</summary>
    public string? RunNow(Workflow w, string by, Func<Client, bool>? mine = null) => Run(w, For(w, mine), EventLife, by);

    // Its steps as a job's, with the steps of each job in place of the job. Null when a job was deleted.
    private List<JobPart>? Parts(Workflow w)
    {
        List<JobPart> parts = [];
        foreach (var step in w.Steps)
        {
            if (step.Kind == RunJob && JobOf(step) is null)
            {
                return null;
            }
            parts.AddRange(step.Kind switch
            {
                RunJob => JobOf(step)!.Steps,
                InstallApp => [new JobPart { Kind = Jobs.Install, Pick = step.App }],
                InstallUpdates => [new JobPart { Kind = Jobs.Updates }],
                Restart => [new JobPart { Kind = Jobs.Restart, Pick = Jobs.Always }],
                RestartIfNeeded => [new JobPart { Kind = Jobs.Restart, Pick = Jobs.IfPending }],
                _ => [new JobPart { Kind = Jobs.RunScript, Pick = step.Script, Set = step.Set }],
            });
        }
        return parts;
    }

    // One with a job step: a job run of its own.
    private string? RunAsJob(Workflow w, IReadOnlyList<Client> on, string? by)
    {
        if (Parts(w) is not { } parts)
        {
            log.Record("Workflow", null, "clients", "workflow.failed", $"The workflow {w.Name} did not run because one of its jobs was deleted", "failed");
            return null;
        }
        // A job can change after a workflow includes it, so what starts one that reimages is checked again here.
        if (Jobs.Reimages(parts) && by is null && w.When is not (Approved or Schedule))
        {
            log.Record("Workflow", null, "clients", "workflow.failed", $"The workflow {w.Name} did not run because its job reimages computers, which only an approval or a schedule may start", "failed");
            return null;
        }
        var (run, problem) = runner().RunSteps(RunPrefix + w.Id, w.Name, parts, [.. on.Select(c => c.Id)], by ?? JobRunner.ByWorkflow);
        if (run is null)
        {
            log.Record("Workflow", null, "clients", "workflow.failed", $"The workflow {w.Name} did not run", "failed", problem);
            return null;
        }
        Change(w.Id, x => (x.LastRun, x.LastJob, x.LastJobRun) = (Now, null, run.Id));
        log.Record(by ?? "Workflow", null, "clients", "workflow.run", $"The workflow {w.Name} started on {Computers(on)}", "ok", $"Run {run.Id}");
        return run.Id;
    }

    private string? Run(Workflow w, IReadOnlyList<Client> on, TimeSpan life, string? by = null)
    {
        if (on.Count == 0)
        {
            return null;
        }
        if (w.Steps.Any(s => s.Kind == RunJob))
        {
            return RunAsJob(w, on, by);
        }
        if (Steps(w) is not { } steps)
        {
            log.Record("Workflow", null, "clients", "workflow.failed", $"The workflow {w.Name} did not run because one of its scripts or apps was deleted", "failed");
            return null;
        }
        var job = jobs.Add(by ?? "Workflow", DeviceJobs.Workflow, w.Name, steps, on, life, workflow: w.Id);
        Change(w.Id, x => (x.LastRun, x.LastJob, x.LastJobRun) = (Now, job.Id, null));
        log.Record(by ?? "Workflow", null, "clients", "workflow.run", $"The workflow {w.Name} started on {Computers(on)}", "ok", $"Job {job.Id}, SHA-256 {DeviceActions.Fingerprint(steps)}");
        return job.Id;
    }

    /// <summary>What a computer runs for a workflow, in order; null when one of its scripts or apps was deleted, or it runs a job.</summary>
    public List<JobStep>? Steps(Workflow w)
    {
        if (w.Steps.Any(s => s.Kind == RunJob))
        {
            return null;
        }
        List<JobStep> steps = [];
        foreach (var step in w.Steps)
        {
            var script = step.Kind == RunScript ? scripts.Find(step.Script) : null;
            var app = step.Kind == InstallApp ? apps.Find(step.App) : null;
            if ((step.Kind == RunScript && script is null) || (step.Kind == InstallApp && app is null))
            {
                return null;
            }
            steps.Add(step.Kind switch
            {
                InstallApp => DeviceApps.Step(app!),
                InstallUpdates => DeviceActions.InstallUpdates(),
                Restart => DeviceActions.Restart(),
                RestartIfNeeded => DeviceActions.RestartIfNeeded(),
                _ => ScriptOptions.Step(script!, step.Set),
            });
        }
        return steps;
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

/// <summary>Every half minute: scheduled workflows whose time has come, and jobs that are overdue.</summary>
public sealed class WorkflowWorker(Workflows workflows, DeviceJobs jobs, TimeProvider clock, ILogger<WorkflowWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                jobs.Sweep();
                workflows.Tick();
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Running workflows failed");
            }
            await Task.Delay(TimeSpan.FromSeconds(30), clock, stop);
        }
    }
}
