namespace RabbidLab.Server;

/// <summary>running things on computers, and what came of it. Anything that runs code wants Confirm it's you and gets logged</summary>
public static class DevicesApi
{
    /// <summary>more computers than this and they have to type how many</summary>
    public const int Brake = 10;

    /// <summary>how long a computer that's off has to pick up a job</summary>
    public static readonly TimeSpan Life = TimeSpan.FromHours(24);

    /// <summary>same, for what only makes sense right now</summary>
    public static readonly TimeSpan Soon = TimeSpan.FromMinutes(15);

    public static void MapDevicesApi(this WebApplication app)
    {
        app.MapPost("/api/devices/run", Run);
        app.MapPost("/api/devices/wake", Wake);
        app.MapGet("/api/devices/jobs", ListJobs);
        app.MapGet("/api/devices/jobs/{id}", ShowJob);
        app.MapGet("/api/devices/jobs/{id}/output/{client}", ShowOutput);
        app.MapPost("/api/devices/jobs/{id}/cancel", Cancel);

        // the client's side
        app.MapPost("/api/clients/jobs/take", Take);
        app.MapPost("/api/clients/jobs/done", Done);
    }

    private static IResult Run(RunForm form, HttpContext context, Clients clients, DeviceJobs jobs, Confirmations confirm, ActivityLog log)
    {
        var run = new DeviceRun(context, form);
        if (run.Permission is not { } permission)
        {
            return Results.BadRequest(new { error = "Select a script or action to run." });
        }

        if ((Access.RefuseUnless(context, permission) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        var computers = Approved(clients, form.Clients);
        if (computers.Count == 0)
        {
            return Results.BadRequest(new { error = "Select at least one approved computer." });
        }

        if (DeviceGroups.Refuse(context, permission, computers) is { } above)
        {
            return above;
        }

        if (computers.Count > Brake && form.Count != computers.Count)
        {
            return Results.BadRequest(new
            {
                error = $"This affects {computers.Count} computers. Type {computers.Count} to confirm.",
                count = computers.Count,
            });
        }

        var (work, problem) = run.Build(computers);
        if (work is null)
        {
            return problem!;
        }

        if (form.Kind == DeviceJobs.Client)
        {
            context.RequestServices.GetRequiredService<ClientRollout>().Ask(computers);
        }

        var wanted = new NewDeviceJob(ActivityLog.Who(context), form.Kind!, work.Title, work.Steps, run.IsForNow ? Soon : Life)
        {
            Script = run.ScriptId,
        };
        var job = jobs.Add(wanted, computers);

        var detail = $"Job {job.Id}, SHA-256 {DeviceActions.Fingerprint(work.Steps)}";
        if (form.Kind == DeviceJobs.Message)
        {
            detail += $", message: {form.Text!.Trim()}";
        }

        log.Record(
            context,
            "clients",
            "job.run",
            work.Logged(Workflows.Computers(computers)),
            "ok",
            detail,
            target: Workflows.Computers(computers));
        return Results.Ok(new { id = job.Id });
    }

    // no code runs anywhere for this one, so no Confirm it's you
    private static async Task<IResult> Wake(WakeForm form, HttpContext context, Clients clients, Waker waker, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsActions) is { } refused)
        {
            return refused;
        }

        var computers = Approved(clients, form.Clients);
        if (computers.Count == 0)
        {
            return Results.BadRequest(new { error = "Select at least one approved computer." });
        }

        if (DeviceGroups.Refuse(context, Permissions.SeatsActions, computers) is { } above)
        {
            return above;
        }

        if (computers.Count > Waker.Most)
        {
            return Results.BadRequest(new { error = $"You can wake up to {Waker.Most} computers at a time." });
        }

        var results = await waker.Wake(computers, context.RequestAborted);
        var outcome = results.Any(result => result.Problem is null) ? "ok" : "failed";
        var detail = string.Join("; ", results.Select(result => result.Problem is null
            ? $"{result.Computer} from {string.Join(" and ", result.Via)}"
            : $"{result.Computer}: {result.Problem}"));
        log.Record(
            context,
            "clients",
            "devices.wake",
            $"Sent a wake-up to {Workflows.Computers(computers)}",
            outcome,
            detail,
            target: Workflows.Computers(computers));

        return Results.Ok(new
        {
            results = results.Select(result => new
            {
                client = result.Client,
                computer = result.Computer,
                sent = result.Problem is null,
                via = result.Via,
                problem = result.Problem,
            }),
        });
    }

