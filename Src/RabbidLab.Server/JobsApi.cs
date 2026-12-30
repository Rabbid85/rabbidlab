namespace RabbidLab.Server;

public sealed record JobOnForm(bool On, int? Count = null);

public sealed record JobRunForm(int? Count = null);

public sealed record JobIdsForm(List<string>? Ids);

/// <summary>Automation, Jobs</summary>
public static class JobsApi
{
    private const string Gone = "That job no longer exists.";
    private const string NoComputers = "This job has no computers of its own. Add some, or run a workflow that runs it.";

    public static void MapJobsApi(this WebApplication app)
    {
        app.MapGet("/api/jobs", List);
        app.MapGet("/api/jobs/{id}/runs", ListRuns);
        app.MapGet("/api/jobs/catalog", ListChoices);
        app.MapPost("/api/jobs", Save);
        app.MapPost("/api/jobs/{id}/run", Run);
        app.MapPost("/api/jobs/{id}/on", TurnOn);
        app.MapPost("/api/jobs/delete", Delete);
    }

    private static IResult List(HttpContext context, Jobs jobs)
    {
        if (!JobPermissions.CanSee(context))
        {
            return Access.NotAllowed();
        }

        return Results.Ok(new
        {
            canManage = Access.Can(context, Permissions.JobsManage),
            seesDevices = DeviceAccess.SeesJobs(context),
            jobs = jobs.All().Select(job => JobRows.Of(context, job)),
        });
    }

    private static IResult ListRuns(string id, HttpContext context, Jobs jobs, JobHistory history, JobRunner runner)
    {
        if (!JobPermissions.CanSee(context))
        {
            return Access.NotAllowed();
        }

        if (jobs.Find(id) is null)
        {
            return Results.NotFound(new { error = Gone });
        }

        return Results.Ok(history.Of(id).Select(run => JobRows.Run(runner, run)));
    }

    // what New job, Install and Run scripts offer this person
    private static IResult ListChoices(
        HttpContext context, DeviceScripts scripts, DeviceApps apps, SoftwareGroups softwareGroups, Roles roles, BootMedia media)
    {
        if (!Access.Can(context, Permissions.JobsManage))
        {
            return Access.NotAllowed();
        }

        var who = Who.Of(context.User);
        var installs = Access.Can(context, Permissions.SeatsInstalls);
        var actions = Access.Can(context, Permissions.SeatsActions);
        var reimages = actions && Access.Can(context, Permissions.ScriptsRun);

        return Results.Ok(new
        {
            scripts = scripts.All().Where(script => roles.ScriptBest(who, script) >= ScriptAccess.Run).Select(ScriptChoice),
            topics = BuiltInScripts.Topics,
            apps = installs ? apps.All().Select(AppChoice) : [],
            swgroups = installs
                ? softwareGroups.All().Select(group => new { id = group.Id, name = group.Name, apps = group.Apps })
                : [],
            actions,
            setups = reimages ? SetupChoices(context) : [],
            bootReady = media.Ready(null) is not null,
            scan = Access.Can(context, Permissions.NetworkScan),
            limits = Limits(),
            groups = JobRows.Groups(context),
            computers = JobRows.Computers(context),
            server = Environment.MachineName,
        });
    }

    private static object ScriptChoice(DeviceScript script) => new
    {
        id = script.Id,
        name = script.Name,
        about = script.About,
        minutes = script.Minutes,
        builtIn = script.BuiltIn,
        topic = script.Topic,
        says = script.Says,
        options = ScriptOptions.Shown(script),
    };

    private static object AppChoice(DeviceApp app) => new
    {
        id = app.Id,
        name = app.Name,
        minutes = DeviceApps.TimeLimitOf(app),
        type = app.Type,
        version = app.Version,
        publisher = app.Publisher,
    };

    // the ones without an image too, the page says why they can't be used
    private static IEnumerable<object> SetupChoices(HttpContext context)
    {
        var services = context.RequestServices;
        var jobs = services.GetRequiredService<Jobs>();
        var images = services.GetRequiredService<Images>();
        var setups = services.GetRequiredService<SetupStore>();
        var blockNames = setups.Blocks().ToDictionary(block => block.Id, block => block.Name);

        return setups.All().Select(setup => new
        {
            id = setup.Id,
            name = setup.Name,
            about = setup.About,
            image = images.Find(setup.Image) is { } image ? new { name = image.Name, os = image.Os, size = image.Size } : null,
            blocks = setup.Blocks.Select(block => blockNames.GetValueOrDefault(block)).OfType<string>(),
            steps = setups.Steps(setup).Select(step => new { kind = step.Kind, pick = step.Pick, title = jobs.Title(step) }),
        });
    }

    // minutes before a step gets stopped
    private static object Limits() => new
    {
        updates = UpdateScripts.Install().Minutes,
        restart = DeviceActions.Restart().Minutes,
        shutdown = DeviceActions.Shutdown().Minutes,
        gpupdate = DeviceActions.GpUpdate().Minutes,
        message = DeviceActions.Message("-").Minutes,
        bitlocker = SetupActions.BitLocker().Minutes,
        power = SetupActions.PowerPlan(null).Minutes,
        apps = SetupActions.RemoveApps(null).Minutes,
    };

