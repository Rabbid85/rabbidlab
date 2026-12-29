using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>turns files from before 1.1.587 into jobs, workflows had steps and schedules of their own back then</summary>
public static class WorkflowJobs
{
    public static void Convert(IServiceProvider services)
    {
        var jobs = services.GetRequiredService<Jobs>();
        var workflows = services.GetRequiredService<Workflows>();
        var setups = services.GetRequiredService<SetupStore>();
        lock (jobs.File.Gate)
        {
            lock (workflows.File.Gate)
            {
                lock (setups.File.Gate)
                {
                    new WorkflowConversion(services, jobs, workflows, setups).Run();
                }
            }
        }
    }
}

internal sealed class WorkflowConversion(IServiceProvider services, Jobs jobStore, Workflows workflowStore, SetupStore setupStore)
{
    private const string Schedule = "schedule"; // what a workflow could start on
    private const string RunWorkflow = "workflow"; // a step in a job or a block
    private const string Drafted = "draft";

    private readonly JobsFile jobs = jobStore.File.Read();
    private readonly WorkflowsFile workflows = workflowStore.File.Read();
    private readonly ImagingFile imaging = setupStore.File.Read();
    private readonly Clients clients = services.GetRequiredService<Clients>();
    private readonly DevicePolicies policies = services.GetRequiredService<DevicePolicies>();
    private readonly ActivityLog log = services.GetRequiredService<ActivityLog>();
    private readonly DateTime now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;

    public void Run()
    {
        var oldJobs = jobs.Jobs.Where(job => HasWorkflowStep(job.Steps)).ToList();
        var oldBlocks = imaging.Blocks.Where(block => HasWorkflowStep(block.Steps)).ToList();
        var oldWorkflows = workflows.Workflows.Where(IsOld).ToList();
        if (oldJobs.Count + oldBlocks.Count + oldWorkflows.Count == 0)
        {
            return;
        }

        foreach (var job in oldJobs)
        {
            var (steps, isComplete) = WithoutWorkflowSteps(job.Steps, $"The job {job.Name}");
            job.Steps = steps;
            job.On = job.On && isComplete && steps.Count > 0;
        }

        foreach (var block in oldBlocks)
        {
            block.Steps = WithoutWorkflowSteps(block.Steps, $"The block {block.Name} under Imaging").Steps;
        }

        foreach (var workflow in oldWorkflows)
        {
            Convert(workflow);
        }

        // jobs first, if we die halfway the next start finds them by id and carries on
        jobStore.File.Save(jobs);
        if (oldBlocks.Count > 0)
        {
            setupStore.File.Save(imaging);
        }

        workflowStore.File.Save(workflows);
    }

    private static bool HasWorkflowStep(List<JobPart> steps) => steps.Exists(step => step.Kind == RunWorkflow);

    private static bool IsOld(Workflow workflow) =>
        IsOld(workflow.When, workflow.Steps) || (workflow.Draft is { } draft && IsOld(draft.When, draft.Steps));

    private static bool IsOld(string when, List<WorkflowStep> steps) =>
        when == Schedule || steps.Exists(step => step.Kind != Workflows.RunJob);

    private Job? FindJob(string? id) => jobs.Jobs.Find(job => job.Id == id);

    // not complete when a workflow was gone or never published, so that step never ran
    private (List<JobPart> Steps, bool IsComplete) WithoutWorkflowSteps(List<JobPart> old, string whose)
    {
        List<JobPart> steps = [];
        var isComplete = true;
        foreach (var step in old)
        {
            if (step.Kind != RunWorkflow)
            {
                steps.Add(step);
                continue;
            }

            if (workflows.Workflows.Find(workflow => workflow.Id == step.Pick) is not { } workflow)
            {
                isComplete = false;
                Record($"{whose} no longer has the step that ran a deleted workflow", null);
                continue;
            }

            steps.AddRange(JobSteps(workflow.Steps));
            isComplete &= !workflow.Unpublished;
            Record(
                $"{whose} has the steps of the workflow {workflow.Name} in place of the step that ran it",
                workflow.Unpublished ? "The workflow was never published, so the job is turned off." : null);
        }

        return (steps, isComplete);
    }

