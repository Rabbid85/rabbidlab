using RabbidLab.Shared;

namespace RabbidLab.Server;

public sealed record PersonLookForm(string? Flow, string? Job, string? Plan, List<string>? Users);

/// <summary>running jobs and workflows on people, and changing what's still to come</summary>
public static class PeopleRunsApi
{
    private const string Over = "This has already run or was cancelled.";
    private const string NotLater = "Pick a time later than now.";

    public static void MapPeopleRunsApi(this WebApplication app)
    {
        app.MapPost("/api/people/look", Look);
        app.MapPost("/api/people/run", Run);
        app.MapPost("/api/people/plans/{id}", Edit);
        app.MapPost("/api/people/plans/{id}/run", RunNext);
        app.MapPost("/api/people/plans/{id}/cancel", Cancel);
        app.MapPost("/api/people/plans/{id}/resolve", Resolve);
        app.MapGet("/api/people/leaving", ListLeaving);
        app.MapGet("/api/people/leaving/{username}", LeavingOf);
    }

    // everything the run window shows
    private static Task<IResult> Look(
        PersonLookForm form,
        HttpContext context,
        PersonJobs store,
        PersonPlans plans,
        PersonPlanView view,
        PlanTimes times,
        IDirectoryTools tools,
        IOffboardDirectory directory,
        Clients clients,
        Channels channels) =>
        UsersApi.Try(context, Permissions.AdView, async () =>
        {
            var stop = context.RequestAborted;
            var access = new PeopleAccess(context);
            var plan = string.IsNullOrEmpty(form.Plan) ? null : Seen(plans, access, form.Plan);
            var source = plan is null ? PersonRunSource.Of(store, form.Flow, form.Job) : null;
            var stages = plan?.Stages ?? source!.Stages;
            var kinds = stages.SelectMany(stage => stage.Steps).Select(step => step.Kind).ToHashSet();

            List<object> people = [];
            foreach (var username in PersonRunForms.Users(plan?.User is { } planned ? [planned] : form.Users))
            {
                var user = await tools.User(username, stop);
                var signedIn = clients.SignedIn(user.Username).Where(client => DeviceGroups.Sees(context, client));
                people.Add(new
                {
                    username = user.Username,
                    name = user.Name ?? user.Username,
                    dn = user.Dn,
                    where = user.Where,
                    manager = user.Manager,
                    managerDn = user.ManagerDn,
                    groups = user.Groups,
                    home = user.More?.HomeFolder,
                    reports = kinds.Contains("reports") ? await directory.Reports(user.Dn, stop) : [],
                    computers = kinds.Contains("computers") ? await directory.ManagedComputers(user.Dn, stop) : [],
                    signedIn = signedIn.Select(client => client.Computer),
                });
            }

            // what's in Settings wins over what was used last
            var settings = tools.State();
            var (lastOu, lastShare) = plans.Used();
            var isLeaving = plan?.Leaving ?? source!.When == PersonJobs.Last;
            var leaverOu = isLeaving ? Words.Blank(settings?.LeaverOu) : null;

            return Results.Ok(new
            {
                people,
                fields = source?.Fields ?? [],
                stages = source?.Stages.Select(stage => new
                {
                    name = stage.Name,
                    days = stage.Days,
                    steps = stage.Steps.Select(step => new { kind = step.Kind, values = step.Values }),
                }),
                plan = plan is null ? null : view.Full(plan, access.CanChange(plan)),
                exchange = kinds.Contains("hide") && await directory.HasExchange(stop),
                mail = channels.CanEmail,
                moveTo = leaverOu ?? lastOu,
                archiveTo = Words.Blank(settings?.ArchiveShare) ?? lastShare,
                joins = (settings?.NewUserGroups ?? []).Select(group => group.Name),
                now = times.ForBox(times.Now),
                zone = times.ZoneName,
                startedBy = ActivityLog.Who(context),
            });
        }, change: false);

