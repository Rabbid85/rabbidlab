namespace RabbidLab.Server;

/// <summary>From is the policy to copy</summary>
public sealed record PolicyNewForm(string? Name, string? From);

/// <summary>what's left out stays as it is. Runs goes with Workflow</summary>
public sealed record PolicyForm(
    string? Name = null,
    string? Watch = null,
    int? Offline = null,
    bool? Help = null,
    string? Pictures = null,
    int? Unlock = null,
    string? Workflow = null,
    bool? Runs = null);

/// <summary>no Policy means none of its own</summary>
public sealed record PolicyUseForm(string? Group, string? Policy);

/// <summary>device policies, and which one a group uses</summary>
public static class PoliciesApi
{
    public static void MapPoliciesApi(this WebApplication app)
    {
        app.MapGet("/api/devices/policies", List);
        app.MapPost("/api/devices/policies", Create);
        app.MapPost("/api/devices/policies/use", Use);
        app.MapPost("/api/devices/policies/{id}", Change);
        app.MapPost("/api/devices/policies/{id}/delete", Delete);
    }

    // people who can see roles get every policy's name, they set levels for them
    private static IResult List(
        HttpContext context,
        DevicePolicies policies,
        DeviceGroups groups,
        Clients clients,
        Roles roles,
        Workflows workflows,
        Jobs jobs,
        Alerts alerts,
        Channels channels)
    {
        var canSeeRoles = Access.Can(context, Permissions.AccessView);
        var canSeeDevices = Access.Can(context, Permissions.SeatsView);
        if (!canSeeDevices && !canSeeRoles)
        {
            return Access.NotAllowed();
        }

        var who = Who.Of(context.User);
        var allGroups = groups.All();
        var given = policies.Uses();
        var gets = allGroups.ToDictionary(g => g.Id, g => policies.Of(g.Id)?.Id);
        var computers = clients.All().Where(c => DeviceGroups.Sees(context, c)).ToList();
        var perPolicy = computers.CountBy(c => policies.For(c).Id).ToDictionary();
        var perGroup = computers.CountBy(groups.Of).ToDictionary();

        var visible = policies.All()
            .Select(policy => (Policy: policy, Level: roles.PolicyBest(who, policy.Id)))
            .Where(x => x.Level > DevicePolicies.None || canSeeRoles)
            .ToList();
        var rows = visible.Select(x =>
        {
            var policy = x.Policy;
            if (x.Level == DevicePolicies.None)
            {
                return (object) new { id = policy.Id, name = policy.Name, mine = x.Level };
            }

            return new
            {
                id = policy.Id,
                name = policy.Name,
                mine = x.Level,
                watch = policy.Watch,
                offline = policy.Offline,
                help = policy.Help,
                pictures = policy.Pictures,
                unlock = policy.Unlock,
                off = policy.NoWorkflows,
                by = policy.By,
                changed = policy.Changed,
                computers = perPolicy.GetValueOrDefault(policy.Id),
                groups = allGroups.Where(g => given.GetValueOrDefault(g.Id) == policy.Id).Select(g => g.Id),
                reach = allGroups.Where(g => gets[g.Id] == policy.Id).Select(g => g.Id),
            };
        });

        var offlineAlert = alerts.Rule("seat.offline");
        var seesNone = visible.All(x => x.Level == DevicePolicies.None);
        return Results.Ok(new
        {
            levels = DevicePolicies.LevelNames,
            canMake = canSeeDevices && roles.PolicyNew(who) >= DevicePolicies.Edit,
            alert = new { on = offlineAlert.On, to = channels.NamesOf(offlineAlert.To) },
            policies = rows,
            groups = allGroups.Select(g => new
            {
                id = g.Id,
                name = g.Name,
                parent = g.Parent,
                computers = perGroup.GetValueOrDefault(g.Id),
                policy = given.GetValueOrDefault(g.Id),
                gets = gets[g.Id],
            }),
            workflows = seesNone ? null : workflows.All().Select(workflow => new
            {
                id = workflow.Id,
                name = workflow.Name,
                on = workflow.On,
                when = workflow.When,
                below = workflow.Below,
                jobs = workflows.JobNames(workflow.Steps),
                where = jobs.Where(workflow),
                groups = RunsOn.Everywhere(workflow) ? null : jobs.Reaches(workflow), // null is every group
            }),
        });
    }

