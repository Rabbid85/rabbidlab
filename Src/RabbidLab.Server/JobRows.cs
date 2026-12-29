namespace RabbidLab.Server;

/// <summary>jobs and runs the way the pages want them</summary>
public static class JobRows
{
    /// <summary>a job for a list, Network shows its scan jobs with this too</summary>
    public static object Of(HttpContext context, Job job)
    {
        var services = context.RequestServices;
        var jobs = services.GetRequiredService<Jobs>();
        var runner = services.GetRequiredService<JobRunner>();
        var workflows = services.GetRequiredService<Workflows>();
        var (last, going) = services.GetRequiredService<JobHistory>().Latest(job.Id);
        var usesComputers = Jobs.UsesComputers(job);
        var computers = usesComputers ? jobs.Targets(job) : [];

        return new
        {
            id = job.Id,
            name = job.Name,
            about = job.About,
            on = job.On,
            steps = job.Steps.Select(step => new
            {
                kind = step.Kind,
                pick = step.Pick,
                scan = step.Scan,
                set = step.Set,
                title = jobs.Title(step),
            }),
            all = RunsOn.Everywhere(job),
            groups = jobs.GroupsOf(job).Select(group => group.Id),
            clients = job.Clients ?? [],
            @if = job.If,
            ifText = job.IfText,
            where = jobs.Where(job),
            workflows = workflows.Including(job.Id).Select(workflow => new
            {
                id = workflow.Id,
                name = workflow.Draft?.Name ?? workflow.Name,
                when = workflow.When,
                below = workflow.Below,
            }),
            erases = Jobs.Reimages(job.Steps) ? Jobs.Erases(computers) : 0,
            computers = usesComputers ? computers.Count : (int?) null,
            when = job.When,
            at = job.At,
            date = job.Date,
            day = job.Day,
            monthDay = job.MonthDay,
            ends = job.Ends,
            until = job.Until,
            times = job.Times,
            runs = job.Runs,
            busy = job.Busy,
            retry = job.Retry,
            offline = job.Offline,
            fails = job.Fails,
            alert = job.Alert,
            by = job.By,
            made = job.Made,
            changed = job.Changed,
            next = JobSchedule.NextUtc(job, services.GetRequiredService<TimeProvider>()),
            last = last is null ? null : Brief(runner, last),
            going = going is null ? null : Brief(runner, going),
            canChange = JobPermissions.MayChange(context, job),
        };
    }

    public static object Run(JobRunner runner, JobRun run) => new
    {
        brief = Brief(runner, run),
        steps = run.Steps.Select(step => new
        {
            title = step.Title,
            kind = step.Kind,
            state = step.State,
            note = step.Note,
            device = step.Device,
            started = step.Started,
            finished = step.Finished,
        }),
    };

    private static object Brief(JobRunner runner, JobRun run)
    {
        var (doing, off) = run.State == JobRunner.Running ? runner.Progress(run) : (0, 0);
        return new
        {
            id = run.Id,
            by = run.By,
            started = run.Started,
            finished = run.Finished,
            state = run.State,
            @try = run.Try,
            of = run.Of,
            done = DoneOn(run),
            failed = run.FailedOn.Count,
            off = run.OffOn.Count,
            problem = run.Problem,
            again = run.Again,
            step = run.At < run.Steps.Count ? run.Steps[run.At].Title : null,
            at = run.At,
            steps = run.Steps.Count,
            doing,
            waiting = off,
        };
    }

    // nothing is done until the whole run is
    private static int DoneOn(JobRun run)
    {
        var reachedComputers = run.Steps.Exists(step => step.Device is not null);
        if (run.State == JobRunner.Running || !reachedComputers)
        {
            return 0;
        }

        return run.Clients.Except(run.FailedOn).Count();
    }

    /// <summary>the groups to pick from, for a job or a workflow</summary>
    public static IEnumerable<object> Groups(HttpContext context)
    {
        var groups = context.RequestServices.GetRequiredService<DeviceGroups>();
        return groups.All().Select(group => new { id = group.Id, name = group.Name, parent = group.Parent });
    }

    /// <summary>the computers to pick from, only the ones they may know about</summary>
    public static IEnumerable<object> Computers(HttpContext context)
    {
        var groups = context.RequestServices.GetRequiredService<DeviceGroups>();
        var clients = context.RequestServices.GetRequiredService<Clients>();
        return clients.All()
            .Where(client => client.Approved is not null && DeviceGroups.Sees(context, client))
            .Select(client => new
            {
                id = client.Id,
                computer = client.Computer,
                chain = groups.Chain(client),
                online = clients.IsOnline(client),
                user = client.User,
                os = client.Os,
                never = Installs.Never(client),
            });
    }
}
