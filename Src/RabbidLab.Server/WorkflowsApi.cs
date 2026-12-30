namespace RabbidLab.Server;

public sealed record WorkflowOnForm(bool On);

/// <summary>workflows for computers. Nobody gets one to run what they couldn't run by hand</summary>
public static class WorkflowsApi
{
    private const string Gone = "That workflow no longer exists.";

    public static void MapWorkflowsApi(this WebApplication app)
    {
        app.MapGet("/api/devices/workflows", List);
        app.MapGet("/api/devices/workflows/catalog", ListChoices);
        app.MapPost("/api/devices/workflows", Save);
        app.MapPost("/api/devices/workflows/{id}/on", Enable);
        app.MapPost("/api/devices/workflows/{id}/run", Run);
        app.MapPost("/api/devices/workflows/{id}/discard", Discard);
        app.MapPost("/api/devices/workflows/{id}/delete", Delete);
    }

    /// <summary>may they do every step of it by hand in these groups</summary>
    public static bool Reaches(HttpContext context, Workflow workflow, IEnumerable<string> groups)
    {
        // a network scan doesn't happen on a computer, so no group decides about it
        var needs = Needs(context, workflow).Append(Permissions.Workflows).Where(need => need != Permissions.NetworkScan);
        var (allowed, everywhere) = DeviceAccess.Works(context, needs);
        return everywhere || groups.All(allowed.Contains);
    }

    private static IResult List(HttpContext context, Workflows workflows, Jobs jobs)
    {
        if (!Access.Can(context, Permissions.Workflows))
        {
            return Access.NotAllowed();
        }

        object JobRow(WorkflowStep step)
        {
            var job = jobs.Find(step.Job);
            return new
            {
                id = step.Job ?? "",
                name = job?.Name,
                steps = job?.Steps.Select(jobs.Title).ToList() ?? [],
            };
        }

        object? DraftRow(Workflow workflow) => workflow.Draft is not { } draft ? null : new
        {
            name = draft.Name,
            about = draft.About,
            when = draft.When,
            below = draft.Below,
            all = RunsOn.Everywhere(draft),
            groups = jobs.GroupsOf(draft).Select(group => group.Id),
            clients = draft.Clients ?? [],
            @if = draft.If,
            ifText = draft.IfText,
            where = jobs.Where(draft),
            jobs = draft.Steps.Select(JobRow),
            reimages = workflows.Reimages(draft.Steps),
            by = draft.By,
            changed = draft.Changed,
            changes = Workflows.Changes(workflow),
        };

        return Results.Ok(workflows.All().Select(workflow => new
        {
            id = workflow.Id,
            name = workflow.Name,
            about = workflow.About,
            on = workflow.On,
            when = workflow.When,
            below = workflow.Below,
            all = RunsOn.Everywhere(workflow),
            groups = jobs.GroupsOf(workflow).Select(group => group.Id),
            clients = workflow.Clients ?? [],
            @if = workflow.If,
            ifText = workflow.IfText,
            where = jobs.Where(workflow),
            jobs = workflow.Steps.Select(JobRow),
            reimages = workflows.Reimages(workflow.Steps),
            by = workflow.By,
            changed = workflow.Changed,
            lastRun = workflow.LastRun,
            lastJobRun = workflow.LastJobRun,
            unpublished = workflow.Unpublished,
            draft = DraftRow(workflow),
        }));
    }

    // what the editor offers, only jobs they could run themselves
    private static IResult ListChoices(HttpContext context, Jobs jobs, JobRunner runner)
    {
        if (!Access.Can(context, Permissions.Workflows))
        {
            return Access.NotAllowed();
        }

        bool CanRun(Job job) => JobPermissions.NeedsOf(context, job.Steps).TrueForAll(need => DeviceAccess.Allows(context, need));

        return Results.Ok(new
        {
            jobs = jobs.All().Where(job => Jobs.UsesComputers(job) && CanRun(job)).Select(job => new
            {
                id = job.Id,
                name = job.Name,
                about = job.About,
                reimages = Jobs.Reimages(job.Steps),
                steps = job.Steps.Select(step => new { kind = step.Kind, title = jobs.Title(step), minutes = runner.Minutes(step) }),
            }),
            groups = JobRows.Groups(context),
            computers = JobRows.Computers(context),
        });
    }