    private void Convert(Workflow workflow)
    {
        var hadSchedule = workflow.When == Schedule;
        if (!hadSchedule)
        {
            workflow.Steps = OnlyJobs(workflow, workflow.Steps, workflow.Name, "");
        }

        if (workflow.Draft is { } draft)
        {
            var draftName = $"{draft.Name} (draft)";
            if (draft.When == Schedule)
            {
                AddScheduledJobs(workflow, new OldSchedule(draftName, draft, draft.Steps, draft.Days, draft.Time) { IsDraft = true });
                workflow.Draft = null;
            }
            else
            {
                draft.Steps = OnlyJobs(workflow, draft.Steps, draftName, Drafted);
            }
        }

        if (!hadSchedule)
        {
            return;
        }

        AddScheduledJobs(workflow, new OldSchedule(workflow.Name, workflow, workflow.Steps, workflow.Days, workflow.Time));
        if (workflow.Draft is null)
        {
            workflows.Workflows.Remove(workflow);
            policies.ForgetWorkflow(workflow.Id);
            return;
        }

        // the draft has no schedule, so that's all that's left of it
        Workflows.Apply(workflow, workflow.Draft);
        workflow.Unpublished = true;
        workflow.Days = null;
        workflow.Time = null;
        workflow.LastSlot = null;
    }

    // the jobs it ran stay, its own steps in between become jobs
    private List<WorkflowStep> OnlyJobs(Workflow workflow, List<WorkflowStep> old, string name, string key)
    {
        List<WorkflowStep> steps = [];
        List<WorkflowStep> own = [];

        void AddOwnAsJob()
        {
            if (own.Count == 0)
            {
                return;
            }

            var job = JobFor(workflow, JobSteps(own), name, IdFor(workflow, key, steps.Count));
            steps.Add(new WorkflowStep { Job = job.Id });
            own.Clear();
        }

        foreach (var step in old)
        {
            if (step.Kind != Workflows.RunJob)
            {
                own.Add(step);
                continue;
            }

            AddOwnAsJob();
            steps.Add(step);
        }

        AddOwnAsJob();
        return steps;
    }

    private Job JobFor(Workflow workflow, List<JobPart> steps, string name, string id)
    {
        // a draft with the same steps shares the job of the published one
        var text = JsonSerializer.Serialize(steps);
        var same = workflow.Steps
            .Select(step => FindJob(step.Job))
            .FirstOrDefault(job => job is not null && JsonSerializer.Serialize(job.Steps) == text);
        if (same is not null)
        {
            return same;
        }

        var job = Add(new Job
        {
            Id = id,
            Name = name,
            Steps = steps,
            When = JobSchedule.Manual,
            At = "00:00",
            Groups = [],
            Clients = [],
            By = workflow.By,
        });
        Record($"The steps of the workflow {workflow.Name} are the job {job.Name}, which it runs", null);
        return job;
    }

    private sealed record OldSchedule(string Name, IRunsOn Computers, List<WorkflowStep> Steps, List<int>? Days, string? Time)
    {
        public bool IsDraft { get; init; }
    }

    // one job, or one for each day when it isn't simply daily or on weekdays
    private void AddScheduledJobs(Workflow workflow, OldSchedule old)
    {
        var lostJob = old.Steps.Exists(step => step.Kind == Workflows.RunJob && FindJob(step.Job) is null);
        var wasLive = !old.IsDraft && !workflow.Unpublished;
        var (computers, isListed) = ComputersOf(workflow, old.Computers);

        var why = new StringBuilder("It ran on a schedule, and schedules are in Jobs.");
        if (isListed)
        {
            why.Append(" A device policy kept it off some computers, so the job lists the ones it ran on.");
        }

        if (lostJob)
        {
            why.Append(" One of its jobs was deleted, so it is turned off.");
        }
        else if (!wasLive)
        {
            why.Append(" It was not published, so it is turned off.");
        }

        var times = TimesOf(old.Days);
        foreach (var (when, day) in times)
        {
            var hasTime = JobSchedule.HasTime(when);
            var job = Add(new Job
            {
                Id = IdFor(workflow, old.IsDraft ? "at" + Drafted : "at", day),
                Name = times.Count > 1 ? $"{old.Name} ({(DayOfWeek) day})" : old.Name,
                On = workflow.On && wasLive && !lostJob,
                Steps = JobSteps(old.Steps),
                When = when,
                Day = day,
                At = hasTime ? old.Time ?? "02:00" : "00:00",
                LastSlot = hasTime ? workflow.LastSlot : null,
                Groups = computers.Groups?.ToList(),
                Clients = RunsOn.Everywhere(computers) ? null : [.. computers.Clients ?? []],
                If = computers.If,
                IfText = computers.IfText,
                By = workflow.By,
            });
            Record($"The workflow {old.Name} is the job {job.Name}", why.ToString());
        }
    }

