namespace RabbidLab.Server;

/// <summary>Automation, Jobs: the jobs and their runs. A job can only do what the person saving it may do by hand, on the computers their roles reach, and saving or running
/// one takes Confirm it's you, as running anything on computers does.</summary>
public static class JobsApi
{
    private const string Nowhere = "This job has no computers of its own. Add some, or run a workflow that runs it.";

    public static void MapJobsApi(this WebApplication app)
    {
        // Every job, with when it runs next and how its last run went.
        app.MapGet("/api/jobs", (HttpContext context, Jobs jobs) =>
        {
            if (!Sees(context))
            {
                return Access.NotAllowed();
            }
            var list = jobs.All().Select(job => Row(context, job));
            return Results.Ok(new { canManage = Access.Can(context, Permissions.JobsManage), seesDevices = DevicesApi.SeesJobs(context), jobs = list });
        });

        // A job's runs, newest first, each step with how it went.
        app.MapGet("/api/jobs/{id}/runs", (string id, HttpContext context, Jobs jobs, JobHistory history, JobRunner runner) =>
        {
            if (!Sees(context))
            {
                return Access.NotAllowed();
            }
            if (jobs.Find(id) is null)
            {
                return Results.NotFound(new { error = "That job no longer exists." });
            }
            return Results.Ok(history.Of(id).Select(run => new
            {
                brief = Brief(runner, run),
                steps = run.Steps.Select(s => new { title = s.Title, kind = s.Kind, state = s.State, note = s.Note, device = s.Device, started = s.Started, finished = s.Finished }),
            }));
        });

        // What the New job page and Software's install page offer this person: the steps their roles allow, how long each may take, the groups, and the computers in them.
        app.MapGet("/api/jobs/catalog", (HttpContext context, DeviceScripts scripts, DeviceApps apps, SoftwareGroups swgroups, Roles roles,
            SetupStore setups, Images images, Jobs jobs, BootMedia media) =>
        {
            if (!Access.Can(context, Permissions.JobsManage))
            {
                return Access.NotAllowed();
            }
            var blocks = setups.Blocks().ToDictionary(b => b.Id, b => b.Name);
            return Results.Ok(new
            {
                // The library scripts their roles run (ScriptAccess.cs).
                scripts = scripts.All().Where(s => roles.ScriptBest(Who.Of(context.User), s) >= ScriptAccess.Run).Select(ScriptRow),
                topics = BuiltInScripts.Topics,
                apps = Access.Can(context, Permissions.SeatsInstalls)
                    ? apps.All().Select(a => new { id = a.Id, name = a.Name, minutes = DeviceApps.TimeLimitOf(a), type = a.Type, version = a.Version, publisher = a.Publisher }) : [],
                swgroups = Access.Can(context, Permissions.SeatsInstalls) ? swgroups.All().Select(g => new { id = g.Id, name = g.Name, apps = g.Apps }) : [],
                actions = Access.Can(context, Permissions.SeatsActions),
                // Imaging's setups, for a Reimage step: the ones without an image are shown with why they can't be used.
                setups = Access.Can(context, Permissions.SeatsActions) && Access.Can(context, Permissions.ScriptsRun) ? setups.All().Select(s => new
                {
                    id = s.Id, name = s.Name, about = s.About, image = images.Find(s.Image) is { } i ? new { name = i.Name, os = i.Os, size = i.Size } : null,
                    blocks = s.Blocks.Select(b => blocks.GetValueOrDefault(b)).OfType<string>(), steps = setups.Steps(s).Select(p => new { kind = p.Kind, pick = p.Pick, title = jobs.Title(p) }),
                }) : [],
                bootReady = media.Ready(null) is not null,
                scan = Access.Can(context, Permissions.NetworkScan),
                // How long each action may run on a computer before it is stopped, in minutes.
                limits = new
                {
                    updates = DeviceActions.InstallUpdates().Minutes,
                    restart = DeviceActions.Restart().Minutes,
                    shutdown = DeviceActions.Shutdown().Minutes,
                    gpupdate = DeviceActions.GpUpdate().Minutes,
                    message = DeviceActions.Message("-").Minutes,
                    bitlocker = SetupActions.BitLocker().Minutes,
                    power = SetupActions.PowerPlan(null).Minutes,
                    apps = SetupActions.RemoveApps(null).Minutes,
                },
                groups = GroupRows(context),
                computers = ComputerRows(context),
                server = Environment.MachineName,
            });
        });

        // Adds or changes a job. A job that runs once, now, runs as it is saved; Save and run runs any job.
        app.MapPost("/api/jobs", (JobForm form, HttpContext context, Jobs jobs, Workflows workflows, JobRunner runner, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (!string.IsNullOrEmpty(form.Id) && jobs.Find(form.Id) is { } old && !MayChange(context, jobs, old))
            {
                return Forbidden(Above(old));
            }
            var asked = new Job { Id = form.Id ?? "", Steps = form.Steps ?? [], If = form.If ?? RunsOn.Always, IfText = form.IfText };
            (asked.Groups, asked.Clients) = jobs.On(form);
            if (WhyNot(context, jobs, asked) is { } why)
            {
                return Forbidden(why);
            }
            if (form.On != false && Brake(jobs, asked, form.Count) is { } brake)
            {
                return brake;
            }
            if (asked.Id.Length > 0 && Jobs.Reimages(asked.Steps) && workflows.Including(asked.Id).FirstOrDefault(w => w.When != Workflows.Approved) is { } other)
            {
                return Results.BadRequest(new { error = $"The workflow {other.Name} runs this job. A job that reimages computers can only be in a workflow that starts when a computer is approved." });
            }
            var (job, problem) = jobs.Save(form, ActivityLog.Who(context));
            if (job is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            var added = string.IsNullOrEmpty(form.Id) ? "Added" : "Changed";
            var steps = string.Join(", then ", job.Steps.Select(jobs.Title));
            log.Record(context, "clients", "job.save", $"{added} the job {job.Name}", "ok", $"{steps}. {(job.On ? "Turned on" : "Turned off")}.");
            if (job.On && (job.When == JobSchedule.Now || form.Run))
            {
                if (Jobs.UsesComputers(job) && Jobs.Nowhere(job))
                {
                    return Results.Ok(new { id = job.Id, where = jobs.Where(job), problem = Nowhere });
                }
                var (run, notRun) = runner.RunNow(job, ActivityLog.Who(context));
                return Results.Ok(new { id = job.Id, where = jobs.Where(job), run = run?.Id, problem = notRun });
            }
            return Results.Ok(new { id = job.Id, where = jobs.Where(job) });
        });

        app.MapPost("/api/jobs/{id}/run", (string id, JobRunForm? form, HttpContext context, Jobs jobs, JobRunner runner, Confirmations confirm) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (jobs.Find(id) is not { } job)
            {
                return Results.NotFound(new { error = "That job no longer exists." });
            }
            if (!MayChange(context, jobs, job))
            {
                return Forbidden(Above(job));
            }
            if (Brake(jobs, job, form?.Count) is { } brake)
            {
                return brake;
            }
            if (Jobs.UsesComputers(job) && Jobs.Nowhere(job))
            {
                return Results.BadRequest(new { error = Nowhere });
            }
            var (run, problem) = runner.RunNow(job, ActivityLog.Who(context));
            if (run is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            return Results.Ok(new { run = run.Id, state = run.State, problem = run.Problem });
        });

        // Turning a job on takes what running it takes. Turning one off is never held up.
        app.MapPost("/api/jobs/{id}/on", (string id, JobOnForm form, HttpContext context, Jobs jobs, Confirmations confirm, ActivityLog log) =>
        {
            var refused = Access.RefuseUnless(context, Permissions.JobsManage);
            if (refused is null && form.On)
            {
                refused = confirm.Refuse(context);
            }
            if (refused is not null)
            {
                return refused;
            }
            if (form.On && jobs.Find(id) is { } off && !MayChange(context, jobs, off))
            {
                return Forbidden(Above(off));
            }
            if (form.On && jobs.Find(id) is { } none && none.When != JobSchedule.Manual && Jobs.UsesComputers(none) && Jobs.Nowhere(none))
            {
                return Results.BadRequest(new { error = $"{none.Name} has no computers. Add some before you enable it." });
            }
            if (form.On && jobs.Find(id) is { } erases && Brake(jobs, erases, form.Count) is { } brake)
            {
                return brake;
            }
            if (jobs.TurnOn(id, form.On) is not { } job)
            {
                return Results.NotFound(new { error = "That job no longer exists." });
            }
            log.Record(context, "clients", "job.on", $"Turned {(form.On ? "on" : "off")} the job {job.Name}");
            return Results.Ok();
        });

        app.MapPost("/api/jobs/delete", (JobIdsForm form, HttpContext context, Jobs jobs, Workflows workflows, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
            {
                return refused;
            }
            foreach (var id in form.Ids ?? [])
            {
                if (jobs.Find(id) is { } used && workflows.Including(id) is [var w, ..])
                {
                    return Results.BadRequest(new { error = $"The workflow {w.Draft?.Name ?? w.Name} runs the job {used.Name}. Remove the job from the workflow first." });
                }
            }
            var deleted = 0;
            foreach (var id in (form.Ids ?? []).Distinct())
            {
                if (jobs.Delete(id) is { } job)
                {
                    log.Record(context, "clients", "job.delete", $"Deleted the job {job.Name}");
                    deleted++;
                }
            }
            return Results.Ok(new { deleted });
        });
    }

    /// <summary>A script as the pages that add steps show it: what it asks for, and what it does once that is set.</summary>
    private static object ScriptRow(DeviceScript s) =>
        new { id = s.Id, name = s.Name, about = s.About, minutes = s.Minutes, builtIn = s.BuiltIn, topic = s.Topic, says = s.Says, options = ScriptOptions.Shown(s) };

    /// <summary>The groups, and the approved computers someone may know of: what Add computers or groups offers, for a job and a workflow alike.</summary>
    public static IEnumerable<object> GroupRows(HttpContext context) =>
        context.RequestServices.GetRequiredService<DeviceGroups>().All().Select(g => new { id = g.Id, name = g.Name, parent = g.Parent });

    public static IEnumerable<object> ComputerRows(HttpContext context)
    {
        var (groups, clients) = (context.RequestServices.GetRequiredService<DeviceGroups>(), context.RequestServices.GetRequiredService<Clients>());
        return clients.All().Where(c => c.Approved is not null && DeviceGroups.Sees(context, c))
            .Select(c => new { id = c.Id, computer = c.Computer, chain = groups.Chain(c), online = clients.IsOnline(c), user = c.User, os = c.Os, never = Installs.Never(c) });
    }

    private static bool Sees(HttpContext context) => Access.Can(context, Permissions.JobsView) || Access.Can(context, Permissions.JobsManage);

    /// <summary>A job as the lists show it: its steps, where and when it runs, how its last run went and the one under way, and whether this person may change it. Network lists its scan jobs this way too.</summary>
    public static object Row(HttpContext context, Job job)
    {
        var services = context.RequestServices;
        var jobs = services.GetRequiredService<Jobs>();
        var runner = services.GetRequiredService<JobRunner>();
        var (last, going) = services.GetRequiredService<JobHistory>().Latest(job.Id);
        return new
        {
            id = job.Id,
            name = job.Name,
            about = job.About,
            on = job.On,
            steps = job.Steps.Select(s => new { kind = s.Kind, pick = s.Pick, scan = s.Scan, set = s.Set, title = jobs.Title(s) }),
            all = RunsOn.Everywhere(job),
            groups = jobs.GroupsOf(job).Select(g => g.Id),
            clients = job.Clients ?? [],
            @if = job.If,
            ifText = job.IfText,
            where = jobs.Where(job),
            workflows = services.GetRequiredService<Workflows>().Including(job.Id).Select(w => new { id = w.Id, name = w.Draft?.Name ?? w.Name, when = w.When, below = w.Below }),
            erases = jobs.Erases(job),
            computers = Jobs.UsesComputers(job) ? jobs.Targets(job).Count : (int?) null,
            when = job.When,
            at = job.At,
            date = job.Date,
            day = job.Day,
            monthDay = job.MonthDay,
            ends = job.Ends,
            until = job.Until,
            times = job.Times,
            runs = job.Runs,
            busy = job.Busy,
            retry = job.Retry,
            offline = job.Offline,
            fails = job.Fails,
            alert = job.Alert,
            by = job.By,
            made = job.Made,
            changed = job.Changed,
            next = JobSchedule.NextUtc(job, services.GetRequiredService<TimeProvider>()),
            last = last is null ? null : Brief(runner, last),
            going = going is null ? null : Brief(runner, going),
            canChange = MayChange(context, jobs, job),
        };
    }

    public static IResult Forbidden(string error) => Results.Json(new { error }, statusCode: StatusCodes.Status403Forbidden);

    // A run in brief: when, who started it, the step it is on, and how it went on its computers.
    private static object Brief(JobRunner runner, JobRun run)
    {
        var (doing, off) = run.State == JobRunner.Running ? runner.Progress(run) : (0, 0);
        return new
        {
            id = run.Id,
            by = run.By,
            started = run.Started,
            finished = run.Finished,
            state = run.State,
            @try = run.Try,
            of = run.Of,
            done = DoneOn(run),
            failed = run.FailedOn.Count,
            off = run.OffOn.Count,
            problem = run.Problem,
            again = run.Again,
            step = run.At < run.Steps.Count ? run.Steps[run.At].Title : null,
            at = run.At,
            steps = run.Steps.Count,
            doing,
            waiting = off,
        };
    }

    // How many computers a finished run completed on: the ones every step reached. None when it ended before any step went to a computer.
    private static int DoneOn(JobRun run)
    {
        var reachedComputers = run.Steps.Any(s => s.Device is not null);
        if (run.State == JobRunner.Running || !reachedComputers)
        {
            return 0;
        }
        return run.Clients.Except(run.FailedOn).Count();
    }

    // Reimaging more than a few computers takes typing how many, as running anything else on that many does.
    public static IResult? Brake(Jobs jobs, Job job, int? typed) => jobs.Erases(job) is var on && on > DevicesApi.Brake && typed != on
        ? Results.BadRequest(new { error = $"This job erases {on} computers. Type {on} to confirm.", count = on }) : null;

    /// <summary>The permissions these steps take when they are done by hand: what Imaging asks of a setup too.</summary>
    public static List<string> NeedsOf(HttpContext context, IEnumerable<JobPart> steps) => [.. steps.SelectMany(s => Needs(context, s)).Distinct()];

    // The permissions a step takes when it is done by hand. Reimaging takes what its setup's steps take too.
    private static List<string> Needs(HttpContext context, JobPart step)
    {
        var services = context.RequestServices;
        switch (step.Kind)
        {
            case Jobs.RunScript:
                return string.IsNullOrEmpty(step.Pick) ? [] : [ScriptAccess.Need(step.Pick)]; // none picked yet: saving it says so
            case Jobs.Reimage:
                var setups = services.GetRequiredService<SetupStore>();
                return [Permissions.SeatsActions, Permissions.ScriptsRun, .. setups.Find(step.Pick) is { } setup ? NeedsOf(context, setups.Steps(setup)) : []];
            case Jobs.Install or Jobs.InstallGroup:
                return [Permissions.SeatsInstalls];
            case Jobs.Scan:
                return [Permissions.NetworkScan];
            default:
                return [Permissions.SeatsActions];
        }
    }

    // Why someone can't make this job, or null when they can: a step their roles don't allow, or computers it runs on where their roles can't do its steps.
    public static string? WhyNot(HttpContext context, Jobs jobs, Job job)
    {
        var needs = NeedsOf(context, job.Steps);
        if (needs.Any(p => !DevicesApi.Allows(context, p)))
        {
            return "You do not have permission to run one of these steps, so you cannot add it to a job.";
        }
        return Jobs.UsesComputers(job) ? WhyNotOn(context, jobs, job, needs) : null;
    }

    /// <summary>Why someone's roles can't do what these need on every computer a job runs on, or null when they can.</summary>
    public static string? WhyNotOn(HttpContext context, Jobs jobs, Job job, List<string> needs)
    {
        // Scanning the network isn't done on a computer, so a group's level doesn't decide it.
        var (reached, everywhere) = DevicesApi.Works(context, needs.Where(p => p != Permissions.NetworkScan));
        if (everywhere)
        {
            return null;
        }
        // A workflow that runs this job runs its steps on the workflow's computers.
        var groups = context.RequestServices.GetRequiredService<DeviceGroups>();
        if (job.Id.Length > 0 && context.RequestServices.GetRequiredService<Workflows>().Including(job.Id).FirstOrDefault(w => !jobs.Reaches(w).All(reached.Contains)) is { } above)
        {
            return $"The workflow {above.Name} runs this job in groups where your roles cannot run these steps.";
        }
        if (jobs.Reaches(job).All(reached.Contains))
        {
            return null;
        }
        if (RunsOn.Everywhere(job))
        {
            return "Your roles cannot run these steps on every computer. Add the groups where they can instead.";
        }
        return jobs.GroupsOf(job).FirstOrDefault(g => !groups.With(g.Id).All(reached.Contains)) is { } over
            ? $"Your roles cannot run these steps on every computer in {over.Name}, or a group inside it." : "Your roles cannot run these steps on every computer you added.";
    }

    /// <summary>Whether someone may change, run or turn on a job: they could have made it as it is.</summary>
    public static bool MayChange(HttpContext context, Jobs jobs, Job job) => Access.Can(context, Permissions.JobsManage) && WhyNot(context, jobs, job) is null;

    public static string Above(Job job) =>
        $"The job {job.Name} does something your roles cannot do, or runs on computers where they cannot. Someone whose roles can may change it, run it or turn it on.";
}

public sealed record JobOnForm(bool On, int? Count = null);

/// <summary>Count is how many computers it erases, typed, for a job that reimages many.</summary>
public sealed record JobRunForm(int? Count = null);

public sealed record JobIdsForm(List<string>? Ids);
