namespace RabbidLab.Server;

/// <summary>the jobs on the Activity page, it keeps nothing itself and reads it all from where it lives</summary>
public static class QueueApi
{
    private const string Retry = "retry";
    private const string Again = "again";

    public static void MapQueueApi(this WebApplication app)
    {
        app.MapGet("/api/queue", (HttpContext context) => Show(context, view => new { rows = view.Rows() }));
        app.MapGet("/api/queue/count", (HttpContext context) => Show(context, view => new { count = view.CountOpen() }));
        app.MapGet("/api/queue/next", (HttpContext context) => Show(context, view => new { rows = view.UpNext() }));
        app.MapGet("/api/queue/now", (HttpContext context) => Show(context, view => new
        {
            running = view.RunningNow(),
            failed = view.FailedOn(),
            work = view.Work(),
        }));
        app.MapGet("/api/queue/{from}/{id}", ShowOne);
        app.MapGet("/api/queue/run/{id}/each", (string id, HttpContext context) =>
            Show(context, view => new { rows = view.EachRun(id) }));

        app.MapPost("/api/queue/run/{id}/stop", StopRun);
        app.MapPost("/api/queue/run/{id}/{act:regex(^(retry|again)$)}", RepeatRun);
        app.MapPost("/api/queue/run/{id}/resolve", ResolveRun);
        app.MapPost("/api/queue/device/{id}/{act:regex(^(retry|again)$)}", RepeatDeviceJob);
        app.MapPost("/api/queue/device/{id}/resolve", ResolveDeviceJob);
        app.MapPost("/api/queue/job/{id}/skip", SkipNextRun);
    }

    private static IResult Show(HttpContext context, Func<QueueView, object> read)
    {
        var view = new QueueView(context);
        return view.SeesAnything ? Results.Ok(read(view)) : Access.NotAllowed();
    }

    private static IResult ShowOne(string from, string id, HttpContext context)
    {
        var view = new QueueView(context);
        if (!view.SeesAnything)
        {
            return Access.NotAllowed();
        }

        return view.Detail(from, id) is { } detail ? Results.Ok(detail) : Gone();
    }

    private static IResult Gone() => Results.NotFound(new { error = "This is no longer in Activity." });

    private static IResult StopRun(string id, HttpContext context, JobHistory history, JobRunner runner, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        if (history.Find(id) is not { } run)
        {
            return Gone();
        }

        if (!new QueueView(context).Manages(run))
        {
            return Access.NotAllowed();
        }

        if (runner.Stop(id, ActivityLog.Who(context)) is { } problem)
        {
            return Results.BadRequest(new { error = problem });
        }

        log.Record(context, "clients", "job.stop", $"Stopped {run.Name ?? "a job"}", "ok", $"Run {id}", target: run.Name);
        return Results.Ok();
    }