    private static IResult Create(PolicyNewForm form, HttpContext context, DevicePolicies policies, Roles roles, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsView) is { } refused)
        {
            return refused;
        }

        if (roles.PolicyNew(Who.Of(context.User)) < DevicePolicies.Edit)
        {
            return Access.Forbidden("Your roles cannot make device policies. That takes View and edit for new policies.");
        }

        if (form.From is null || DevicePolicies.Level(context, form.From) < DevicePolicies.View)
        {
            return BadRequest("The policy to copy no longer exists.");
        }

        var (policy, problem) = policies.Create(form.Name, form.From, ActivityLog.Who(context));
        if (policy is null)
        {
            return BadRequest(problem);
        }

        var detail = $"A copy of {policies.Find(form.From)?.Name}. No group uses it yet.";
        log.Record(context, "clients", "policy.add", $"Made the device policy {policy.Name}", "ok", detail, target: policy.Name);
        return Results.Ok(new { id = policy.Id });
    }

    private static IResult Change(
        string id,
        PolicyForm form,
        HttpContext context,
        DevicePolicies policies,
        Workflows workflows,
        Clients clients,
        Confirmations confirm,
        ActivityLog log)
    {
        if (RefuseLevel(context, policies, id, DevicePolicies.Edit) is { } refused)
        {
            return refused;
        }

        var before = policies.Find(id)!;
        if (RefuseWatch(context, form, before, confirm) is { } watchRefused)
        {
            return watchRefused;
        }

        var workflow = form.Workflow is null ? null : workflows.Find(form.Workflow);
        if (form.Workflow is not null && RefuseWorkflow(context, form, before, workflow) is { } workflowRefused)
        {
            return workflowRefused;
        }

        var (after, problem) = policies.Change(id, policy => Apply(policy, form), ActivityLog.Who(context));
        if (after is null)
        {
            return problem == DevicePolicies.Gone ? NotThere() : BadRequest(problem);
        }

        if (before.Name != after.Name)
        {
            log.Record(context, "clients", "policy.rename", $"Renamed the device policy {before.Name} to {after.Name}", target: after.Name);
        }

        var changes = Changes(before, after, workflow);
        if (changes.Count > 0)
        {
            log.Record(
                context,
                "clients",
                "policy.change",
                $"Changed the device policy {after.Name}",
                "ok",
                string.Join(" ", changes),
                target: after.Name);
        }
        clients.UnlockAfterDays = policies.LongestLock();
        return Results.Ok();
    }

    private static IResult Delete(string id, HttpContext context, DevicePolicies policies, Roles roles, ActivityLog log)
    {
        if (RefuseLevel(context, policies, id, DevicePolicies.Delete) is { } refused)
        {
            return refused;
        }

        var (policy, problem) = policies.Remove(id);
        if (policy is null)
        {
            return BadRequest(problem);
        }

        roles.ForgetPolicy(id);
        log.Record(context, "clients", "policy.delete", $"Deleted the device policy {policy.Name}", target: policy.Name);
        return Results.Ok();
    }

    // hits every computer in the group at once, so it asks who you are again
    private static IResult Use(
        PolicyUseForm form,
        HttpContext context,
        DevicePolicies policies,
        DeviceGroups groups,
        Clients clients,
        Confirmations confirm,
        ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.SeatsView) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (groups.Find(form.Group) is not { } group)
        {
            return BadRequest("That group no longer exists.");
        }

        var next = string.IsNullOrEmpty(form.Policy) ? null : policies.Find(form.Policy);
        var isMissing = next is null || DevicePolicies.Level(context, next.Id) < DevicePolicies.View;
        if (!string.IsNullOrEmpty(form.Policy) && isMissing)
        {
            return NotThere();
        }

        if (WhyNotUse(context, group, next) is { } notAllowed)
        {
            return Access.Forbidden(notAllowed);
        }

        var before = policies.Of(group.Id);
        if (policies.Use(group.Id, next?.Id) is { } problem)
        {
            return BadRequest(problem);
        }

        clients.UnlockAfterDays = policies.LongestLock();
        RecordUse(context, log, group, before, next);
        return Results.Ok();
    }

    private static void RecordUse(HttpContext context, ActivityLog log, DeviceGroup group, DevicePolicy? before, DevicePolicy? next)
    {
        var detail = before is null ? "Before: what each computer gets by itself." : $"Before: {before.Name}.";
        if (next is not null)
        {
            log.Record(
                context,
                "clients",
                "policy.use",
                $"Gave {group.Name} the device policy {next.Name}",
                "ok",
                detail,
                target: group.Name);
            return;
        }

        var groups = context.RequestServices.GetRequiredService<DeviceGroups>();
        var now = groups.Find(group.Parent) is { } parent
            ? $"It uses the same as {parent.Name} again."
            : "Each computer in it gets the policy of the group it would be in by itself.";
        log.Record(
            context,
            "clients",
            "policy.use",
            $"{group.Name} no longer has a device policy of its own",
            "ok",
            $"{detail} {now}",
            target: group.Name);
    }

    // one they can't see doesn't exist as far as they know
    private static IResult? RefuseLevel(HttpContext context, DevicePolicies policies, string id, int needed)
    {
        if (Access.RefuseUnless(context, Permissions.SeatsView) is { } refused)
        {
            return refused;
        }

        var level = DevicePolicies.Level(context, id);
        if (policies.Find(id) is not { } policy || level < DevicePolicies.View)
        {
            return NotThere();
        }

        if (level >= needed)
        {
            return null;
        }
        return Access.Forbidden(needed == DevicePolicies.Delete
            ? $"Your roles cannot delete {policy.Name}. That takes View, edit and delete."
            : $"Your roles can view {policy.Name} and cannot change it.");
    }

    private static IResult? RefuseWatch(HttpContext context, PolicyForm form, DevicePolicy before, Confirmations confirm)
    {
        if (form.Watch is null || form.Watch == before.Watch)
        {
            return null;
        }

        if (!DevicePolicies.WatchModes.Contains(form.Watch))
        {
            return BadRequest("Watched programs is end, report or off.");
        }

        if (!Access.Can(context, Permissions.SeatsWatch))
        {
            return Access.Forbidden("What a policy does about watched programs is changed by someone whose roles include Change watched programs.");
        }
        return confirm.Refuse(context);
    }

    // ticking one runs it on those computers, so they need to be allowed its steps there
    private static IResult? RefuseWorkflow(HttpContext context, PolicyForm form, DevicePolicy before, Workflow? workflow)
    {
        if (workflow is null || form.Runs is null)
        {
            return BadRequest("That workflow no longer exists.");
        }

        if (!Access.Can(context, Permissions.Workflows))
        {
            return Access.Forbidden("Which workflows a policy runs is changed by someone whose roles include Manage workflows.");
        }

        if (form.Runs == false || !before.NoWorkflows.Contains(workflow.Id))
        {
            return null;
        }

        var services = context.RequestServices;
        var policies = services.GetRequiredService<DevicePolicies>();
        var reached = services.GetRequiredService<DeviceGroups>().All()
            .Select(g => g.Id)
            .Where(id => policies.Among(id).Any(p => p.Id == before.Id))
            .ToList();
        if (!WorkflowsApi.Reaches(context, workflow, reached))
        {
            return Access.Forbidden(
                $"The workflow {workflow.Name} would run on computers where your roles cannot run its steps. Someone whose roles can may tick it.");
        }
        return services.GetRequiredService<Confirmations>().Refuse(context);
    }

    private static string? Apply(DevicePolicy policy, PolicyForm form)
    {
        if (form.Offline is { } minutes && !DevicePolicies.OfflineTimes.Contains(minutes))
        {
            return "Select one of the listed times.";
        }

        if (form.Pictures is not null && !HelpRequests.PictureModes.Contains(form.Pictures))
        {
            return "Pictures of the screens is all, ask or never.";
        }

        if (form.Unlock is < 0 or > DevicePolicies.MostUnlock)
        {
            return "The uninstall lock is released after 1 to 3650 days offline, or never.";
        }

        policy.Name = form.Name ?? policy.Name;
        policy.Watch = form.Watch ?? policy.Watch;
        policy.Offline = form.Offline ?? policy.Offline;
        policy.Help = form.Help ?? policy.Help;
        policy.Pictures = form.Pictures ?? policy.Pictures;
        policy.Unlock = form.Unlock ?? policy.Unlock;
        if (form.Workflow is not null)
        {
            policy.NoWorkflows.Remove(form.Workflow);
        }
        if (form.Workflow is not null && form.Runs == false)
        {
            policy.NoWorkflows.Add(form.Workflow);
        }
        return null;
    }

    private static List<string> Changes(DevicePolicy before, DevicePolicy after, Workflow? workflow)
    {
        var changes = new List<string>();
        if (before.Watch != after.Watch)
        {
            changes.Add($"Watched programs: {DevicePolicies.WatchWords(after.Watch)}.");
        }

        if (before.Offline != after.Offline)
        {
            changes.Add($"Alert when a computer stops checking in: {DevicePolicies.OfflineWords(after.Offline)}.");
        }

        if (before.Help != after.Help)
        {
            changes.Add($"Ask IT for help: {(after.Help ? "shown in the client" : "not shown")}.");
        }

        if (before.Pictures != after.Pictures)
        {
            changes.Add($"Pictures of the screens: {DevicePolicies.PictureWords(after.Pictures)}.");
        }

        if (before.Unlock != after.Unlock)
        {
            changes.Add($"Uninstall lock: {DevicePolicies.UnlockWords(after.Unlock)}.");
        }

        if (workflow is null)
        {
            return changes;
        }

        var ranBefore = !before.NoWorkflows.Contains(workflow.Id);
        var runsNow = !after.NoWorkflows.Contains(workflow.Id);
        if (ranBefore != runsNow)
        {
            changes.Add($"The workflow {workflow.Name} {(runsNow ? "runs" : "no longer runs")} on its computers.");
        }
        return changes;
    }

    // they need Edit on what the group gets and on everything its computers have now
    private static string? WhyNotUse(HttpContext context, DeviceGroup group, DevicePolicy? next)
    {
        var policies = context.RequestServices.GetRequiredService<DevicePolicies>();
        var effects = policies.Would(group.Id, next?.Id);
        var involved = effects.SelectMany(e => e.Before.Concat(e.After)).ToList();
        if (next is not null)
        {
            involved.Add(next);
        }

        foreach (var policy in involved.DistinctBy(p => p.Id))
        {
            var level = DevicePolicies.Level(context, policy.Id);
            if (level == DevicePolicies.None)
            {
                return $"{group.Name} has a policy your roles cannot see, so its policy is not yours to change.";
            }

            if (level < DevicePolicies.Edit)
            {
                return $"Your roles can view {policy.Name} and cannot change it. Giving a group another policy takes View and edit on the one it gets and on the one it has.";
            }
        }
        return effects.Select(effect => WhyNotEffect(context, group, effect)).FirstOrDefault(problem => problem is not null);
    }

    private static string? WhyNotEffect(HttpContext context, DeviceGroup group, PolicyEffect effect)
    {
        var services = context.RequestServices;
        var name = services.GetRequiredService<DeviceGroups>().Find(effect.Group)?.Name ?? group.Name;
        var watchModes = effect.Before.Concat(effect.After).Select(p => p.Watch).Distinct().Count();
        if (watchModes > 1 && !Access.Can(context, Permissions.SeatsWatch))
        {
            return $"This changes what the clients in {name} do about watched programs. That takes Change watched programs.";
        }

        var jobs = services.GetRequiredService<Jobs>();
        foreach (var workflow in services.GetRequiredService<Workflows>().All())
        {
            var isNew = effect.Before.Any(p => p.NoWorkflows.Contains(workflow.Id))
                && effect.After.Any(p => !p.NoWorkflows.Contains(workflow.Id));
            if (isNew && jobs.Reaches(workflow).Contains(effect.Group) && !WorkflowsApi.Reaches(context, workflow, [effect.Group]))
            {
                return $"The workflow {workflow.Name} would start running on computers in {name}, where your roles cannot run its steps.";
            }
        }
        return null;
    }

    private static IResult NotThere() => Results.NotFound(new { error = DevicePolicies.Gone });

    private static IResult BadRequest(string? error) => Results.BadRequest(new { error });
}