    private static IResult Save(
        JobForm form, HttpContext context, Jobs jobs, Workflows workflows, JobRunner runner, Confirmations confirm, ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        form = form with { Steps = [.. (form.Steps ?? []).OfType<JobPart>()] };
        var isNew = string.IsNullOrEmpty(form.Id);
        if (!isNew && jobs.Find(form.Id) is { } old && !JobPermissions.MayChange(context, old))
        {
            return JobPermissions.NotTheirs(old);
        }

        var wanted = Wanted(form, jobs);
        if (JobPermissions.WhyNot(context, wanted) is { } why)
        {
            return Access.Forbidden(why);
        }

        if (form.On != false && JobPermissions.UnlessCounted(jobs.Erases(wanted), form.Count) is { } uncounted)
        {
            return uncounted;
        }

        if (!isNew && Jobs.Reimages(wanted.Steps) && WorkflowInTheWay(workflows, wanted.Id) is { } workflow)
        {
            return Results.BadRequest(new
            {
                error = $"The workflow {workflow.Name} runs this job. A job that reimages computers can only be in a workflow "
                    + "that starts when a computer is approved.",
            });
        }

        var who = ActivityLog.Who(context);
        var (job, problem) = jobs.Save(form, who);
        if (job is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var steps = string.Join(", then ", job.Steps.Select(jobs.Title));
        log.Record(
            context,
            "clients",
            "job.save",
            $"{(isNew ? "Added" : "Changed")} the job {job.Name}",
            "ok",
            $"{steps}. {(job.On ? "Turned on" : "Turned off")}.",
            target: job.Name);

        var where = jobs.Where(job);
        var runsNow = job.On && (job.When == JobSchedule.Now || form.Run);
        if (!runsNow)
        {
            return Results.Ok(new { id = job.Id, where });
        }

        if (HasNoComputers(job))
        {
            return Results.Ok(new { id = job.Id, where, problem = NoComputers });
        }

        // no run id when it was over right away, the page says it started otherwise
        var run = runner.RunNow(job, who);
        var ran = run.State != JobRunner.Failed;
        return Results.Ok(new { id = job.Id, where, run = ran ? run.Id : null, problem = run.Problem });
    }

    // the form as a job, good enough to check who may save it
    private static Job Wanted(JobForm form, Jobs jobs)
    {
        var (groups, clients) = jobs.On(form);
        return new Job
        {
            Id = form.Id ?? "",
            Steps = form.Steps!,
            Groups = groups,
            Clients = clients,
            If = form.If ?? RunsOn.Always,
            IfText = form.IfText,
        };
    }

    private static Workflow? WorkflowInTheWay(Workflows workflows, string job) =>
        workflows.Including(job).FirstOrDefault(workflow => workflow.When != Workflows.Approved);

    private static bool HasNoComputers(Job job) => Jobs.UsesComputers(job) && Jobs.Nowhere(job);

    private static IResult Run(string id, JobRunForm? form, HttpContext context, Jobs jobs, JobRunner runner, Confirmations confirm)
    {
        if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (jobs.Find(id) is not { } job)
        {
            return Results.NotFound(new { error = Gone });
        }

        if (!JobPermissions.MayChange(context, job))
        {
            return JobPermissions.NotTheirs(job);
        }

        if (JobPermissions.UnlessCounted(jobs.Erases(job), form?.Count) is { } uncounted)
        {
            return uncounted;
        }

        if (HasNoComputers(job))
        {
            return Results.BadRequest(new { error = NoComputers });
        }

        var run = runner.RunNow(job, ActivityLog.Who(context));
        return Results.Ok(new { run = run.Id, state = run.State, problem = run.Problem });
    }

    private static IResult TurnOn(string id, JobOnForm form, HttpContext context, Jobs jobs, Confirmations confirm, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
        {
            return refused;
        }

        // off always works, no confirming, no roles in the way
        if (form.On && confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        if (jobs.Find(id) is not { } job)
        {
            return Results.NotFound(new { error = Gone });
        }

        if (form.On && WhyNotOn(context, jobs, job, form.Count) is { } not)
        {
            return not;
        }

        jobs.TurnOn(id, form.On);
        log.Record(context, "clients", "job.on", $"Turned {(form.On ? "on" : "off")} the job {job.Name}", target: job.Name);
        return Results.Ok();
    }

    private static IResult? WhyNotOn(HttpContext context, Jobs jobs, Job job, int? count)
    {
        if (!JobPermissions.MayChange(context, job))
        {
            return JobPermissions.NotTheirs(job);
        }

        if (job.When != JobSchedule.Manual && HasNoComputers(job))
        {
            return Results.BadRequest(new { error = $"{job.Name} has no computers. Add some before you enable it." });
        }

        return JobPermissions.UnlessCounted(jobs.Erases(job), count);
    }

    private static IResult Delete(JobIdsForm form, HttpContext context, Jobs jobs, Workflows workflows, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
        {
            return refused;
        }

        var wanted = (form.Ids ?? []).Distinct().Select(jobs.Find).OfType<Job>().ToList();
        foreach (var job in wanted)
        {
            if (workflows.Including(job.Id) is [var workflow, ..])
            {
                var name = workflow.Draft?.Name ?? workflow.Name;
                return Results.BadRequest(new
                {
                    error = $"The workflow {name} runs the job {job.Name}. Remove the job from the workflow first.",
                });
            }
        }

        var deleted = 0;
        foreach (var job in wanted)
        {
            if (jobs.Delete(job.Id) is null)
            {
                continue;
            }

            log.Record(context, "clients", "job.delete", $"Deleted the job {job.Name}", target: job.Name);
            deleted++;
        }

        return Results.Ok(new { deleted });
    }
}