    // retry only takes the computers it failed on, again takes them all
    private static IResult RepeatRun(
        string id,
        string act,
        JobRunForm? form,
        HttpContext context,
        JobHistory history,
        JobRunner runner,
        Jobs jobs,
        Confirmations confirm)
    {
        if ((Access.Refuse(context) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (history.Find(id) is not { State: not JobRunner.Running } run)
        {
            return Gone();
        }

        var view = new QueueView(context);
        if (!view.MayRepeat(run))
        {
            return Access.NotAllowed();
        }

        var only = act == Retry && run.FailedOn.Count > 0 ? run.FailedOn : null;
        if (jobs.Find(run.Job) is { } saved)
        {
            if (JobPermissions.UnlessCounted(jobs.Erases(saved), form?.Count) is { } uncounted)
            {
                return uncounted;
            }
        }
        else
        {
            // not a saved job, so check it like someone just made it for these computers
            var loose = new Job { Steps = run.Parts, Clients = [.. only ?? run.Everyone()], Groups = [] };
            if (JobPermissions.WhyNot(context, loose) is { } why)
            {
                return Access.Forbidden(why);
            }
        }

        var who = ActivityLog.Who(context);
        var line = act == Retry ? view.SameLine(run) : [];
        var started = runner.RunAgain(run, only, who);
        foreach (var old in line)
        {
            runner.Retried(old, who);
        }

        return Results.Ok(new { id = $"{QueueView.FromRun}:{started.Id}", state = started.State, problem = started.Problem });
    }

    private static IResult ResolveRun(string id, HttpContext context, JobHistory history, JobRunner runner, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        if (history.Find(id) is not { State: JobRunner.Failed } run)
        {
            return Gone();
        }

        var view = new QueueView(context);
        if (!view.Manages(run))
        {
            return Access.NotAllowed();
        }

        foreach (var same in view.SameLine(run))
        {
            runner.Resolve(same, ActivityLog.Who(context));
        }

        log.Record(context, "clients", "job.resolve", $"Marked {run.Name ?? "a job"} as resolved", "ok", $"Run {id}", target: run.Name);
        return Results.Ok();
    }

    private static IResult RepeatDeviceJob(
        string id,
        string act,
        JobRunForm? form,
        HttpContext context,
        DeviceJobs devices,
        Clients clients,
        Confirmations confirm,
        ActivityLog log)
    {
        if ((Access.Refuse(context) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (FindByHand(devices, id) is not { } job)
        {
            return Gone();
        }

        var view = new QueueView(context);
        if (QueueView.NeedOf(job) is not { } need || !Access.Can(context, need))
        {
            return Access.NotAllowed();
        }

        var computers = job.Targets
            .Where(target => act == Again || DeviceJobs.HasFailed(target.State))
            .Select(target => clients.Find(target.Client))
            .OfType<Client>()
            .Where(client => client.Approved is not null)
            .ToList();
        if (computers.Count == 0)
        {
            return Results.BadRequest(new { error = "None of its computers are in Devices any more." });
        }

        if (DeviceGroups.Refuse(context, need, computers) is { } outOfReach)
        {
            return outOfReach;
        }

        if (computers.Count > DevicesApi.Brake && form?.Count != computers.Count)
        {
            return Results.BadRequest(new
            {
                error = $"This affects {computers.Count} computers. Type {computers.Count} to confirm.",
                count = computers.Count,
            });
        }

        if (view.WhyNot(job, computers) is { } why)
        {
            return Access.Forbidden(why);
        }

        var who = ActivityLog.Who(context);
        var again = new NewDeviceJob(who, job.Kind, job.Title, view.StepsOf(job), job.Expires - job.At)
        {
            Script = job.Script,
            Workflow = job.Workflow,
        };
        var made = devices.Add(again, computers);
        if (act == Retry)
        {
            devices.Retried(id, who);
        }

        log.Record(
            context,
            "clients",
            "job.run",
            $"Ran {QueueView.TitleOf(job)} again on {Workflows.Computers(computers)}",
            "ok",
            $"Job {made.Id}, SHA-256 {DeviceActions.Fingerprint(made.Steps)}",
            target: Workflows.Computers(computers));
        return Results.Ok(new { id = $"{QueueView.FromDevices}:{made.Id}" });
    }

    // what a job sent has a run of its own
    private static DeviceJob? FindByHand(DeviceJobs devices, string id) =>
        devices.Read(all => all.FirstOrDefault(sent => sent.Id == id && sent.Kind != DeviceJobs.ByJob));

    private static IResult ResolveDeviceJob(string id, HttpContext context, DeviceJobs devices, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        if (!DeviceAccess.SeesJobs(context))
        {
            return Access.NotAllowed();
        }

        if (FindByHand(devices, id) is not { } job || !new QueueView(context).Shows(job))
        {
            return Gone();
        }

        devices.Resolve(id, ActivityLog.Who(context));
        log.Record(
            context,
            "clients",
            "job.resolve",
            $"Marked {QueueView.TitleOf(job)} as resolved",
            "ok",
            $"Job {id}",
            target: QueueView.TitleOf(job));
        return Results.Ok();
    }

    private static IResult SkipNextRun(string id, HttpContext context, Jobs jobs, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
        {
            return refused;
        }

        if (jobs.Find(id) is not { } job)
        {
            return Gone();
        }

        // it only runs once, so skipping it is turning it off
        if (!JobSchedule.Repeats(job.When))
        {
            jobs.TurnOn(id, false);
            log.Record(context, "clients", "job.on", $"Turned off the job {job.Name}", target: job.Name);
            return Results.Ok();
        }

        if (!jobs.SkipNext(id))
        {
            return Results.BadRequest(new { error = $"{job.Name} has no run to skip." });
        }

        log.Record(context, "clients", "job.skip", $"Skipped the next run of the job {job.Name}", target: job.Name);
        return Results.Ok();
    }
}
