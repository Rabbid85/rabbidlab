namespace RabbidLab.Server;

/// <summary>setups: saving, deleting and running them. Their steps are job steps, so everything here takes what a job takes</summary>
public static class ImagingApi
{
    public static void MapImagingApi(this WebApplication app)
    {
        app.MapGet("/api/imaging", List);
        app.MapPost("/api/imaging/setups", Save);
        app.MapPost("/api/imaging/setups/{id}/delete", Delete);
        app.MapPost("/api/imaging/setups/{id}/run", Run);
        app.MapPost("/api/imaging/blocks/{id}/delete", DeleteBlock);
    }

    private static IResult List(HttpContext context, SetupStore store, Images images, Jobs jobs, JobHistory history)
    {
        if (!JobPermissions.CanSee(context))
        {
            return Access.NotAllowed();
        }

        var setups = store.All();
        return Results.Ok(new
        {
            canManage = Access.Can(context, Permissions.JobsManage),
            setups = setups.Select(setup => Shown(setup, store, history)),
            images = images.All().Select(image => new { id = image.Id, name = image.Name, os = image.Os, size = image.Size }),
            blocks = store.Blocks().Select(block => new
            {
                id = block.Id,
                name = block.Name,
                by = block.By,
                changed = block.Changed,
                steps = block.Steps.Select(step => new { kind = step.Kind, pick = step.Pick, set = step.Set, title = jobs.Title(step) }),
                used = setups.Where(setup => setup.Blocks.Contains(block.Id)).Select(setup => setup.Name),
            }),
        });
    }

    private static object Shown(Setup setup, SetupStore store, JobHistory history)
    {
        var (last, going) = history.Latest(Imaging.RunPrefix + setup.Id);
        return new
        {
            id = setup.Id,
            name = setup.Name,
            about = setup.About,
            image = setup.Image,
            blocks = setup.Blocks,
            by = setup.By,
            changed = setup.Changed,
            steps = store.Steps(setup).Count,
            last = Shown(last),
            going = Shown(going),
        };
    }

    private static object? Shown(JobRun? run) => run is null ? null : new
    {
        id = run.Id,
        state = run.State,
        started = run.Started,
        finished = run.Finished,
        problem = run.Problem,
        of = run.Of,
        by = run.By,
    };

    private static IResult Save(
        ImagingSetupForm form,
        HttpContext context,
        Imaging imaging,
        SetupStore store,
        Jobs jobs,
        Confirmations confirm,
        ActivityLog log)
    {
        if (RefuseChange(context, confirm) is { } refused)
        {
            return refused;
        }

        form = Imaging.WithoutEmpty(form);

        // the steps it has now as well, or they could take out what they may not run
        var isNew = string.IsNullOrEmpty(form.Id);
        var before = store.Find(form.Id) is { } old ? Refused(context, store.Steps(old)) : null;
        if ((before ?? Refused(context, Imaging.StepsOf(form)) ?? RefuseForJobs(form, context, store, jobs)) is { } notAllowed)
        {
            return notAllowed;
        }

        var (setup, problem) = imaging.Save(form, ActivityLog.Who(context));
        if (setup is null)
        {
            return Bad(problem);
        }

        var blocks = string.Join(", then ", form.Blocks!.Select(block => block.Name?.Trim()));
        log.Record(
            context,
            "clients",
            "setup.save",
            $"{(isNew ? "Added" : "Changed")} the setup {setup.Name}",
            "ok",
            $"Blocks: {blocks}.",
            target: setup.Name);
        return Results.Ok(new { id = setup.Id });
    }

    // a job that reimages with this setup, or one that shares a block with it, runs these steps too
    private static IResult? RefuseForJobs(ImagingSetupForm form, HttpContext context, SetupStore store, Jobs jobs)
    {
        var blocks = (form.Blocks ?? []).Select(block => block.Id).Where(id => !string.IsNullOrEmpty(id)).ToList();
        var changed = store.All()
            .Where(setup => setup.Id == form.Id || setup.Blocks.Any(blocks.Contains))
            .Select(setup => setup.Id)
            .ToList();
        var needs = JobPermissions.NeedsOf(context, Imaging.StepsOf(form));

        var outOfReach = jobs.All()
            .Where(job => job.Steps.Any(step => step.Kind == Jobs.Reimage && changed.Contains(step.Pick!)))
            .FirstOrDefault(job => JobPermissions.WhyNotOn(context, job, needs) is not null);
        return outOfReach is null
            ? null
            : Access.Forbidden($"The job {outOfReach.Name} reimages computers with this setup, and your roles cannot run these steps on all of them.");
    }

