namespace RabbidLab.Server;

/// <summary>Imaging: setups made of shared blocks of steps, and running one on computers that have Windows and the Rabbid Lab client. A setup's steps are job steps, so it takes
/// what a job takes: Manage jobs, and the right to do each step by hand on every computer it runs on. Saving or running one takes Confirm it's you.</summary>
public static class ImagingApi
{
    public static void MapImagingApi(this WebApplication app)
    {
        // Every setup and block, with each step in words and how long it may run, which setups use each block, and how each setup's last run went.
        app.MapGet("/api/imaging", (HttpContext context, SetupStore store, Images images, Jobs jobs, JobHistory history) =>
        {
            if (!Access.Can(context, Permissions.JobsView) && !Access.Can(context, Permissions.JobsManage))
            {
                return Access.NotAllowed();
            }
            var setups = store.All();
            return Results.Ok(new
            {
                canManage = Access.Can(context, Permissions.JobsManage),
                setups = setups.Select(s =>
                {
                    var (last, going) = history.Latest(Imaging.RunPrefix + s.Id);
                    return new
                    {
                        id = s.Id, name = s.Name, about = s.About, image = s.Image, blocks = s.Blocks, by = s.By, changed = s.Changed, steps = store.Steps(s).Count,
                        last = Brief(last), going = Brief(going),
                    };
                }),
                images = images.All().Select(i => new { id = i.Id, name = i.Name, os = i.Os, size = i.Size }),
                blocks = store.Blocks().Select(b => new
                {
                    id = b.Id, name = b.Name, by = b.By, changed = b.Changed,
                    steps = b.Steps.Select(p => new { kind = p.Kind, pick = p.Pick, set = p.Set, title = jobs.Title(p) }),
                    used = setups.Where(s => s.Blocks.Contains(b.Id)).Select(s => s.Name),
                }),
            });
        });

        // Adds or changes a setup and its blocks. Changing a block that other setups use changes them too, so it takes the right to do its steps as well.
        app.MapPost("/api/imaging/setups", (ImagingSetupForm form, HttpContext context, Imaging imaging, SetupStore store, Jobs jobs, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (!string.IsNullOrEmpty(form.Id) && store.Find(form.Id) is { } old && Refused(context, store.Steps(old)) is { } above)
            {
                return above;
            }
            if (Refused(context, Imaging.StepsOf(form)) is { } notAllowed)
            {
                return notAllowed;
            }
            // A job that reimages with this setup, or with one that shares a block, runs these steps on its own computers.
            var blocks = (form.Blocks ?? []).Select(b => b.Id).Where(b => !string.IsNullOrEmpty(b)).ToList();
            var setups = store.All().Where(s => s.Id == form.Id || s.Blocks.Any(blocks.Contains)).Select(s => s.Id).ToList();
            var needs = JobsApi.NeedsOf(context, Imaging.StepsOf(form));
            if (jobs.All().FirstOrDefault(j => j.Steps.Any(s => s.Kind == Jobs.Reimage && setups.Contains(s.Pick!)) && JobsApi.WhyNotOn(context, jobs, j, needs) is not null) is { } theirs)
            {
                return Results.Json(new { error = $"The job {theirs.Name} reimages computers with this setup, and your roles cannot run these steps on all of them." }, statusCode: StatusCodes.Status403Forbidden);
            }
            var (setup, problem) = imaging.Save(form, ActivityLog.Who(context));
            if (setup is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            var names = string.Join(", then ", (form.Blocks ?? []).Select(b => b.Name?.Trim()));
            log.Record(context, "clients", "setup.save", $"{(string.IsNullOrEmpty(form.Id) ? "Added" : "Changed")} the setup {setup.Name}", "ok", $"Blocks: {names}.");
            return Results.Ok(new { id = setup.Id });
        });

        app.MapPost("/api/imaging/setups/{id}/delete", (string id, HttpContext context, Imaging imaging, Jobs jobs, Installs installs, JobHistory history, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (jobs.All().FirstOrDefault(j => j.Steps.Any(s => s.Kind == Jobs.Reimage && s.Pick == id)) is { } user)
            {
                return Results.BadRequest(new { error = $"The job {user.Name} reimages computers with this setup. Change or delete the job first." });
            }
            if (installs.All().FirstOrDefault(i => Installs.Going(i) && i.Setup == id) is { } going)
            {
                return Results.BadRequest(new { error = $"Windows is being installed on {going.Computer} with this setup. Wait for it to finish." });
            }
            if (imaging.Delete(id) is not { } gone)
            {
                return Results.NotFound(new { error = "That setup no longer exists." });
            }
            history.Forget(Imaging.RunPrefix + id);
            log.Record(context, "clients", "setup.delete", $"Deleted the setup {gone.Name}");
            return Results.Ok();
        });

        app.MapPost("/api/imaging/blocks/{id}/delete", (string id, HttpContext context, Imaging imaging, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            var (gone, problem) = imaging.DeleteBlock(id);
            if (gone is null)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "setup.block.delete", $"Deleted the block {gone.Name}");
            return Results.Ok();
        });

        // Runs a setup on computers, now, as a job run: under Run history, with the steps after a restart waiting for it.
        app.MapPost("/api/imaging/setups/{id}/run", (string id, SetupRunForm form, HttpContext context, SetupStore store, Clients clients, JobRunner runner, Confirmations confirm) =>
        {
            if ((Access.RefuseUnless(context, Permissions.JobsManage) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (store.Find(id) is not { } setup)
            {
                return Results.NotFound(new { error = "That setup no longer exists." });
            }
            var steps = store.Steps(setup);
            if (Refused(context, steps) is { } notAllowed)
            {
                return notAllowed;
            }
            List<Client> on = [.. (form.Clients ?? []).Distinct().Select(clients.Find).OfType<Client>().Where(c => c.Approved is not null)];
            if (on.Count == 0)
            {
                return Results.BadRequest(new { error = "Select at least one approved computer." });
            }
            if (on.FirstOrDefault(c => !DeviceGroups.Sees(context, c)) is not null)
            {
                return DeviceGroups.Gone();
            }
            var needs = JobsApi.NeedsOf(context, steps);
            if (on.Where(c => !Reaches(context, needs, c)).ToList() is { Count: > 0 } no)
            {
                return Results.Json(new { error = DeviceGroups.Why(context, no) }, statusCode: StatusCodes.Status403Forbidden);
            }
            if (on.Count > DevicesApi.Brake && form.Count != on.Count)
            {
                return Results.BadRequest(new { error = $"This affects {on.Count} computers. Type {on.Count} to confirm.", count = on.Count });
            }
            var (run, problem) = runner.RunSteps(Imaging.RunPrefix + setup.Id, $"Set up with {setup.Name}", steps, [.. on.Select(c => c.Id)], ActivityLog.Who(context));
            return run is null ? Results.BadRequest(new { error = problem }) : Results.Ok(new { run = run.Id, problem = run.Problem });
        });
    }

    // Why someone can't save or run these steps: one their roles don't allow them to do by hand. Null when they can.
    public static IResult? Refused(HttpContext context, IEnumerable<JobPart> steps) =>
        JobsApi.NeedsOf(context, steps).Any(p => !DevicesApi.Allows(context, p))
            ? Results.Json(new { error = "You do not have permission to run one of these steps, so you cannot add it to a setup or run the setup." }, statusCode: StatusCodes.Status403Forbidden)
            : null;

    // Whether someone's roles let them do every one of these by hand on this computer: a permission in its group, or a library script they run there.
    internal static bool Reaches(HttpContext context, IEnumerable<string> needs, Client c)
    {
        var (groups, roles, scripts, who) = (context.RequestServices.GetRequiredService<DeviceGroups>(), context.RequestServices.GetRequiredService<Roles>(),
            context.RequestServices.GetRequiredService<DeviceScripts>(), Who.Of(context.User));
        var chain = groups.Chain(c);
        return roles.IsAdmin(who) || needs.All(need => ScriptAccess.NeedOf(need) is not { } script ? roles.Works(who, need, chain, DeviceGroups.Needs(need))
            : scripts.Find(script) is not { } s || roles.RunsScript(who, s, chain));
    }

    private static object? Brief(JobRun? run) => run is null ? null
        : new { id = run.Id, state = run.State, started = run.Started, finished = run.Finished, problem = run.Problem, of = run.Of, by = run.By };
}

public sealed record SetupRunForm(List<string>? Clients, int? Count);