    private static List<(string When, int Day)> TimesOf(List<int>? days)
    {
        var picked = (days ?? []).Distinct().Order().ToList();
        if (picked.Count == 0)
        {
            return [(JobSchedule.Manual, 0)];
        }

        if (picked.Count == 7)
        {
            return [(JobSchedule.Daily, 0)];
        }

        if (picked.SequenceEqual([1, 2, 3, 4, 5]))
        {
            return [(JobSchedule.Weekdays, 0)];
        }

        return [.. picked.Select(day => (JobSchedule.Weekly, day))];
    }

    // jobs don't have policies, so if one kept some computers out, list the rest one by one
    private (IRunsOn Computers, bool IsListed) ComputersOf(Workflow workflow, IRunsOn old)
    {
        var all = clients.All()
            .Where(client => client.Approved is not null)
            .Where(client => jobStore.Takes(new Workflow { Groups = old.Groups, Clients = old.Clients }, client))
            .ToList();
        var ran = all.Where(client => !policies.For(client).NoWorkflows.Contains(workflow.Id)).ToList();
        if (ran.Count == all.Count)
        {
            return (old, false);
        }

        var listed = new Workflow
        {
            Groups = [],
            Clients = [.. ran.Select(client => client.Id)],
            If = old.If,
            IfText = old.IfText,
        };
        return (listed, true);
    }

    private Job Add(Job job)
    {
        if (FindJob(job.Id) is { } alreadyMade)
        {
            return alreadyMade;
        }

        job.Name = FreeName(job.Name);
        job.Made = now;
        job.Changed = now;
        jobs.Jobs.Add(job);
        return job;
    }

    private string FreeName(string name)
    {
        var free = Cut(name, Jobs.MaxName);
        for (var number = 2; IsTaken(free); number++)
        {
            free = $"{Cut(name, Jobs.MaxName - 5)} ({number})";
        }

        return free;
    }

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..most];

    private bool IsTaken(string name) => jobs.Jobs.Exists(job => string.Equals(job.Name, name, StringComparison.OrdinalIgnoreCase));

    private List<JobPart> JobSteps(List<WorkflowStep> steps) => [.. steps.SelectMany(JobSteps)];

    private IEnumerable<JobPart> JobSteps(WorkflowStep step)
    {
        switch (step.Kind)
        {
            case Workflows.RunJob:
                return (FindJob(step.Job)?.Steps ?? []).Select(part => part.Copy());
            case "install":
                return [new JobPart { Kind = Jobs.Install, Pick = step.App }];
            case "updates":
                return [new JobPart { Kind = Jobs.Updates }];
            case "restart":
                return [new JobPart { Kind = Jobs.Restart, Pick = Jobs.Always }];
            case "restart-if-needed":
                return [new JobPart { Kind = Jobs.Restart, Pick = Jobs.IfPending }];
            default:
                return [new JobPart { Kind = Jobs.RunScript, Pick = step.Script, Set = step.Set }];
        }
    }

    // always the same id for the same steps, so starting over never makes a second job
    private static string IdFor(Workflow workflow, string key, int number)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{workflow.Id}:{key}:{number}"));
        return System.Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private void Record(string title, string? detail) =>
        log.Record("Rabbid Lab", null, "clients", "workflow.converted", title, "ok", detail);
}