    private static Task<IResult> Run(
        PersonRunForm form,
        HttpContext context,
        PersonJobs store,
        PersonPlans plans,
        PersonPlanRunner runner,
        PersonPlanView view,
        PlanTimes times,
        IDirectoryTools tools,
        ActivityLog log) =>
        UsersApi.Try(context, Permissions.AdView, async () =>
        {
            var source = PersonRunSource.Of(store, form.Flow, form.Job);
            var start = times.Read(form.When) ?? throw new ToolProblem(NotLater);
            var values = PersonRunForms.Values(source.Fields, form.Values);
            var stages = source.Stages;
            PersonRunForms.SetDays(stages, form.Days, start, times);
            PersonRunForms.ChangeSteps(stages, form.Changes);
            PersonRunForms.CheckReady(stages);

            var access = new PeopleAccess(context);
            var steps = stages.SelectMany(stage => stage.ActiveSteps).ToList();
            if (access.Refuse(steps, source.When == PersonJobs.Last, []) is { } refused)
            {
                return refused;
            }

            var by = PlanWho.Of(Who.Of(context.User), ActivityLog.Who(context));
            PersonPlan PlanFor(AdUser? user) => new()
            {
                Flow = source.Flow,
                FlowName = source.Name,
                When = source.When,
                User = user?.Username,
                Name = user is null ? NewUserName(stages[0], values) : user.Name ?? user.Username,
                Dn = user?.Dn,
                Sid = user?.More?.Sid,
                Values = new(values),
                Day = start,
                By = by,
                Stages = JsonStyle.Copy(stages),
            };

            List<PersonPlan> wanted;
            if (PersonSteps.Makes(stages[0].Steps))
            {
                wanted = [PlanFor(null)];
            }
            else
            {
                var users = await ReadUsers(form.Users, tools, context.RequestAborted);
                if (access.Refuse(steps, false, [.. users.Select(user => (user.Username, user.Dn))]) is { } outside)
                {
                    return outside;
                }
                wanted = [.. users.Select(PlanFor)];
            }

            var added = plans.Add(wanted);
            foreach (var plan in added)
            {
                var first = plan.Stages[0];
                var runsNow = PlanTimes.IsNow(form.When) && first.Days == 0;
                var what = PlanTimes.IsNow(form.When) ? "Started" : "Scheduled";
                var detail = $"{first.Name} runs {(runsNow ? "now" : times.Long(first.At))}.";
                log.Record(
                    context,
                    "users",
                    "ad.workflow.plan",
                    $"{what} {source.Name} for {plan.UserOrName}",
                    detail: detail,
                    target: plan.Name);

                if (runsNow)
                {
                    // closing the page doesn't stop it halfway
                    await runner.Run(plan.Id, RunnerOf(context), CancellationToken.None);
                }
            }
            return Results.Ok(new { plans = added.Select(plan => view.Full(plans.Find(plan.Id)!, true)) });
        });

    private static async Task<List<AdUser>> ReadUsers(List<string>? typed, IDirectoryTools tools, CancellationToken stop)
    {
        var names = PersonRunForms.Users(typed);
        if (names.Count == 0)
        {
            throw new ToolProblem("Select the user to run it on.");
        }

        List<AdUser> users = [];
        foreach (var name in names)
        {
            users.Add(await tools.User(name, stop));
        }
        return users;
    }

    private static string NewUserName(PlanStage stage, Dictionary<string, string> values) =>
        PersonSteps.Fill(stage.Steps[0].Values.GetValueOrDefault("name"), values);

    private static PlanRunner RunnerOf(HttpContext context) =>
        new(Who.Of(context.User), ActivityLog.Who(context), ActivityLog.Address(context));

    private static Task<IResult> Edit(
        string id,
        PersonRunForm form,
        HttpContext context,
        PersonPlans plans,
        PersonPlanView view,
        PlanTimes times,
        ActivityLog log) =>
        UsersApi.Try(context, Permissions.AdView, () =>
        {
            var access = new PeopleAccess(context);
            var plan = Changeable(plans, access, id);
            var left = plan.Stages.FindAll(stage => stage.IsWaiting);
            if (left.Count == 0)
            {
                throw new ToolProblem("Nothing is left to change. What ran stays as it is.", StatusCodes.Status409Conflict);
            }

            // once the first job ran, the day it counts from stays. The same time as before is fine too
            var hasStarted = plan.Stages[0].State != PersonPlans.Scheduled;
            if (!hasStarted && form.When != times.ForBox(plan.Day))
            {
                plan.Day = times.Read(form.When) ?? throw new ToolProblem(NotLater);
            }

            PersonRunForms.SetDays(plan.Stages, form.Days, plan.Day, times);
            PersonRunForms.ChangeSteps(plan.Stages, form.Changes);
            PersonRunForms.CheckReady(left);
            if (access.Refuse(left.SelectMany(stage => stage.ActiveSteps), plan.Leaving, PersonOf(plan)) is { } refused)
            {
                return Task.FromResult(refused);
            }

            plan.By = PlanWho.Of(Who.Of(context.User), ActivityLog.Who(context));
            if (!plans.Edit(plan))
            {
                throw new ToolProblem(
                    "Part of it started running in the meantime. Open it again to change what is left.",
                    StatusCodes.Status409Conflict);
            }

            var detail = $"{left[0].Name} runs {times.Long(left[0].At)}.";
            log.Record(
                context,
                "users",
                "ad.workflow.plan",
                $"Changed {plan.FlowName} for {plan.UserOrName}",
                detail: detail,
                target: plan.Name);
            return Task.FromResult(Results.Ok(new { plans = new[] { view.Full(plans.Find(id)!, true) } }));
        });

