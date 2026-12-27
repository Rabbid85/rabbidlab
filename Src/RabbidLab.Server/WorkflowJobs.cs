using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>Turns workflows and jobs from before 1.1.587 into what they are now. Then a workflow had steps and could run on a schedule, and a job or a setup could run a workflow. Steps and schedules are only in jobs now:
/// a workflow's own steps become a job that it runs, one on a schedule becomes a job on that schedule, and a step that ran a workflow becomes that workflow's steps. Finds nothing to do the next time.</summary>
public static class WorkflowJobs
{
    private const string Schedule = "schedule"; // a workflow's When
    private const string RunWorkflow = "workflow"; // a job's or a block's step

    public static void Convert(IServiceProvider services)
    {
        T Get<T>() where T : notnull => services.GetRequiredService<T>();
        var (jobs, workflows, setups) = (Get<Jobs>(), Get<Workflows>(), Get<SetupStore>());
        lock (jobs.File.Gate)
        {
            lock (workflows.File.Gate)
            {
                lock (setups.File.Gate)
                {
                    new Work(jobs, Get<Clients>(), Get<DevicePolicies>(), Get<ActivityLog>(), Get<TimeProvider>().GetUtcNow().UtcDateTime, jobs.File.Read(), workflows.File.Read(), setups.File.Read())
                        .Do(() => jobs.File.Save(jobs.File.Read()), () => workflows.File.Save(workflows.File.Read()), () => setups.File.Save(setups.File.Read()));
                }
            }
        }
    }

    private sealed class Work(Jobs library, Clients clients, DevicePolicies policies, ActivityLog log, DateTime now, JobsFile jobs, WorkflowsFile workflows, ImagingFile imaging)
    {
        public void Do(Action saveJobs, Action saveWorkflows, Action saveSetups)
        {
            var before = jobs.Jobs.Where(j => j.Steps.Any(s => s.Kind == RunWorkflow)).ToList();
            var blocks = imaging.Blocks.Where(b => b.Steps.Any(s => s.Kind == RunWorkflow)).ToList();
            var old = workflows.Workflows.Where(w => Old(w.When, w.Steps) || (w.Draft is { } d && Old(d.When, d.Steps))).ToList();
            if (before.Count + blocks.Count + old.Count == 0)
            {
                return;
            }
            foreach (var job in before)
            {
                job.Steps = InPlace(job.Steps, $"The job {job.Name}", out var stops);
                job.On &= !stops && job.Steps.Count > 0;
            }
            foreach (var block in blocks)
            {
                block.Steps = InPlace(block.Steps, $"The block {block.Name} under Imaging", out _);
            }
            old.ForEach(Turn);
            // The jobs first: if this stops halfway, the next start finds them by their ids and goes on from there.
            saveJobs();
            if (blocks.Count > 0)
            {
                saveSetups();
            }
            saveWorkflows();
        }

        private static bool Old(string when, List<WorkflowStep> steps) => when == Schedule || steps.Any(s => s.Kind != Workflows.RunJob);

        // The steps with those of each workflow in place of the step that ran it. stops: one of them never ran, because its workflow was a draft or was deleted.
        private List<JobPart> InPlace(List<JobPart> steps, string whose, out bool stops)
        {
            stops = false;
            List<JobPart> all = [];
            foreach (var step in steps)
            {
                if (step.Kind != RunWorkflow)
                {
                    all.Add(step);
                    continue;
                }
                var w = workflows.Workflows.FirstOrDefault(x => x.Id == step.Pick);
                stops |= w is null or { Unpublished: true };
                all.AddRange(w is null ? [] : Parts(w.Steps, out _));
                Say(w is null ? $"{whose} no longer has the step that ran a deleted workflow" : $"{whose} has the steps of the workflow {w.Name} in place of the step that ran it",
                    w is { Unpublished: true } ? "The workflow was never published, so the job is turned off." : null);
            }
            return all;
        }

        // One workflow, and its draft. What is on a schedule is a job from now on; the rest stays a workflow, and runs jobs.
        private void Turn(Workflow w)
        {
            var onSchedule = w.When == Schedule;
            if (!onSchedule)
            {
                w.Steps = Kept(w, w.Steps, w.Name, "");
            }
            if (w.Draft is { } draft)
            {
                if (draft.When == Schedule)
                {
                    Scheduled(w, draft, $"{draft.Name} (draft)", draft.Steps, draft.Days, draft.Time, "draft", false);
                    w.Draft = null;
                }
                else
                {
                    draft.Steps = Kept(w, draft.Steps, $"{draft.Name} (draft)", "draft");
                }
            }
            if (!onSchedule)
            {
                return;
            }
            Scheduled(w, w, w.Name, w.Steps, w.Days, w.Time, "", w.On && !w.Unpublished);
            if (w.Draft is { } left)
            {
                // Its draft starts on something that happens to a computer, so that is a workflow still to be published.
                Workflows.Apply(w, left);
                (w.Unpublished, w.Days, w.Time, w.LastSlot) = (true, null, null, null);
                return;
            }
            workflows.Workflows.Remove(w);
            policies.ForgetWorkflow(w.Id);
        }

