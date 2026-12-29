namespace RabbidLab.Server;

/// <summary>the saved workflows for computers, JobRunner does the running</summary>
public sealed partial class Workflows(
    DataFolder folder,
    TimeProvider clock,
    Jobs jobs,
    JobRunner runner,
    Clients clients,
    ActivityLog log,
    DevicePolicies policies)
{
    /// <summary>in front of the workflow's id where a job's id goes</summary>
    public const string RunPrefix = "workflow-";

    // what starts one
    public const string Approved = "approved";
    public const string Online = "online";
    public const string NeedsUpdates = "updates";
    public const string NeedsRestart = "restart";
    public const string LowDisk = "disk";
    public static readonly IReadOnlyList<string> Triggers = [Approved, Online, NeedsUpdates, NeedsRestart, LowDisk];

    public const string RunJob = "job";

    public const int MaxWorkflows = 100;
    public const int MaxJobs = 20;

    private readonly JsonFile<WorkflowsFile> file = folder.Json<WorkflowsFile>("workflows.json", JsonStyle.Indented);

    // WorkflowJobs turns old files into jobs and needs the raw one
    internal JsonFile<WorkflowsFile> File => file;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public IReadOnlyList<Workflow> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Workflows.OrderBy(workflow => workflow.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public Workflow? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Workflows.Find(workflow => workflow.Id == id);
        }
    }

    /// <summary>the workflows that run this job, drafts too</summary>
    public IReadOnlyList<Workflow> Including(string job)
    {
        bool Runs(List<WorkflowStep>? steps) => steps?.Exists(step => step.Job == job) == true;
        return [.. All().Where(workflow => Runs(workflow.Steps) || Runs(workflow.Draft?.Steps))];
    }

    public IReadOnlyList<string> JobNames(IEnumerable<WorkflowStep> steps) =>
        [.. steps.Select(step => jobs.Find(step.Job)?.Name ?? "(deleted job)")];

    public bool Reimages(IEnumerable<WorkflowStep> steps) =>
        steps.Any(step => jobs.Find(step.Job) is { } job && Jobs.Reimages(job.Steps));

    /// <summary>add or change a workflow, an import brings its own id for a new one</summary>
    public (Workflow? Workflow, string? Problem) Save(WorkflowForm form, string by, string? newId = null)
    {
        if ((Problem(form) ?? ComputersProblem(form) ?? RunsOn.Problem(form.If, form.IfText) ?? JobsProblem(form)) is { } problem)
        {
            return (null, problem);
        }

        var draft = DraftFrom(form, by);
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Workflows.Exists(other => other.Id != form.Id && IsCalled(other, draft.Name)))
            {
                return (null, $"A workflow named {draft.Name} already exists.");
            }

            var workflow = saved.Workflows.Find(old => old.Id == form.Id);
            if (workflow is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, "That workflow no longer exists.");
                }

                if (saved.Workflows.Count >= MaxWorkflows)
                {
                    return (null, $"You can have up to {MaxWorkflows} workflows.");
                }

                workflow = new Workflow { Id = newId ?? Ids.New(), Unpublished = true };
                saved.Workflows.Add(workflow);
            }

            // on and off never waits in a draft
            workflow.On = form.On;

            var publish = form.Publish != false;
            if (publish || workflow.Unpublished)
            {
                Apply(workflow, draft);
                workflow.Unpublished = !publish;
            }
            else
            {
                workflow.Draft = draft;
            }

            file.Save(saved);
            return (workflow, null);
        }
    }

    private static bool IsCalled(Workflow workflow, string name) =>
        string.Equals(workflow.Name, name, StringComparison.OrdinalIgnoreCase)
        || string.Equals(workflow.Draft?.Name, name, StringComparison.OrdinalIgnoreCase);

    private WorkflowDraft DraftFrom(WorkflowForm form, string by)
    {
        var about = form.About?.Trim();
        var (inGroups, single) = jobs.On(form.All, form.Groups, form.Clients);
        return new WorkflowDraft
        {
            Name = form.Name!.Trim(),
            About = string.IsNullOrEmpty(about) ? null : about,
            When = form.When!,
            Below = Math.Clamp(form.Below ?? 10, 1, 90),
            Groups = inGroups,
            Clients = single,
            If = form.If ?? RunsOn.Always,
            IfText = RunsOn.Kept(form.If, form.IfText),
            Steps = [.. form.Jobs!.Select(id => new WorkflowStep { Job = id })],
            By = by,
            Changed = Now,
        };
    }

    private static string? Problem(WorkflowForm form)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return "Name is required.";
        }

        if (name.Length > Jobs.MaxName)
        {
            return $"Names can be up to {Jobs.MaxName} characters.";
        }

        if (form.About?.Trim().Length > Jobs.MaxAbout)
        {
            return $"The description can be up to {Jobs.MaxAbout} characters.";
        }

        return Triggers.Contains(form.When) ? null : "Select what starts the workflow.";
    }

    private string? ComputersProblem(WorkflowForm form)
    {
        if (form.All)
        {
            return null;
        }

        // turned off it can wait for its computers
        var (inGroups, single) = jobs.On(false, form.Groups, form.Clients);
        if (form.On && inGroups!.Count + single!.Count == 0)
        {
            return "Add at least one computer or group.";
        }

        return single!.Count > Jobs.MaxPicked
            ? $"You can add up to {Jobs.MaxPicked} computers one by one. Add a group for more."
            : null;
    }

    private string? JobsProblem(WorkflowForm form)
    {
        var ids = form.Jobs ?? [];
        if (ids.Count == 0)
        {
            return "Add at least one job.";
        }

        if (ids.Count > MaxJobs)
        {
            return $"Workflows can run up to {MaxJobs} jobs.";
        }

        var picked = ids.Select(jobs.Find).OfType<Job>().ToList();
        if (picked.Count < ids.Count)
        {
            return "One of the jobs no longer exists. Remove it from the workflow.";
        }

        if (picked.Find(job => !Jobs.UsesComputers(job)) is { } scan)
        {
            return $"The job {scan.Name} only scans the network, so a workflow for computers cannot run it.";
        }

        var erasing = picked.Where(job => Jobs.Reimages(job.Steps)).ToList();
        if (erasing.Count > 1)
        {
            return "A workflow can run one job that reimages computers.";
        }

        if (erasing.Count == 1 && form.When != Approved)
        {
            return $"The job {erasing[0].Name} reimages computers. "
                + "A workflow that runs it can only start when a computer is approved.";
        }

        return null;
    }

    internal static void Apply(Workflow workflow, WorkflowDraft draft)
    {
        workflow.Name = draft.Name;
        workflow.About = draft.About;
        workflow.When = draft.When;
        workflow.Below = draft.Below;
        workflow.Groups = draft.Groups;
        workflow.Clients = draft.Clients;
        workflow.If = draft.If;
        workflow.IfText = draft.IfText;
        workflow.Steps = draft.Steps;
        workflow.By = draft.By;
        workflow.Changed = draft.Changed;
        workflow.Draft = null;
    }

    /// <summary>throw the draft away, what's published keeps running</summary>
    public Workflow? Discard(string id) => Change(id, workflow => workflow.Draft = null);

    /// <summary>how many things the draft changes</summary>
    public static int Changes(Workflow workflow)
    {
        if (workflow.Draft is not { } draft)
        {
            return 0;
        }

        bool[] changed =
        [
            workflow.Name != draft.Name,
            workflow.About != draft.About,
            workflow.When != draft.When || (draft.When == LowDisk && workflow.Below != draft.Below),
            workflow.If != draft.If || workflow.IfText != draft.IfText,
            !SameComputers(workflow, draft),
        ];
        return changed.Count(yes => yes) + JobChanges(workflow.Steps, draft.Steps);
    }

    private static bool SameComputers(Workflow workflow, WorkflowDraft draft)
    {
        if (RunsOn.Everywhere(workflow) || RunsOn.Everywhere(draft))
        {
            return RunsOn.Everywhere(workflow) == RunsOn.Everywhere(draft);
        }

        return (workflow.Groups ?? []).ToHashSet().SetEquals(draft.Groups ?? [])
            && (workflow.Clients ?? []).ToHashSet().SetEquals(draft.Clients ?? []);
    }

    private static int JobChanges(List<WorkflowStep> published, List<WorkflowStep> drafted)
    {
        var before = published.Select(step => step.Job).ToList();
        var after = drafted.Select(step => step.Job).ToList();
        var added = after.ToList();
        var removed = before.Count(job => !added.Remove(job));
        if (added.Count + removed > 0)
        {
            return added.Count + removed;
        }

        // same jobs, maybe in another order
        return before.SequenceEqual(after) ? 0 : 1;
    }

    public Workflow? Enable(string id, bool on) => Change(id, workflow => workflow.On = on);

    public Workflow? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var workflow = saved.Workflows.Find(workflow => workflow.Id == id);
            if (workflow is null)
            {
                return null;
            }

            saved.Workflows.Remove(workflow);
            file.Save(saved);
            return workflow;
        }
    }

    /// <summary>old files had a tier instead of groups</summary>
    public void TiersToGroups()
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var old = saved.Workflows.Where(workflow => workflow.Tier is not null).ToList();
            foreach (var workflow in old)
            {
                workflow.Groups = workflow.Tier switch
                {
                    <= 0 => null,
                    1 => [DeviceGroups.WasTierOne, DeviceGroups.Workstations, DeviceGroups.Laptops],
                    _ => [DeviceGroups.Workstations, DeviceGroups.Laptops],
                };
                workflow.Tier = null;
            }

            if (old.Count > 0)
            {
                file.Save(saved);
            }
        }
    }

    public void ForgetGroup(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var changed = false;
            foreach (var workflow in saved.Workflows)
            {
                changed |= workflow.Groups?.Remove(id) == true;
                changed |= workflow.Draft?.Groups?.Remove(id) == true;
            }

            if (changed)
            {
                file.Save(saved);
            }
        }
    }

    private Workflow? Change(string id, Action<Workflow> change)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var workflow = saved.Workflows.Find(workflow => workflow.Id == id);
            if (workflow is null)
            {
                return null;
            }

            change(workflow);
            file.Save(saved);
            return workflow;
        }
    }
}