    private static IResult Delete(
        string id,
        HttpContext context,
        Imaging imaging,
        Jobs jobs,
        Installs installs,
        Confirmations confirm,
        ActivityLog log)
    {
        if (RefuseChange(context, confirm) is { } refused)
        {
            return refused;
        }
        if (jobs.All().FirstOrDefault(job => job.Steps.Any(step => step.Kind == Jobs.Reimage && step.Pick == id)) is { } user)
        {
            return Bad($"The job {user.Name} reimages computers with this setup. Change or delete the job first.");
        }
        if (installs.All().FirstOrDefault(install => Installs.Going(install) && install.Setup == id) is { } going)
        {
            return Bad($"Windows is being installed on {going.Computer} with this setup. Wait for it to finish.");
        }

        if (imaging.Delete(id) is not { } deleted)
        {
            return Gone();
        }
        log.Record(context, "clients", "setup.delete", $"Deleted the setup {deleted.Name}", target: deleted.Name);
        return Results.Ok();
    }

    private static IResult DeleteBlock(string id, HttpContext context, Imaging imaging, Confirmations confirm, ActivityLog log)
    {
        if (RefuseChange(context, confirm) is { } refused)
        {
            return refused;
        }

        var (deleted, problem) = imaging.DeleteBlock(id);
        if (deleted is null)
        {
            return Bad(problem);
        }
        log.Record(context, "clients", "setup.block.delete", $"Deleted the block {deleted.Name}", target: deleted.Name);
        return Results.Ok();
    }

    // it runs as a job run, so it's in Activity and waits for restarts
    private static IResult Run(
        string id,
        SetupRunForm form,
        HttpContext context,
        SetupStore store,
        Clients clients,
        JobRunner runner,
        Confirmations confirm)
    {
        if (RefuseChange(context, confirm) is { } refused)
        {
            return refused;
        }
        if (store.Find(id) is not { } setup)
        {
            return Gone();
        }

        var steps = store.Steps(setup);
        if (Refused(context, steps) is { } notAllowed)
        {
            return notAllowed;
        }

        List<Client> computers = [.. (form.Clients ?? [])
            .Distinct()
            .Select(clients.Find)
            .OfType<Client>()
            .Where(computer => computer.Approved is not null)];
        if (computers.Count == 0)
        {
            return Bad("Select at least one approved computer.");
        }
        if (!computers.All(computer => DeviceGroups.Sees(context, computer)))
        {
            return DeviceGroups.Gone();
        }

        var needs = JobPermissions.NeedsOf(context, steps);
        var outOfReach = computers.Where(computer => !Reaches(context, needs, computer)).ToList();
        if (outOfReach.Count > 0)
        {
            return Access.Forbidden(DeviceGroups.Why(context, outOfReach));
        }

        if (computers.Count > DevicesApi.Brake && form.Count != computers.Count)
        {
            return Results.BadRequest(new
            {
                error = $"This affects {computers.Count} computers. Type {computers.Count} to confirm.",
                count = computers.Count,
            });
        }

        var wanted = new StepsToRun(Imaging.RunPrefix + setup.Id, $"Set up with {setup.Name}", steps);
        var run = runner.RunSteps(wanted, [.. computers.Select(computer => computer.Id)], ActivityLog.Who(context));
        return Results.Ok(new { run = run.Id, problem = run.Problem });
    }

    /// <summary>null when their roles let them do all of these steps by hand</summary>
    public static IResult? Refused(HttpContext context, IEnumerable<JobPart> steps)
    {
        return JobPermissions.NeedsOf(context, steps).TrueForAll(need => DeviceAccess.Allows(context, need))
            ? null
            : Access.Forbidden("You do not have permission to run one of these steps, so you cannot add it to a setup or run the setup.");
    }

    /// <summary>whether they may do all of this by hand on this one computer</summary>
    internal static bool Reaches(HttpContext context, IEnumerable<string> needs, Client computer)
    {
        var services = context.RequestServices;
        var roles = services.GetRequiredService<Roles>();
        var scripts = services.GetRequiredService<DeviceScripts>();
        var who = Who.Of(context.User);
        if (roles.IsAdmin(who))
        {
            return true;
        }

        var groups = services.GetRequiredService<DeviceGroups>().Chain(computer);
        return needs.All(need =>
        {
            if (ScriptAccess.NeedOf(need) is not { } scriptId)
            {
                return roles.Works(who, need, groups, DeviceGroups.Needs(need));
            }
            return scripts.Find(scriptId) is not { } script || roles.RunsScript(who, script, groups);
        });
    }

    private static IResult? RefuseChange(HttpContext context, Confirmations confirm) =>
        Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context);

    private static IResult Bad(string? problem) => Results.BadRequest(new { error = problem });

    private static IResult Gone() => Results.NotFound(new { error = "That setup no longer exists." });
}

public sealed record SetupRunForm(List<string>? Clients, int? Count);