        // Its jobs stay where they are, and each run of its own steps between them becomes a job. A draft with the same steps as the published workflow runs that one's job.
        private List<WorkflowStep> Kept(Workflow w, List<WorkflowStep> steps, string name, string key)
        {
            List<WorkflowStep> all = [];
            List<WorkflowStep> own = [];
            void Close()
            {
                if (own.Count == 0)
                {
                    return;
                }
                var parts = Parts(own, out _);
                var job = w.Steps.Select(s => jobs.Jobs.FirstOrDefault(j => j.Id == s.Job)).FirstOrDefault(j => j is not null && Text(j.Steps) == Text(parts));
                if (job is null)
                {
                    job = Add(IdOf(w, key, all.Count), name, w, parts, JobSchedule.Manual, 0, null, true, new Workflow { Groups = [], Clients = [] });
                    Say($"The steps of the workflow {w.Name} are the job {job.Name}, which it runs", null);
                }
                all.Add(new WorkflowStep { Job = job.Id });
                own.Clear();
            }
            foreach (var step in steps)
            {
                if (step.Kind == Workflows.RunJob)
                {
                    Close();
                    all.Add(step);
                }
                else
                {
                    own.Add(step);
                }
            }
            Close();
            return all;
        }

        // A job with the same name, steps, computers and times. Days that are not every day or every weekday are one weekly job each.
        private void Scheduled(Workflow w, IRunsOn on, string name, List<WorkflowStep> steps, List<int>? days, string? time, string key, bool turnedOn)
        {
            var parts = Parts(steps, out var gone);
            var where = Computers(w, on, out var listed);
            List<int> its = [.. (days ?? []).Distinct().Order()];
            List<(string When, int Day)> times = its.Count == 7 ? [(JobSchedule.Daily, 0)] : its.SequenceEqual([1, 2, 3, 4, 5]) ? [(JobSchedule.Weekdays, 0)] : its.Count == 0 ? [(JobSchedule.Manual, 0)]
                : [.. its.Select(d => (JobSchedule.Weekly, d))];
            foreach (var (when, day) in times)
            {
                var job = Add(IdOf(w, "at" + key, day), times.Count > 1 ? $"{name} ({(DayOfWeek) day})" : name, w, parts, when, day, time, turnedOn && !gone, where);
                Say($"The workflow {name} is the job {job.Name}", string.Join(' ', new[]
                {
                    "It ran on a schedule, and schedules are in Jobs.",
                    listed ? "A device policy kept it off some computers, so the job lists the ones it ran on." : null,
                    gone ? "One of its jobs was deleted, so it is turned off." : key.Length > 0 || w.Unpublished ? "It was not published, so it is turned off." : null,
                }.OfType<string>()));
            }
        }

        // Its computers. When a device policy kept it off some of them, the ones it ran on, one by one: a job has no device policy.
        private IRunsOn Computers(Workflow w, IRunsOn on, out bool listed)
        {
            var all = clients.All().Where(c => c.Approved is not null && library.Takes(new Workflow { Groups = on.Groups, Clients = on.Clients }, c)).ToList();
            var ran = all.Where(c => !policies.For(c).NoWorkflows.Contains(w.Id)).ToList();
            listed = ran.Count < all.Count;
            return listed ? new Workflow { Groups = [], Clients = [.. ran.Select(c => c.Id)], If = on.If, IfText = on.IfText } : on;
        }

        private Job Add(string id, string name, Workflow w, List<JobPart> steps, string when, int day, string? time, bool on, IRunsOn where)
        {
            if (jobs.Jobs.FirstOrDefault(j => j.Id == id) is { } made)
            {
                return made;
            }
            var job = new Job
            {
                Id = id, Name = Free(name), On = on, Steps = steps, When = when, Day = day, At = JobSchedule.HasTime(when) ? time ?? "02:00" : "00:00", LastSlot = JobSchedule.HasTime(when) ? w.LastSlot : null,
                Groups = where.Groups is null ? null : [.. where.Groups], Clients = RunsOn.Everywhere(where) ? null : [.. where.Clients ?? []], If = where.If, IfText = where.IfText, By = w.By, Made = now, Changed = now,
            };
            jobs.Jobs.Add(job);
            return job;
        }

        private string Free(string name)
        {
            var free = name[..Math.Min(name.Length, Jobs.MaxName)];
            for (var n = 2; jobs.Jobs.Any(j => string.Equals(j.Name, free, StringComparison.OrdinalIgnoreCase)); n++)
            {
                free = $"{name[..Math.Min(name.Length, Jobs.MaxName - 5)]} ({n})";
            }
            return free;
        }

        // Steps as a job's, with the steps of each job in place of the job. gone: one of those jobs was deleted.
        private List<JobPart> Parts(List<WorkflowStep> steps, out bool gone)
        {
            gone = steps.Any(s => s.Kind == Workflows.RunJob && jobs.Jobs.All(j => j.Id != s.Job));
            return [.. steps.SelectMany(s => s.Kind switch
            {
                Workflows.RunJob => (jobs.Jobs.FirstOrDefault(j => j.Id == s.Job)?.Steps ?? []).Select(p => new JobPart { Kind = p.Kind, Pick = p.Pick, Scan = p.Scan, Set = p.Set }),
                "install" => [new JobPart { Kind = Jobs.Install, Pick = s.App }],
                "updates" => [new JobPart { Kind = Jobs.Updates }],
                "restart" => [new JobPart { Kind = Jobs.Restart, Pick = Jobs.Always }],
                "restart-if-needed" => [new JobPart { Kind = Jobs.Restart, Pick = Jobs.IfPending }],
                _ => new[] { new JobPart { Kind = Jobs.RunScript, Pick = s.Script, Set = s.Set } },
            })];
        }

        private static string Text(List<JobPart> steps) => JsonSerializer.Serialize(steps);

        // The same id each time, so a start that was cut off never makes a job twice.
        private static string IdOf(Workflow w, string key, int n) => System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{w.Id}:{key}:{n}")))[..16].ToLowerInvariant();

        private void Say(string title, string? detail) => log.Record("Rabbid Lab", null, "clients", "workflow.converted", title, "ok", detail);
    }
}
