namespace RabbidLab.Server;

/// <summary>who may see, make or run a job, nobody gets more through a job than they could do by hand</summary>
public static class JobPermissions
{
    public static bool CanSee(HttpContext context) =>
        Access.Can(context, Permissions.JobsView) || Access.Can(context, Permissions.JobsManage);

    public static bool MayChange(HttpContext context, Job job) =>
        Access.Can(context, Permissions.JobsManage) && WhyNot(context, job) is null;

    public static IResult NotTheirs(Job job) => Access.Forbidden(
        $"The job {job.Name} does something your roles cannot do, or runs on computers where they cannot. "
        + "Someone whose roles can may change it, run it or turn it on.");

    /// <summary>the permissions these steps would take by hand</summary>
    public static List<string> NeedsOf(HttpContext context, IEnumerable<JobPart> steps) =>
        [.. steps.SelectMany(step => Needs(context, step)).Distinct()];

    private static List<string> Needs(HttpContext context, JobPart step)
    {
        switch (step.Kind)
        {
            case Jobs.RunScript:
                // none picked yet, saving it says so
                return string.IsNullOrEmpty(step.Pick) ? [] : [ScriptAccess.Need(step.Pick)];
            case Jobs.Reimage:
                var setups = context.RequestServices.GetRequiredService<SetupStore>();
                List<string> setupNeeds = setups.Find(step.Pick) is { } setup ? NeedsOf(context, setups.Steps(setup)) : [];
                return [Permissions.SeatsActions, Permissions.ScriptsRun, .. setupNeeds];
            case Jobs.Install or Jobs.InstallGroup:
                return [Permissions.SeatsInstalls];
            case Jobs.Scan:
                return [Permissions.NetworkScan];
            default:
                return [Permissions.SeatsActions];
        }
    }

    /// <summary>why they can't make this job, null when they can</summary>
    public static string? WhyNot(HttpContext context, Job job)
    {
        var needs = NeedsOf(context, job.Steps);
        if (needs.Exists(need => !DeviceAccess.Allows(context, need)))
        {
            return "You do not have permission to run one of these steps, so you cannot add it to a job.";
        }

        return Jobs.UsesComputers(job) ? WhyNotOn(context, job, needs) : null;
    }

    /// <summary>why they can't do all of this on every computer the job runs on, null when they can</summary>
    public static string? WhyNotOn(HttpContext context, Job job, List<string> needs)
    {
        // a scan doesn't run on a computer, so groups don't matter for it
        var (reached, everywhere) = DeviceAccess.Works(context, needs.Where(need => need != Permissions.NetworkScan));
        if (everywhere)
        {
            return null;
        }

        var services = context.RequestServices;
        var jobs = services.GetRequiredService<Jobs>();
        bool ReachesAll(IRunsOn target) => jobs.Reaches(target).All(reached.Contains);

        // a workflow takes the job along to its own computers
        if (job.Id.Length > 0)
        {
            var workflows = services.GetRequiredService<Workflows>().Including(job.Id);
            if (workflows.FirstOrDefault(workflow => !ReachesAll(workflow)) is { } above)
            {
                return $"The workflow {above.Name} runs this job in groups where your roles cannot run these steps.";
            }
        }

        if (ReachesAll(job))
        {
            return null;
        }

        if (RunsOn.Everywhere(job))
        {
            return "Your roles cannot run these steps on every computer. Add the groups where they can instead.";
        }

        var groups = services.GetRequiredService<DeviceGroups>();
        var outOfReach = jobs.GroupsOf(job).FirstOrDefault(group => !groups.With(group.Id).All(reached.Contains));
        return outOfReach is null
            ? "Your roles cannot run these steps on every computer you added."
            : $"Your roles cannot run these steps on every computer in {outOfReach.Name}, or a group inside it.";
    }

    /// <summary>erasing more than a few computers takes typing how many</summary>
    public static IResult? UnlessCounted(int erased, int? typed)
    {
        if (erased <= DevicesApi.Brake || typed == erased)
        {
            return null;
        }

        return Results.BadRequest(new
        {
            error = $"This job erases {erased} computers. Type {erased} to confirm.",
            count = erased,
        });
    }
}