    private static Task<IResult> RunNext(
        string id, HttpContext context, PersonPlans plans, PersonPlanRunner runner, PersonPlanView view) =>
        UsersApi.Try(context, Permissions.AdView, async () =>
        {
            var access = new PeopleAccess(context);
            var plan = Changeable(plans, access, id);
            if (plan.Next() is not { State: not PersonPlans.Running } next)
            {
                throw new ToolProblem(Over, StatusCodes.Status409Conflict);
            }

            if (access.Refuse(next.StepsLeft, plan.Leaving, PersonOf(plan)) is { } refused)
            {
                return refused;
            }

            var ran = await runner.Run(id, RunnerOf(context), CancellationToken.None)
                ?? throw new ToolProblem(Over, StatusCodes.Status409Conflict);
            return Results.Ok(new
            {
                state = ran.State,
                problem = ran.Problem ?? ran.Wrong?.Detail,
                plan = view.Full(plans.Find(id)!, true),
            });
        });

    private static Task<IResult> Cancel(string id, HttpContext context, PersonPlans plans, PersonPlanView view, ActivityLog log) =>
        UsersApi.Try(context, Permissions.AdView, () =>
        {
            var plan = Changeable(plans, new PeopleAccess(context), id);
            var cancelled = plans.Cancel(id);
            if (cancelled == 0)
            {
                throw new ToolProblem(Over, StatusCodes.Status409Conflict);
            }

            var what = plan.Stages.Count > cancelled ? $"the rest of {plan.FlowName}" : plan.FlowName;
            var detail = $"{PlainText.Count(cancelled, "job", "jobs")} will not run";
            log.Record(
                context,
                "users",
                "ad.workflow.cancel",
                $"Cancelled {what} for {plan.UserOrName}",
                detail: detail,
                target: plan.Name);
            return Task.FromResult(Results.Ok(new { cancelled, plan = view.Full(plans.Find(id)!, true) }));
        });

    private static Task<IResult> Resolve(string id, HttpContext context, PersonPlans plans, PersonPlanView view, ActivityLog log) =>
        UsersApi.Try(context, Permissions.AdView, () =>
        {
            var plan = Changeable(plans, new PeopleAccess(context), id);
            var stage = plans.Resolve(id, ActivityLog.Who(context))
                ?? throw new ToolProblem("This is no longer waiting for anyone.", StatusCodes.Status409Conflict);
            log.Record(
                context,
                "users",
                "ad.workflow.resolve",
                $"Marked {stage.Name} for {plan.UserOrName} as resolved",
                target: plan.Name);
            return Task.FromResult(Results.Ok(new { plan = view.Full(plans.Find(id)!, true) }));
        });

    // the Offboarding column in Users
    private static IResult ListLeaving(HttpContext context, PersonPlans plans, PersonPlanView view)
    {
        if (!Access.Can(context, Permissions.AdView))
        {
            return Access.NotAllowed();
        }

        var access = new PeopleAccess(context);
        var newest = plans.All()
            .Where(plan => plan is { Leaving: true, User: not null } && access.Sees(plan))
            .GroupBy(plan => plan.User, StringComparer.OrdinalIgnoreCase)
            .Select(ofUser => ofUser.Last());
        return Results.Ok(newest.Select(view.Brief));
    }

    private static IResult LeavingOf(string username, HttpContext context, PersonPlans plans, PersonPlanView view)
    {
        if (!Access.Can(context, Permissions.AdView))
        {
            return Access.NotAllowed();
        }

        var access = new PeopleAccess(context);
        var plan = plans.Leaving(username);
        return Results.Ok(new
        {
            plan = plan is not null && access.Sees(plan) ? view.Full(plan, access.CanChange(plan)) : null,
        });
    }

    private static PersonPlan Seen(PersonPlans plans, PeopleAccess access, string id) =>
        plans.Find(id) is { } plan && access.Sees(plan)
            ? plan
            : throw new ToolProblem("This is no longer in Activity.", StatusCodes.Status404NotFound);

    private static PersonPlan Changeable(PersonPlans plans, PeopleAccess access, string id)
    {
        var plan = Seen(plans, access, id);
        return access.CanChange(plan)
            ? plan
            : throw new ToolProblem(
                $"Access denied. Only {plan.By.Name}, or someone with the "
                    + $"{Permissions.NameOf(Permissions.AdWorkflows)} permission, can change this.",
                StatusCodes.Status403Forbidden);
    }

    // nobody yet when the job makes the user
    private static List<(string User, string Dn)> PersonOf(PersonPlan plan) =>
        plan is { User: { } user, Dn: { } dn } ? [(user, dn)] : [];
}