    private static IResult Save(
        WorkflowForm form, HttpContext context, Workflows workflows, Jobs jobs, Confirmations confirm, ActivityLog log)
    {
        if ((Access.RefuseUnless(context, Permissions.Workflows) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        var isNew = string.IsNullOrEmpty(form.Id);
        if (!isNew && workflows.Find(form.Id) is { } old && !Covers(context, old))
        {
            return OutOfReach(old);
        }

        var (groups, clients) = jobs.On(form.All, form.Groups, form.Clients);
        var wanted = new Workflow
        {
            Steps = [.. (form.Jobs ?? []).Select(id => new WorkflowStep { Job = id })],
            Groups = groups,
            Clients = clients,
        };
        if (!Needs(context, wanted).TrueForAll(need => DeviceAccess.Allows(context, need)))
        {
            return Access.Forbidden(
                "You do not have permission to run every step of one of these jobs, so you cannot add it to a workflow.");
        }

        if (!Covers(context, wanted))
        {
            return Access.Forbidden(form.All
                ? "Your roles cannot run these jobs on every computer. Add the groups where they can instead."
                : "Your roles cannot run these jobs on every computer you added.");
        }

        var (workflow, problem) = workflows.Save(form, ActivityLog.Who(context));
        if (workflow is null)
        {
            return Results.BadRequest(new { error = problem });
        }

        var isDraft = workflow.Draft is not null || workflow.Unpublished;
        var jobNames = string.Join(", then ", workflows.JobNames(workflow.Draft?.Steps ?? workflow.Steps));
        log.Record(
            context,
            "clients",
            isDraft ? "workflow.draft" : "workflow.save",
            $"{WhatWasSaved(form, isNew, isDraft)} the workflow {workflow.Draft?.Name ?? workflow.Name}",
            "ok",
            $"{jobNames}. {(workflow.On ? "Enabled" : "Disabled")}.",
            target: workflow.Draft?.Name ?? workflow.Name);
        return Results.Ok(new { id = workflow.Id, published = !isDraft });
    }

    private static string WhatWasSaved(WorkflowForm form, bool isNew, bool isDraft)
    {
        if (isDraft)
        {
            return "Saved a draft of";
        }

        if (form.Publish == true)
        {
            return "Published";
        }

        return isNew ? "Added" : "Changed";
    }

    // off always works, no confirming, no roles in the way
    private static IResult Enable(
        string id, WorkflowOnForm form, HttpContext context, Workflows workflows, Confirmations confirm, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.Workflows) is { } refused)
        {
            return refused;
        }

        if (form.On && confirm.Refuse(context) is { } unconfirmed)
        {
            return unconfirmed;
        }

        if (workflows.Find(id) is not { } workflow)
        {
            return Results.NotFound(new { error = Gone });
        }

        if (form.On && !Covers(context, workflow))
        {
            return OutOfReach(workflow);
        }

        if (form.On && Jobs.Nowhere(workflow))
        {
            return Results.BadRequest(new { error = $"{workflow.Name} has no computers. Add some before you enable it." });
        }

        workflows.Enable(id, form.On);
        log.Record(
            context,
            "clients",
            "workflow.on",
            $"{(form.On ? "Enabled" : "Disabled")} the workflow {workflow.Name}",
            target: workflow.Name);
        return Results.Ok();
    }

    // by hand it only touches the computers their own roles reach
    private static IResult Run(string id, JobRunForm? form, HttpContext context, Workflows workflows, Confirmations confirm)
    {
        if ((Access.RefuseUnless(context, Permissions.Workflows) ?? confirm.Refuse(context)) is { } refused)
        {
            return refused;
        }

        if (workflows.Find(id) is not { } workflow)
        {
            return Results.NotFound(new { error = Gone });
        }

        if (workflow.Unpublished)
        {
            return Results.BadRequest(new { error = "Publish the workflow before running it." });
        }

        bool IsMine(Client client) => DeviceGroups.Can(context, Permissions.Workflows, client);
        var computers = workflows.For(workflow, IsMine);
        var erased = workflows.Reimages(workflow.Steps) ? computers.Count(client => Installs.Never(client) is null) : 0;
        if (erased > DevicesApi.Brake && form?.Count != erased)
        {
            return Results.BadRequest(new
            {
                error = $"This workflow erases {erased} computers. Type {erased} to confirm.",
                count = erased,
            });
        }

        if (workflows.RunNow(workflow, ActivityLog.Who(context), IsMine) is not { } run)
        {
            return Results.BadRequest(new
            {
                error = "The workflow did not run. No approved computers that your roles work on match it, or one of its jobs was deleted.",
            });
        }

        return Results.Ok(new { id = run, computers = computers.Count });
    }

    private static IResult Discard(string id, HttpContext context, Workflows workflows, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.Workflows) is { } refused)
        {
            return refused;
        }

        if (workflows.Discard(id) is not { } workflow)
        {
            return Results.NotFound(new { error = Gone });
        }

        log.Record(context, "clients", "workflow.discard", $"Discarded the draft of the workflow {workflow.Name}", target: workflow.Name);
        return Results.Ok();
    }

    private static IResult Delete(string id, HttpContext context, Workflows workflows, DevicePolicies policies, ActivityLog log)
    {
        if (Access.RefuseUnless(context, Permissions.Workflows) is { } refused)
        {
            return refused;
        }

        if (workflows.Delete(id) is not { } workflow)
        {
            return Results.NotFound(new { error = Gone });
        }

        policies.ForgetWorkflow(id);
        log.Record(context, "clients", "workflow.delete", $"Deleted the workflow {workflow.Name}", target: workflow.Name);
        return Results.Ok();
    }

    private static List<string> Needs(HttpContext context, Workflow workflow)
    {
        var jobs = context.RequestServices.GetRequiredService<Jobs>();
        return JobPermissions.NeedsOf(context, workflow.Steps.SelectMany(step => jobs.Find(step.Job)?.Steps ?? []));
    }

    private static bool Covers(HttpContext context, Workflow workflow) =>
        Reaches(context, workflow, context.RequestServices.GetRequiredService<Jobs>().Reaches(workflow));

    private static IResult OutOfReach(Workflow workflow) => Access.Forbidden(
        $"The workflow {workflow.Name} runs on computers where your roles cannot run every step of its jobs. "
        + "Someone whose roles can may change it or turn it on.");
}