    // computers their roles can't see are left out, and so is a job with nothing left
    private static IResult ListJobs(string? client, HttpContext context, DeviceJobs jobs)
    {
        if (!DeviceAccess.SeesJobs(context))
        {
            return Access.NotAllowed();
        }

        var hidden = DeviceGroups.HiddenIds(context);
        return Results.Ok(jobs.Read(all => all
            .Select(job => (Job: job, Targets: job.Targets.Where(target => !hidden.Contains(target.Client)).ToList()))
            .Where(row => row.Targets.Exists(target => client is null || target.Client == client))
            .Select(row => new
            {
                id = row.Job.Id,
                at = row.Job.At,
                by = row.Job.By,
                kind = row.Job.Kind,
                title = row.Job.Title,
                workflow = row.Job.Workflow,
                expires = row.Job.Expires,
                computers = row.Targets.Count,
                names = row.Targets.Take(3).Select(target => target.Computer).ToList(),
                states = row.Targets.GroupBy(target => target.State).ToDictionary(state => state.Key, state => state.Count()),
                state = client is null ? null : row.Targets.Find(target => target.Client == client)!.State,
            })
            .ToList()));
    }

    private static IResult ShowJob(string id, HttpContext context, DeviceJobs jobs)
    {
        if (!DeviceAccess.SeesJobs(context))
        {
            return Access.NotAllowed();
        }

        var hidden = DeviceGroups.HiddenIds(context);
        return jobs.Read(all =>
        {
            var job = all.FirstOrDefault(job => job.Id == id);
            var targets = job?.Targets.Where(target => !hidden.Contains(target.Client)).ToList() ?? [];
            if (job is null || targets.Count == 0)
            {
                return Results.NotFound(new { error = "That job is no longer in the job history." });
            }

            return Results.Ok(new
            {
                id = job.Id,
                at = job.At,
                by = job.By,
                kind = job.Kind,
                title = job.Title,
                workflow = job.Workflow,
                expires = job.Expires,
                steps = job.Steps.Select(step => new
                {
                    title = step.Title,
                    language = step.Language,
                    text = Images.Shown(step.Text),
                    minutes = step.Minutes,
                }).ToList(),
                targets = targets.Select(target => new
                {
                    client = target.Client,
                    computer = target.Computer,
                    state = target.State,
                    sent = target.Sent,
                    finished = target.Finished,
                    problem = target.Problem,
                    steps = target.Steps
                        .Select(step => new { exit = step.Exit, seconds = step.Seconds, timedOut = step.TimedOut })
                        .ToList(),
                }).ToList(),
            });
        });
    }

    private static IResult ShowOutput(string id, string client, HttpContext context, DeviceJobs jobs)
    {
        if (!DeviceAccess.SeesJobs(context))
        {
            return Access.NotAllowed();
        }

        var output = DeviceGroups.HiddenIds(context).Contains(client) ? null : jobs.Output(id, client);
        return Results.Ok(new { output = output ?? [] });
    }

    private static IResult Cancel(string id, HttpContext context, DeviceJobs jobs, ActivityLog log)
    {
        if (Access.Refuse(context) is { } refused)
        {
            return refused;
        }

        if (!DeviceAccess.SeesJobs(context))
        {
            return Access.NotAllowed();
        }

        var cancelled = jobs.Cancel(id, DeviceGroups.HiddenIds(context));
        if (cancelled > 0)
        {
            var computers = cancelled == 1 ? "1 computer" : $"{cancelled} computers";
            log.Record(context, "clients", "job.cancel", $"Cancelled a job for {computers} that had not started it", "ok", $"Job {id}");
        }

        return Results.Ok(new { cancelled });
    }

    private static IResult Take(HttpContext context, Clients clients, DeviceJobs jobs)
    {
        if (ClientAuth.Caller(context, clients) is not { Approved: not null } client)
        {
            return ClientAuth.Unknown();
        }

        return Results.Ok(new
        {
            jobs = jobs.Take(client.Id).Select(job => new
            {
                id = job.Id,
                steps = job.Steps.Select(step => new
                {
                    language = step.Language,
                    text = step.Text,
                    minutes = step.Minutes,
                    goOn = step.GoOn,
                }),
            }),
        });
    }

    private static IResult Done(JobReport report, HttpContext context, Clients clients, DeviceJobs jobs)
    {
        if (ClientAuth.Caller(context, clients) is not { } client)
        {
            return ClientAuth.Unknown();
        }

        return jobs.Finish(client.Id, report) ? Results.Ok() : Results.NotFound();
    }

    private static List<Client> Approved(Clients clients, List<string>? ids) =>
        [.. (ids ?? []).Distinct().Select(clients.Find).OfType<Client>().Where(client => client.Approved is not null)];
}
