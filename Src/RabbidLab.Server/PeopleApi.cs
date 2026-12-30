namespace RabbidLab.Server;

public sealed record FlowOnForm(bool On);

/// <summary>jobs and workflows for people. PeopleRunsApi runs them</summary>
public static class PeopleApi
{
    private const int RunsShown = 20;

    public static void MapPeopleApi(this WebApplication app)
    {
        app.MapGet("/api/people", List);
        app.MapGet("/api/people/jobs/{id}/runs", RunsOfJob);
        app.MapGet("/api/people/flows/{id}/runs", RunsOfFlow);
        app.MapPost("/api/people/jobs", SaveJob);
        app.MapPost("/api/people/jobs/{id}/delete", DeleteJob);
        app.MapPost("/api/people/flows", SaveFlow);
        app.MapPost("/api/people/flows/{id}/on", EnableFlow);
        app.MapPost("/api/people/flows/{id}/delete", DeleteFlow);
        app.MapPeopleRunsApi();
    }

    private static IResult List(HttpContext context, PersonJobs store, PersonPlans plans)
    {
        if (!Access.Can(context, Permissions.AdView))
        {
            return Access.NotAllowed();
        }

        var jobs = store.Jobs();
        var flows = store.Flows();
        var seen = plans.All().FindAll(new PeopleAccess(context).Sees);

        return Results.Ok(new
        {
            jobs = jobs.Select(job => JobRow(job, flows, seen)),
            flows = flows.Select(flow => FlowRow(flow, jobs, seen)),
            kinds = PersonSteps.All.Select(kind => new
            {
                key = kind.Key,
                group = kind.Group,
                label = kind.Label,
                values = kind.Values,
            }),
            known = PersonSteps.Known,
        });
    }

    private static object JobRow(PersonJob job, List<PersonFlow> flows, List<PersonPlan> plans)
    {
        var usedBy = flows.Where(flow => flow.Jobs.Exists(flowJob => flowJob.Job == job.Id));
        var stages = plans.SelectMany(plan => plan.Stages).Where(stage => stage.Job == job.Id && stage.State == PersonPlans.Scheduled);
        return new
        {
            id = job.Id,
            name = job.Name,
            about = job.About,
            fields = job.Fields,
            goon = job.Goon,
            by = job.By,
            changed = job.Changed,
            makes = PersonSteps.Makes(job.Steps),
            steps = job.Steps.Select(step => new
            {
                kind = step.Kind,
                values = step.Values,
                label = PersonSteps.Of(step.Kind).Label,
                sentence = PersonSteps.Sentence(step),
            }),
            workflows = usedBy.Select(flow => new { id = flow.Id, name = flow.Name, when = flow.When }),
            last = LastRun(plans, stage => stage.Job == job.Id),
            next = stages.Min(stage => (DateTime?) stage.At),
        };
    }

    private static object FlowRow(PersonFlow flow, List<PersonJob> jobs, List<PersonPlan> plans)
    {
        object FlowJobRow(PersonFlowJob flowJob)
        {
            var job = jobs.Find(job => job.Id == flowJob.Job);
            return new
            {
                id = flowJob.Job,
                days = flowJob.Days,
                name = job?.Name,
                steps = job?.Steps.Select(step => PersonSteps.Of(step.Kind).Label) ?? [],
            };
        }

        return new
        {
            id = flow.Id,
            name = flow.Name,
            about = flow.About,
            on = flow.On,
            when = flow.When,
            by = flow.By,
            changed = flow.Changed,
            last = LastRun(plans.Where(plan => plan.Flow == flow.Id), _ => true),
            jobs = flow.Jobs.Select(FlowJobRow),
        };
    }

    private static object? LastRun(IEnumerable<PersonPlan> plans, Func<PlanStage, bool> isOurs)
    {
        var runs = plans
            .SelectMany(plan => plan.Stages.Where(isOurs).Select(stage => (Plan: plan, Stage: stage)))
            .Where(run => run.Stage.Ran is not null)
            .OrderByDescending(run => run.Stage.Ran)
            .ToList();
        if (runs.Count == 0)
        {
            return null;
        }

        var (plan, stage) = runs[0];
        return new
        {
            at = stage.Ran,
            state = stage.State,
            name = plan.Name,
            problem = stage.State == PersonPlans.Failed && stage.Resolved is null ? stage.Problem ?? stage.Wrong?.Detail : null,
        };
    }

    private static IResult RunsOfJob(string id, HttpContext context, PersonPlans plans, PersonPlanView view) =>
        Runs(context, plans, view, plan => plan.Stages.Exists(stage => stage.Job == id));

    private static IResult RunsOfFlow(string id, HttpContext context, PersonPlans plans, PersonPlanView view) =>
        Runs(context, plans, view, plan => plan.Flow == id);

    private static IResult Runs(HttpContext context, PersonPlans plans, PersonPlanView view, Func<PersonPlan, bool> isOurs)
    {
        if (!Access.Can(context, Permissions.AdView))
        {
            return Access.NotAllowed();
        }

        var access = new PeopleAccess(context);
        var newest = plans.All().Where(plan => isOurs(plan) && access.Sees(plan)).Reverse().Take(RunsShown);
        return Results.Ok(newest.Select(plan => view.Full(plan, access.CanChange(plan))));
    }

    private static IResult SaveJob(PersonJobForm form, HttpContext context, PersonJobs store, ActivityLog log) =>
        Change(context, () => store.SaveJob(form, ActivityLog.Who(context)), job =>
        {
            var what = string.IsNullOrEmpty(form.Id) ? "Added" : "Changed";
            log.Record(context, "users", "ad.job.save", $"{what} the job {job.Name}", target: job.Name);
            return new { id = job.Id };
        });

    private static IResult DeleteJob(string id, HttpContext context, PersonJobs store, ActivityLog log) =>
        Change(context, () => store.DeleteJob(id), job =>
        {
            log.Record(context, "users", "ad.job.delete", $"Deleted the job {job.Name}", target: job.Name);
            return new { };
        });

    private static IResult SaveFlow(PersonFlowForm form, HttpContext context, PersonJobs store, ActivityLog log) =>
        Change(context, () => store.SaveFlow(form, ActivityLog.Who(context)), flow =>
        {
            var (action, what) = string.IsNullOrEmpty(form.Id) ? ("ad.workflow.create", "Created") : ("ad.workflow.edit", "Edited");
            log.Record(context, "users", action, $"{what} the workflow {flow.Name}", target: flow.Name);
            return new { id = flow.Id };
        });

    private static IResult EnableFlow(string id, FlowOnForm form, HttpContext context, PersonJobs store, ActivityLog log) =>
        Change(context, () => store.TurnOn(id, form.On), flow =>
        {
            log.Record(
                context,
                "users",
                "ad.workflow.edit",
                $"{(form.On ? "Enabled" : "Disabled")} the workflow {flow.Name}",
                target: flow.Name);
            return new { };
        });

    private static IResult DeleteFlow(string id, HttpContext context, PersonJobs store, ActivityLog log) =>
        Change(context, () => store.DeleteFlow(id), flow =>
        {
            log.Record(context, "users", "ad.workflow.delete", $"Deleted the workflow {flow.Name}", target: flow.Name);
            return new { };
        });

    private static IResult Change<T>(HttpContext context, Func<(T? Saved, string? Problem)> change, Func<T, object> answer) where T : class
    {
        if (Access.RefuseUnless(context, Permissions.AdWorkflows) is { } refused)
        {
            return refused;
        }

        var (saved, problem) = change();
        return saved is null ? Results.BadRequest(new { error = problem }) : Results.Ok(answer(saved));
    }
}
