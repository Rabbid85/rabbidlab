using System.Globalization;

namespace RabbidLab.Server;

/// <summary>A line of the Queue. Id says where it comes from: run (a job run), device (something run on computers by hand), job and workflow (what runs next), planned, person and stage (people).</summary>
public sealed record QueueRow
{
    public required string Id { get; init; }
    public required string State { get; init; }
    public required string Name { get; init; }

    /// <summary>What it does first, for its picture.</summary>
    public required string Kind { get; init; }
    public required string On { get; init; }
    public required string By { get; init; }

    /// <summary>When it started, runs next, or ended.</summary>
    public required DateTime At { get; init; }
    public DateTime? Started { get; init; }
    public string Detail { get; init; } = "";

    /// <summary>For a person, and not computers. User is their logon name, when they have an account.</summary>
    public bool Person { get; init; }
    public string? User { get; init; }
    public string? Job { get; init; }
    public string? Workflow { get; init; }

    /// <summary>What went wrong on the first computers it failed on, and how many more there are.</summary>
    public List<QueueError> Errors { get; init; } = [];
    public int MoreErrors { get; init; }

    /// <summary>A job's or a workflow's schedule, for a line that runs next.</summary>
    public object? Schedule { get; init; }

    /// <summary>How many computers it erases when it runs.</summary>
    public int Erases { get; init; }

    /// <summary>When a failed run is tried again by itself.</summary>
    public DateTime? Again { get; init; }

    /// <summary>What the person asking can do with it: stop, cancel, now, skip, retry, resolve, again.</summary>
    public List<string> Can { get; init; } = [];
}

/// <summary>What went wrong on a computer, or without one what went wrong.</summary>
public sealed record QueueError(string? Name, string Text);

/// <summary>Automation, Queue: what is running, what is queued, what runs next and what has finished, for computers and people. Read from where each is kept; the Queue keeps nothing itself.</summary>
public static class QueueApi
{
    public const string Running = "running";
    public const string Queued = "queued";
    public const string Failed = "failed";
    public const string Scheduled = "scheduled";
    public const string Done = "done";
    public const string Stopped = "stopped";
    public const string Skipped = "skipped";
    public const string Retried = "retried";

    /// <summary>How many errors a line shows. The side panel has them all.</summary>
    private const int MostErrors = 2;

    /// <summary>How many finished lines are listed, the newest.</summary>
    public const int MostFinished = 500;

    // What the lines come from, as their ids start.
    private const string Run = "run";
    private const string Device = "device";
    private const string FromJob = "job";
    private const string FromWorkflow = "workflow";
    private const string Planned = "planned";
    private const string Person = "person";
    private const string Stage = "stage";

    private static readonly string[] StageNames = ["Close the account", "Remove access", "Delete the account"];

    public static void MapQueueApi(this WebApplication app)
    {
        app.MapGet("/api/queue", (HttpContext context) =>
            new Look(context) is { Any: true } look ? Results.Ok(new { rows = look.Rows() }) : Access.NotAllowed());

        // For the sidebar: how many are running or queued.
        app.MapGet("/api/queue/count", (HttpContext context) =>
            new Look(context) is { Any: true } look ? Results.Ok(new { count = look.Open().Count(r => r.State is Running or Queued) }) : Access.NotAllowed());

        // One line: its steps, and each computer it ran on.
        app.MapGet("/api/queue/{from}/{id}", (string from, string id, HttpContext context) =>
        {
            var look = new Look(context);
            return !look.Any ? Access.NotAllowed() : look.Detail(from, id) is { } detail ? Results.Ok(detail) : Results.NotFound(new { error = "This is no longer in the Queue." });
        });

        app.MapPost("/api/queue/run/{id}/stop", (string id, HttpContext context, JobHistory history, JobRunner runner, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (history.Find(id) is not { } run)
            {
                return Gone();
            }
            if (!new Look(context).Manages(run))
            {
                return Access.NotAllowed();
            }
            if (runner.Stop(id, ActivityLog.Who(context)) is { } problem)
            {
                return Results.BadRequest(new { error = problem });
            }
            log.Record(context, "clients", "job.stop", $"Stopped {run.Name ?? "a job"}", "ok", $"Run {id}");
            return Results.Ok();
        });

        // Retry is only for the computers it failed on. Again is for all of them.
        app.MapPost("/api/queue/run/{id}/{act:regex(^(retry|again)$)}", (string id, string act, JobRunForm? form, HttpContext context, JobHistory history, JobRunner runner, Jobs jobs, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.Refuse(context) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (history.Find(id) is not { State: not JobRunner.Running } run)
            {
                return Gone();
            }
            var look = new Look(context);
            if (!look.Repeats(run))
            {
                return Access.NotAllowed();
            }
            var only = act == "retry" && run.FailedOn.Count > 0 ? run.FailedOn : null;
            // A saved job was checked by Repeats. Other steps are checked as if someone put them in a job for these computers.
            var saved = jobs.Find(run.Job);
            if (saved is null && JobsApi.WhyNot(context, jobs, new Job { Steps = run.Parts, Clients = [.. only ?? run.Everyone()], Groups = [] }) is { } why)
            {
                return JobsApi.Forbidden(why);
            }
            if (saved is not null && JobsApi.Brake(jobs, saved, form?.Count) is { } brake)
            {
                return brake;
            }
            // The runs shown as one line are retried as one.
            var line = act == "retry" ? history.Of(run.Job).Where(r => r.Id == run.Id || Together(run, r, runner)).ToList() : [];
            var (made, problem) = runner.RunAgain(run, only, ActivityLog.Who(context));
            if (made is not null)
            {
                line.ForEach(r => runner.Retried(r, ActivityLog.Who(context)));
            }
            return made is null ? Results.BadRequest(new { error = problem }) : Results.Ok(new { id = $"{Run}:{made.Id}", state = made.State, problem = made.Problem });
        });

        app.MapPost("/api/queue/run/{id}/resolve", (string id, HttpContext context, JobHistory history, JobRunner runner, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (history.Find(id) is not { State: JobRunner.Failed } run)
            {
                return Gone();
            }
            if (!new Look(context).Manages(run))
            {
                return Access.NotAllowed();
            }
            // The runs shown as one line are resolved as one.
            foreach (var same in history.Of(run.Job).Where(r => r.Id == run.Id || Together(run, r, runner)).ToList())
            {
                runner.Resolve(same, ActivityLog.Who(context));
            }
            log.Record(context, "clients", "job.resolve", $"Marked {run.Name ?? "a job"} as resolved", "ok", $"Run {id}");
            return Results.Ok();
        });

        app.MapPost("/api/queue/device/{id}/{act:regex(^(retry|again)$)}", (string id, string act, JobRunForm? form, HttpContext context, DeviceJobs devices, Clients clients, Confirmations confirm, ActivityLog log) =>
        {
            if ((Access.Refuse(context) ?? confirm.Refuse(context)) is { } refused)
            {
                return refused;
            }
            if (devices.Read(all => all.FirstOrDefault(j => j.Id == id && j.Kind != DeviceJobs.ByJob)) is not { } job)
            {
                return Gone();
            }
            var look = new Look(context);
            if (look.NeedOf(job) is not { } need || !Access.Can(context, need))
            {
                return Access.NotAllowed();
            }
            var on = job.Targets.Where(t => act == "again" || Bad(t)).Select(t => clients.Find(t.Client)).OfType<Client>().Where(c => c.Approved is not null).ToList();
            if (on.Count == 0)
            {
                return Results.BadRequest(new { error = "None of its computers are in Devices any more." });
            }
            if (DeviceGroups.Refuse(context, need, on) is { } above)
            {
                return above;
            }
            if (on.Count > DevicesApi.Brake && form?.Count != on.Count)
            {
                return Results.BadRequest(new { error = $"This affects {on.Count} computers. Type {on.Count} to confirm.", count = on.Count });
            }
            if (look.WhyNot(job, on) is { } why)
            {
                return JobsApi.Forbidden(why);
            }
            var made = devices.Add(ActivityLog.Who(context), job.Kind, job.Title, look.StepsOf(job), on, job.Expires - job.At, job.Script, job.Workflow);
            if (act == "retry")
            {
                devices.Retried(id, ActivityLog.Who(context));
            }
            log.Record(context, "clients", "job.run", $"Ran {TitleOf(job)} again on {Workflows.Computers(on)}", "ok", $"Job {made.Id}, SHA-256 {DeviceActions.Fingerprint(made.Steps)}");
            return Results.Ok(new { id = $"{Device}:{made.Id}" });
        });

        app.MapPost("/api/queue/device/{id}/resolve", (string id, HttpContext context, DeviceJobs devices, ActivityLog log) =>
        {
            if (Access.Refuse(context) is { } refused)
            {
                return refused;
            }
            if (!DevicesApi.SeesJobs(context))
            {
                return Access.NotAllowed();
            }
            if (devices.Read(all => all.FirstOrDefault(j => j.Id == id)) is not { } job || !new Look(context).Shows(job))
            {
                return Gone();
            }
            devices.Resolve(id, ActivityLog.Who(context));
            log.Record(context, "clients", "job.resolve", $"Marked {TitleOf(job)} as resolved", "ok", $"Job {id}");
            return Results.Ok();
        });

        // The next run doesn't happen and the ones after it do. A job that runs once is turned off.
        app.MapPost("/api/queue/job/{id}/skip", (string id, HttpContext context, Jobs jobs, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.JobsManage) is { } refused)
            {
                return refused;
            }
            if (jobs.Find(id) is not { } job)
            {
                return Gone();
            }
            if (!JobSchedule.Repeats(job.When))
            {
                jobs.TurnOn(id, false);
                log.Record(context, "clients", "job.on", $"Turned off the job {job.Name}");
                return Results.Ok();
            }
            if (!jobs.SkipNext(id))
            {
                return Results.BadRequest(new { error = $"{job.Name} has no run to skip." });
            }
            log.Record(context, "clients", "job.skip", $"Skipped the next run of the job {job.Name}");
            return Results.Ok();
        });

        app.MapPost("/api/queue/planned/{id}/cancel", (string id, HttpContext context, PeopleWorkflows flows, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AdView) is { } refused)
            {
                return refused;
            }
            if (flows.Planned().FirstOrDefault(x => x.Id == id) is not { } p)
            {
                return Gone();
            }
            if (!Mine(context, p))
            {
                return NotTheirs(p, "cancel");
            }
            if (flows.Cancel(id) is null)
            {
                return Results.Conflict(new { error = "This run has already run or was cancelled." });
            }
            log.Record(context, "users", "ad.workflow.cancel", $"Cancelled the scheduled workflow {p.FlowName} for {p.Name}");
            return Results.Ok(new { });
        });

        // Run now: as the person asking, with each step's permission and Confirm it's you, like a run by hand.
        app.MapPost("/api/queue/planned/{id}/run", async (string id, HttpContext context, PeopleWorkflows flows, FlowRunner runner) =>
        {
            if (flows.Planned().FirstOrDefault(x => x.Id == id) is not { } p)
            {
                return Gone();
            }
            if (flows.Find(p.Flow) is not { On: true } flow)
            {
                return Results.BadRequest(new { error = $"The workflow {p.FlowName} was deleted or disabled." });
            }
            var kinds = flow.Steps.Select(s => PeopleWorkflows.KindOf(s.Kind)).ToList();
            if (kinds.Select(k => k.Permission).Distinct().FirstOrDefault(x => !Access.Can(context, x)) is { } missing)
            {
                return Results.Json(new { error = $"Access denied. This workflow requires the {Offboarding.PermissionName(missing)} permission." }, statusCode: StatusCodes.Status403Forbidden);
            }
            return await UsersApi.Try(context, Permissions.AdView, async () =>
            {
                var mine = flows.Claim(id) ?? throw new ToolProblem("This run has already run or was cancelled.", StatusCodes.Status409Conflict);
                FlowRun run;
                try
                {
                    run = await runner.Run(context, flow, mine.User, mine.Values, CancellationToken.None);
                }
                catch (Exception e) when (e is ToolProblem or DirectoryProblem or LdapRefused)
                {
                    // Stopped before its first step: it waits again, failed, with why.
                    flows.Finish(id, new FlowRun { Id = id, At = DateTime.UtcNow, By = ActivityLog.Who(context), User = mine.User, UserName = mine.Name, State = "failed",
                        Steps = [new FlowStepResult { Label = "Before the first step", State = "failed", Detail = e.Message }] });
                    throw;
                }
                flows.Finish(id, run);
                flows.Ran(flow.Id, run);
                return Results.Ok(run);
            }, confirm: kinds.Any(k => k.Confirm));
        });

        app.MapPost("/api/queue/{from:regex(^(planned|person)$)}/{id}/resolve", (string from, string id, HttpContext context, PeopleWorkflows flows, ActivityLog log) =>
        {
            if (Access.RefuseUnless(context, Permissions.AdView) is { } refused)
            {
                return refused;
            }
            var p = from == Planned ? flows.Planned().FirstOrDefault(x => x.Id == id) : null;
            var run = p?.Run ?? (from == Person ? flows.All().SelectMany(f => f.Runs).FirstOrDefault(r => r.Id == id) : null);
            if (run is null)
            {
                return Gone();
            }
            if (p is not null ? !Mine(context, p) : !Mine(context, run))
            {
                return Access.NotAllowed();
            }
            if (!flows.Resolve(run.Id, ActivityLog.Who(context)))
            {
                return Gone();
            }
            log.Record(context, "users", "ad.workflow.resolve", $"Marked the workflow for {run.UserName ?? p?.Name ?? "a user"} as resolved");
            return Results.Ok();
        });
    }

    private static IResult Gone() => Results.NotFound(new { error = "This is no longer in the Queue." });

    private static IResult NotTheirs(PlannedRun p, string what) =>
        Results.Json(new { error = $"Access denied. Only {p.By.Name}, or someone with the Manage people workflows permission, can {what} this run." }, statusCode: StatusCodes.Status403Forbidden);

    // Whoever saved the run, or anyone who manages workflows.
    private static bool Mine(HttpContext context, PlannedRun p)
    {
        var who = Who.Of(context.User);
        return Access.Can(context, Permissions.AdWorkflows) || (who.Source == p.By.Source && string.Equals(who.Username, p.By.Username, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Mine(HttpContext context, FlowRun run) => Access.Can(context, Permissions.AdWorkflows) || run.By == ActivityLog.Who(context);

    private static bool Bad(JobTarget t) => t.State is DeviceJobs.Failed or DeviceJobs.Refused or DeviceJobs.NoAnswer;

    /// <summary>What the schedule ran, ended the same way on the same day: one line, so a job that runs every few minutes isn't hundreds.</summary>
    private static bool Together(JobRun a, JobRun b, JobRunner runner) => a.Job == b.Job && a.State == b.State && a.State != JobRunner.Running && a.By == JobRunner.BySchedule && b.By == a.By
        && a.Resolved is null == b.Resolved is null && a.Retried is null == b.Retried is null && a.Again is null && b.Again is null && runner.DayOf(a) == runner.DayOf(b);

    private static string Count(int n, string one) => $"{n} {one}{(n == 1 ? "" : "s")}";

    /// <summary>What was run by hand, as the Queue names it.</summary>
    private static string TitleOf(DeviceJob j) => j.Kind != DeviceJobs.Script ? j.Title : j.Title == "A script typed in" ? "Run an ad hoc script" : $"Run script: {j.Title}";

    /// <summary>The Queue as one person sees it: only what their roles show, on the computers and people they cover.</summary>
    private sealed class Look
    {
        private readonly HttpContext context;
        private readonly IServiceProvider services;
        private readonly bool seesJobs, seesDevices, seesFlows, seesPeople;
        private readonly HashSet<string> hidden;
        private readonly Clients clients;
        private readonly JobRunner runner;
        private readonly JobHistory history;
        private readonly DeviceJobs devices;
        private readonly Jobs jobs;
        private readonly Workflows workflows;
        private readonly TimeProvider clock;
        private readonly Dictionary<string, bool> mayChange = [];

        public Look(HttpContext context)
        {
            this.context = context;
            services = context.RequestServices;
            seesJobs = Access.Can(context, Permissions.JobsView) || Access.Can(context, Permissions.JobsManage);
            seesDevices = DevicesApi.SeesJobs(context);
            seesFlows = Access.Can(context, Permissions.Workflows);
            seesPeople = Access.Can(context, Permissions.AdView);
            hidden = DeviceGroups.HiddenIds(context);
            clients = Get<Clients>();
            runner = Get<JobRunner>();
            history = Get<JobHistory>();
            devices = Get<DeviceJobs>();
            jobs = Get<Jobs>();
            workflows = Get<Workflows>();
            clock = Get<TimeProvider>();
        }

        public bool Any => seesJobs || seesDevices || seesFlows || seesPeople;

        private T Get<T>() where T : notnull => services.GetRequiredService<T>();

        private DateTime Today => clock.GetLocalNow().Date;

        // --- What someone may do ---

        /// <summary>Whether they may stop a run or mark it as resolved.</summary>
        public bool Manages(JobRun run) => Access.Can(context, run.Job.StartsWith(Workflows.RunPrefix, StringComparison.Ordinal) ? Permissions.Workflows : Permissions.JobsManage);

        /// <summary>Whether they may run it again. Steps that aren't a saved job are checked in full when they do.</summary>
        public bool Repeats(JobRun run)
        {
            if (jobs.Find(run.Job) is { } job)
            {
                return MayChange(job);
            }
            // A setup that reimages is started from Imaging, and a deleted job isn't run again.
            var kept = run.Job.StartsWith(Workflows.RunPrefix, StringComparison.Ordinal) || run.Job.StartsWith(Imaging.RunPrefix, StringComparison.Ordinal);
            return kept && Manages(run) && !Jobs.Reimages(run.Parts);
        }

        private bool MayChange(Job job)
        {
            if (!mayChange.TryGetValue(job.Id, out var may))
            {
                may = mayChange[job.Id] = JobsApi.MayChange(context, jobs, job);
            }
            return may;
        }

        /// <summary>The permission it takes to run something on computers by hand. Null for what isn't run again from here.</summary>
        public string? NeedOf(DeviceJob j) => j.Kind switch
        {
            DeviceJobs.Script => j.Script is null ? Permissions.ScriptsEdit : Permissions.ScriptsRun,
            DeviceJobs.Workflow => workflows.Find(j.Workflow) is null ? null : Permissions.Workflows,
            DeviceJobs.Install => Permissions.SeatsInstalls,
            DeviceJobs.Restart or DeviceJobs.Updates or DeviceJobs.Printer or DeviceJobs.Check or DeviceJobs.Lock or DeviceJobs.SignOut or DeviceJobs.Shutdown or DeviceJobs.Message
                or DeviceJobs.GpUpdate => Permissions.SeatsActions,
            _ => null,
        };

        /// <summary>Why their roles can't run it on these computers, past the permission itself: the script, or a workflow's steps.</summary>
        public string? WhyNot(DeviceJob j, List<Client> on)
        {
            var (groups, roles, who) = (Get<DeviceGroups>(), Get<Roles>(), Who.Of(context.User));
            if (j.Kind == DeviceJobs.Script && j.Script is { } id)
            {
                return Get<DeviceScripts>().Find(id) is not { } script ? "That script no longer exists."
                    : on.FirstOrDefault(c => !roles.RunsScript(who, script, groups.Chain(c))) is { } not ? $"Your roles cannot run {script.Name} on {not.Computer}." : null;
            }
            if (j.Kind == DeviceJobs.Workflow && workflows.Find(j.Workflow) is { } w && !DevicesApi.Reaches(context, w, on.SelectMany(groups.Chain).Distinct()))
            {
                return "Your roles cannot run every step of this workflow on these computers.";
            }
            return null;
        }

        /// <summary>What to run again: a workflow, and a script without options, as they are now; anything else as it ran.</summary>
        public IReadOnlyList<JobStep> StepsOf(DeviceJob j) => j.Kind switch
        {
            DeviceJobs.Workflow when workflows.Find(j.Workflow) is { } w && workflows.Steps(w) is { } now => now,
            DeviceJobs.Script when Get<DeviceScripts>().Find(j.Script) is { Options.Count: 0 } script => [ScriptOptions.Step(script)],
            _ => j.Steps,
        };

        // --- The lines ---

        /// <summary>What hasn't finished: the job runs under way, and what was sent to computers by hand.</summary>
        public IEnumerable<QueueRow> Open() =>
        [
            .. history.Open().Where(r => r.State == JobRunner.Running && Shows(r)).Select(r => Of(r, 1)),
            .. seesDevices ? devices.Read(all => all.Where(j => j.Kind != DeviceJobs.ByJob && j.Targets.Any(Going)).Select(Of).OfType<QueueRow>().ToList()) : [],
        ];

        public List<QueueRow> Rows()
        {
            List<QueueRow> rows = [];
            foreach (var runs in history.All().Where(Shows).GroupBy(r => r.Job))
            {
                HashSet<string> told = [];
                var list = runs.ToList();
                foreach (var run in list.Where(r => !told.Contains(r.Id)))
                {
                    var same = list.Where(r => r.Id != run.Id && Together(run, r, runner)).ToList();
                    told.UnionWith(same.Select(r => r.Id));
                    rows.Add(Of(run, Math.Max(run.By == JobRunner.BySchedule ? run.Times : 1, same.Count + 1)));
                }
            }
            if (seesDevices)
            {
                rows.AddRange(devices.Read(all => all.Where(j => j.Kind != DeviceJobs.ByJob).Select(Of).OfType<QueueRow>().ToList()));
            }
            if (seesJobs)
            {
                rows.AddRange(jobs.All().Select(Next).OfType<QueueRow>());
            }
            if (seesFlows)
            {
                rows.AddRange(workflows.All().Select(Next).OfType<QueueRow>());
            }
            if (seesPeople)
            {
                rows.AddRange(People());
            }
            var finished = rows.Where(r => r.State is Done or Failed or Stopped or Retried or Skipped).OrderByDescending(r => r.At).Take(MostFinished).ToHashSet();
            return [.. rows.Where(r => r.State is Running or Queued or Scheduled || finished.Contains(r)).OrderByDescending(r => r.At)];
        }

        private static bool Going(JobTarget t) => t.State is DeviceJobs.Waiting or DeviceJobs.Running;

        // Everyone who sees the jobs sees their runs. Someone who only sees what ran on computers sees the ones on computers they cover.
        private bool Shows(JobRun run) => seesJobs || (seesDevices && run.Everyone().Any(id => !hidden.Contains(id)));

        /// <summary>Whether any computer it ran on is one they cover.</summary>
        public bool Shows(DeviceJob job) => job.Targets.Any(t => !hidden.Contains(t.Client));

        private string NameOf(string client) => clients.Find(client)?.Computer ?? clients.FindGone(client)?.Computer ?? "a removed computer";

        // One computer by its name, more by how many.
        private string OnWords(IReadOnlyCollection<string> ids, int of) => of == 0 ? "This server" : of == 1 && ids.Count == 1 && !hidden.Contains(ids.First()) ? NameOf(ids.First()) : Count(of, "computer");

        // Why computers that are off haven't started.
        private string Offline(IReadOnlyCollection<string> ids) => ids.Count == 1 && !hidden.Contains(ids.First()) ? $"{NameOf(ids.First())} is offline" : $"{Count(ids.Count, "computer")} {(ids.Count == 1 ? "is" : "are")} offline";

        // How far something on more than one computer is.
        private static string HowFar(int done, int failed, int queued, int of) =>
            $"{done} of {of} done{(failed > 0 ? $", {failed} failed" : "")}{(queued > 0 ? $", {queued} still queued" : "")}";

        // Without the full stop, as a line in a list reads.
        private static string? Short(string? problem) => problem?.Split('\n')[0].Trim().TrimEnd('.');

        private QueueRow Of(JobRun run, int times)
        {
            var everyone = run.Everyone().ToList();
            var saved = jobs.Find(run.Job);
            var row = new QueueRow
            {
                Id = $"{Run}:{run.Id}", State = Running, Name = saved?.Name ?? run.Name ?? "A deleted job", Kind = run.Parts.FirstOrDefault()?.Kind ?? "", On = OnWords(everyone, run.Of),
                By = run.By, At = run.Finished ?? run.Started, Started = run.Started, Job = saved?.Id, Erases = saved is null ? 0 : jobs.Erases(saved),
                Workflow = run.Job.StartsWith(Workflows.RunPrefix, StringComparison.Ordinal) && workflows.Find(run.Job[Workflows.RunPrefix.Length..]) is { } w ? w.Id : null,
            };
            if (run.State == JobRunner.Running)
            {
                return Going(row, run);
            }
            var stops = Manages(run);
            var repeats = Repeats(run) ? "again" : null;
            var often = times < 2 ? "" : runner.DayOf(run) == Today ? $"{times} times today" : $"{times} times";
            var done = run.Of - run.FailedOn.Count - run.OffOn.Count;
            if (run.State == JobRunner.Failed && run.Resolved is null && run.Retried is null)
            {
                var where = run.FailedOn.Count > 0 && run.Of > 1 ? $"on {run.FailedOn.Count} of {run.Of}" : run.Steps.Count > 1 && run.Steps.Find(s => s.State == JobRunner.Failed) is { } bad ? $"at {bad.Title}" : "";
                return Wrong(row, run.Steps.Select(s => s.Device).OfType<string>().Distinct().SelectMany(d => Targets(d).Select(t => (d, t))), run.FailedOn.Count, run.Problem) with
                    { State = Failed, Detail = Join(where, often), Again = run.Again, Can = Only(repeats is null ? null : "retry", stops ? "resolve" : null) };
            }
            return run.State switch
            {
                JobRunner.Failed when run.Resolved is null => row with { State = Retried, Detail = run.Retried == JobRunner.ByRetry ? "automatically" : $"by {run.Retried}", Can = Only(repeats) },
                JobRunner.Failed => row with { State = Done, Detail = $"marked as resolved by {run.Resolved}", Can = Only(repeats) },
                JobRunner.Stopped => row with { State = Stopped, Detail = Short(run.Problem)?.Replace("Stopped ", "") ?? "", Can = Only(repeats) },
                JobRunner.Skipped => row with { State = Skipped, Detail = Join("the run before it was still going", often), Can = Only(repeats) },
                _ when run.Of > 0 && done <= 0 => row with { State = Skipped, Detail = Join(run.Of == 1 ? "the computer was off" : "every computer was off", often), Can = Only(repeats) },
                _ => row with { State = Done, Detail = Join(run.OffOn.Count > 0 ? $"on {done} of {run.Of}, {run.OffOn.Count} {(run.OffOn.Count == 1 ? "was" : "were")} off" : "", often), Can = Only(repeats) },
            };
        }

        // The error of the first computers it failed on, as each last answered. Someone who can't open what computers wrote gets the run's own words.
        private QueueRow Wrong(QueueRow row, IEnumerable<(string Device, JobTarget Target)> sent, int failed, string? why)
        {
            var on = !seesDevices ? [] : sent.Where(x => Bad(x.Target) && !hidden.Contains(x.Target.Client)).GroupBy(x => x.Target.Client).Select(g => g.Last())
                .OrderBy(x => x.Target.Computer, StringComparer.OrdinalIgnoreCase).Take(MostErrors).ToList();
            return on.Count > 0 ? row with { Errors = [.. on.Select(x => new QueueError(x.Target.Computer, devices.Wrong(x.Device, x.Target)))], MoreErrors = Math.Max(0, failed - on.Count) }
                : why is null ? row : row with { Errors = [new QueueError(null, why)] };
        }

        private static string Join(string a, string b) => a.Length > 0 && b.Length > 0 ? $"{a}, {b}" : a + b;

        private static List<string> Only(params string?[] acts) => [.. acts.OfType<string>()];

        private QueueRow Going(QueueRow row, JobRun run)
        {
            var stop = Manages(run);
            var device = run.At < run.Steps.Count ? run.Steps[run.At].Device : null;
            var installs = run.At < run.Parts.Count && run.Parts[run.At].Kind == Jobs.Reimage ? Get<Installs>().Of(run.Id) : [];
            var targets = device is null ? [] : Targets(device);
            var of = installs.Count > 0 ? installs.Count : targets.Count;
            var (doing, _) = runner.Progress(run);
            var queued = installs.Count > 0 ? installs.Count(i => i.State == Installs.Waiting) : targets.Count(t => t.State == DeviceJobs.Waiting);
            List<string> off = doing > 0 || installs.Count > 0 ? [] : [.. targets.Where(t => t.State == DeviceJobs.Waiting).Select(t => t.Client)];
            var offline = off.Count > 0 ? Offline(off) : doing == 0 && queued > 0 ? $"{Count(queued, "computer")} {(queued == 1 ? "is" : "are")} offline" : "";
            // Nothing of it has started: no computer has taken it, or a scan waits its turn.
            if (run.At == 0 && of > 0 && queued == of)
            {
                return row with { State = Queued, Detail = offline.Length > 0 ? offline : "sent, not started yet", Can = Only(stop ? "cancel" : null) };
            }
            if (run.At == 0 && of == 0 && run.Steps.FirstOrDefault()?.Note == JobRunner.WaitingForScan)
            {
                return row with { State = Queued, Detail = "after the scan that is running", Can = Only(stop ? "cancel" : null) };
            }
            // Steps that go to the computers together are on together.
            var last = run.Steps.FindLastIndex(s => device is not null && s.Device == device);
            var steps = run.Steps.Count == 1 ? "" : last > run.At ? $"steps {run.At + 1} to {last + 1} of {run.Steps.Count}" : $"step {Math.Min(run.At + 1, run.Steps.Count)} of {run.Steps.Count}";
            var ended = installs.Count > 0 ? installs.Count(i => !Installs.Going(i)) : targets.Count(t => !Going(t));
            var failed = installs.Count > 0 ? installs.Count(i => i.State == Installs.Failed) : targets.Count(Bad);
            var far = of > 1 ? HowFar(ended - failed, failed, queued, of) : offline;
            return row with { Detail = far.Length > 0 ? Join(steps, far) : steps.Length > 0 && last <= run.At && run.At < run.Steps.Count ? $"{steps}: {run.Steps[run.At].Title}" : steps, Can = Only(stop ? "stop" : null) };
        }

        private List<string> TitlesOf(string device) => devices.Read(all => all.FirstOrDefault(d => d.Id == device)?.Steps.Select(s => s.Title).ToList()) ?? [];

        private List<JobTarget> Targets(string device) => devices.Read(all => all.FirstOrDefault(d => d.Id == device)?.Targets.ToList()) ?? [];

        // Something run on computers by hand, or by a workflow with steps of its own. Null when it was only on computers they may not know of.
        private QueueRow? Of(DeviceJob j)
        {
            var on = j.Targets.Where(t => !hidden.Contains(t.Client)).ToList();
            if (on.Count == 0)
            {
                return null;
            }
            var listening = Get<ClientCommands>();
            var row = new QueueRow
            {
                Id = $"{Device}:{j.Id}", State = Running, Name = TitleOf(j), Kind = j.Kind, On = on.Count == 1 ? on[0].Computer : Count(on.Count, "computer"), By = j.By, At = j.At, Started = j.At,
                Workflow = workflows.Find(j.Workflow)?.Id,
            };
            var open = on.Where(Going).ToList();
            var waiting = open.Where(t => t.State == DeviceJobs.Waiting).ToList();
            if (open.Count > 0)
            {
                if (waiting.Count == on.Count)
                {
                    return row with { State = Queued, Detail = waiting.All(t => !listening.Listening(t.Client)) ? Offline([.. waiting.Select(t => t.Client)]) : "sent, not started yet", Can = ["cancel"] };
                }
                return row with { Detail = on.Count > 1 ? HowFar(on.Count(t => t.State == DeviceJobs.Done), on.Count(Bad), waiting.Count, on.Count) : "", Can = Only(waiting.Count > 0 ? "stop" : null) };
            }
            var ended = row with { At = on.Max(t => t.Finished) ?? j.At };
            var bad = on.Where(Bad).ToList();
            var good = on.Count(t => t.State == DeviceJobs.Done);
            var again = NeedOf(j) is { } need && Access.Can(context, need);
            if (bad.Count > 0)
            {
                return j.Resolved is { } by ? ended with { State = Done, Detail = $"marked as resolved by {by}", Can = Only(again ? "again" : null) }
                    : j.Retried is { } who ? ended with { State = Retried, Detail = $"by {who}", Can = Only(again ? "again" : null) }
                    : Wrong(ended, on.Select(t => (j.Id, t)), bad.Count, null) with { State = Failed, Detail = on.Count > 1 ? $"on {bad.Count} of {on.Count}" : "", Can = Only(again ? "retry" : null, "resolve") };
            }
            if (good > 0)
            {
                return ended with { State = Done, Detail = good == on.Count ? "" : $"on {good} of {on.Count}", Can = Only(again ? "again" : null) };
            }
            return on.Any(t => t.State == DeviceJobs.Expired) ? ended with { State = Skipped, Detail = on.Count == 1 ? "the computer was off" : "every computer was off", Can = Only(again ? "again" : null) }
                : ended with { State = Stopped, Detail = "cancelled before it started", Can = Only(again ? "again" : null) };
        }

        private QueueRow? Next(Job job) => JobSchedule.NextUtc(job, clock) is not { } at ? null : new QueueRow
        {
            Id = $"{FromJob}:{job.Id}", State = Scheduled, Name = job.Name, Kind = job.Steps.FirstOrDefault()?.Kind ?? "", On = Jobs.UsesComputers(job) ? jobs.Where(job) : "This server", By = JobRunner.BySchedule, At = at, Job = job.Id, Erases = jobs.Erases(job),
            Schedule = new { when = job.When, at = job.At, date = job.Date, day = job.Day, monthDay = job.MonthDay, ends = job.Ends, until = job.Until, times = job.Times },
            Can = Only(MayChange(job) ? "now" : null, Access.Can(context, Permissions.JobsManage) ? JobSchedule.Repeats(job.When) ? "skip" : "cancel" : null),
        };

        private QueueRow? Next(Workflow w)
        {
            if (workflows.NextUtc(w) is not { } at)
            {
                return null;
            }
            var on = workflows.For(w, c => !hidden.Contains(c.Id));
            return new QueueRow
            {
                Id = $"{FromWorkflow}:{w.Id}", State = Scheduled, Name = w.Name, Kind = FromWorkflow, On = on.Count == 1 ? on[0].Computer : Count(on.Count, "computer"), By = JobRunner.BySchedule, At = at, Workflow = w.Id,
                Erases = workflows.Reimages(w.Steps) ? on.Count(c => Installs.Never(c) is null) : 0, Schedule = new { days = w.Days, time = w.Time }, Can = ["now"],
            };
        }

        // Workflows run for a person, now or on a date, and the stages of each offboarding.
        private IEnumerable<QueueRow> People()
        {
            var flows = Get<PeopleWorkflows>();
            var all = flows.All();
            var planned = flows.Planned();
            foreach (var p in planned)
            {
                yield return Of(p, all.FirstOrDefault(f => f.Id == p.Flow));
            }
            var listed = planned.Select(p => p.Run?.Id).ToHashSet();
            foreach (var (f, r) in all.SelectMany(f => f.Runs.Where(r => !listed.Contains(r.Id)).Select(r => (f, r))))
            {
                yield return Of(f, r);
            }
            var see = Get<Roles>().Reach(Who.Of(context.User), Permissions.AdView);
            foreach (var plan in Get<Offboarding>().Read().Plans.Where(p => OffboardingApi.Covers(see, p.Dn)))
            {
                foreach (var stage in plan.Stages)
                {
                    yield return Of(plan, stage);
                }
            }
        }

        private static string KindOf(PeopleFlow? flow) => flow?.Steps.FirstOrDefault()?.Kind == "create" ? "create" : "person";

        private static string How(FlowRun run) => run.State != "failed" ? ""
            : run.Resolved is { } by ? $"marked as resolved by {by}"
            : run.Steps.FirstOrDefault(s => s.State == "failed") is { } s ? $"at {s.Label}" : "";

        // What a workflow run for a person failed with.
        private static List<QueueError> WhyOf(FlowRun run) => run.State == "failed" && run.Resolved is null && run.Steps.FirstOrDefault(s => s.State == "failed")?.Detail is { Length: > 0 } why ? [new QueueError(null, why)] : [];

        private QueueRow Of(PlannedRun p, PeopleFlow? flow)
        {
            var mine = Mine(context, p);
            var row = new QueueRow
            {
                Id = $"{Planned}:{p.Id}", State = Scheduled, Name = p.FlowName, Kind = KindOf(flow), On = p.Name, By = p.Run?.By is { Length: > 0 } by ? by : p.By.Name, At = p.When, Person = true, User = p.User,
                Detail = flow is null ? "the workflow was deleted" : "once, on this date",
            };
            return p.State switch
            {
                "scheduled" => row with { Can = mine ? flow is { On: true } ? ["now", "cancel"] : ["cancel"] : [] },
                "running" => row with { State = Running, Detail = "" },
                "cancelled" => row with { State = Stopped, Detail = "cancelled" },
                "failed" when p.Run is { Resolved: null } run => row with { State = Failed, At = run.At, Detail = How(run), Errors = WhyOf(run), Can = mine ? flow is { On: true } ? ["retry", "resolve"] : ["resolve"] : [] },
                _ => row with { State = Done, At = p.Run?.At ?? p.When, Detail = p.Run is { } ran ? How(ran) : "" },
            };
        }

        private QueueRow Of(PeopleFlow flow, FlowRun run) => new()
        {
            Id = $"{Person}:{run.Id}", State = run.State == "failed" && run.Resolved is null ? Failed : Done, Name = flow.Name, Kind = KindOf(flow), On = run.UserName ?? run.User ?? "A new user", By = run.By, At = run.At, Person = true, User = run.User,
            Detail = How(run), Can = run.State == "failed" && run.Resolved is null && Mine(context, run) ? ["resolve"] : [], Errors = WhyOf(run),
        };

        private QueueRow Of(OffboardPlan p, OffboardStage s)
        {
            var may = Access.Can(context, Permissions.AdEnable) && OffboardingApi.Covers(Get<Roles>().Reach(Who.Of(context.User), Permissions.AdEnable), p.Dn);
            var next = may && Offboarding.Next(p)?.N == s.N;
            var days = s.N == 2 ? p.Days2 : p.Days3;
            var row = new QueueRow
            {
                Id = $"{Stage}:{p.Username}~{s.N.ToString(CultureInfo.InvariantCulture)}", State = Scheduled, Name = StageNames[Math.Clamp(s.N, 1, StageNames.Length) - 1], Kind = s.N == 3 ? "delete" : "offboard",
                On = p.Name.Length > 0 ? p.Name : p.Username, By = s.RanBy ?? p.By.Name, At = s.Ran ?? s.At, Person = true, User = p.Username,
                Detail = s.N == 1 ? "on the last day" : $"{days} days after the last day",
            };
            var wrong = s.Results.FirstOrDefault(r => r.State == Offboarding.Failed);
            return s.State switch
            {
                Offboarding.Scheduled => row with { Can = next ? ["now", "cancel"] : [] },
                Offboarding.Running => row with { State = Running, Detail = "" },
                Offboarding.Failed => row with { State = Failed, Detail = wrong is not null ? $"at {StepLabel(wrong.Key)}" : "", Errors = wrong?.Detail is { Length: > 0 } why ? [new QueueError(null, why)] : [], Can = next ? ["retry", "cancel"] : [] },
                Offboarding.Cancelled => row with { State = Stopped, Detail = "cancelled" },
                _ => row with { State = Done, Detail = "" },
            };
        }

        private static string StepLabel(string key) => Offboarding.Steps.FirstOrDefault(s => s.Key == key)?.Label ?? key;

        // --- One line in full ---

        private static object StepOf(string name, string state, string? note = null, int done = 0, int of = 0, string? text = null, string? limits = null) => new { name, state, note, done, of, text, limits };

        public object? Detail(string from, string id)
        {
            switch (from)
            {
                case Run when history.Find(id) is { } run && Shows(run):
                    return RunDetail(run);
                case Device when seesDevices && devices.Read(all => all.FirstOrDefault(j => j.Id == id && j.Kind != DeviceJobs.ByJob)) is { } j && Of(j) is { } row:
                    return new
                    {
                        row,
                        steps = j.Steps.Select((s, i) =>
                        {
                            var ran = j.Targets.Where(t => t.Steps.Count > i).ToList();
                            var good = ran.Count(t => t.Steps[i] is { Exit: 0, TimedOut: false });
                            var state = ran.Count > good ? Failed : ran.Count > 0 && !j.Targets.Any(Going) ? Done : j.Targets.Any(t => t.State == DeviceJobs.Running) ? Running : j.Targets.Any(Going) ? Queued : Skipped;
                            return StepOf(s.Title, state, null, good, j.Targets.Count, Images.Shown(s.Text), $"{(s.Language == "cmd" ? "Command Prompt" : "PowerShell")}, time limit {s.Minutes} min");
                        }).ToList(),
                        computers = Computers([j.Id]),
                    };
                case FromJob when seesJobs && jobs.Find(id) is { } job && Next(job) is { } row:
                    return new { row, steps = job.Steps.Select(s => StepOf(jobs.Title(s), "")).ToList(), computers = Array.Empty<object>() };
                case FromWorkflow when seesFlows && workflows.Find(id) is { } w && Next(w) is { } row:
                    return new { row, steps = workflows.StepWords(w).Select(s => StepOf(s, "")).ToList(), computers = Array.Empty<object>() };
                case Planned when seesPeople && Get<PeopleWorkflows>().Planned().FirstOrDefault(p => p.Id == id) is { } p:
                    var flow = Get<PeopleWorkflows>().Find(p.Flow);
                    var values = new Dictionary<string, string>(p.Values, StringComparer.OrdinalIgnoreCase) { ["Logon name"] = p.User ?? "", ["Name"] = p.Name };
                    return new
                    {
                        row = Of(p, flow),
                        // How each step went once it ran; until then, what each will do with the values given.
                        steps = p.Run is { } ran ? Steps(ran) : (flow?.Steps ?? []).Select(s => StepOf(PeopleWorkflows.KindOf(s.Kind).Label, "", PeopleWorkflows.Fill(PeopleWorkflows.Sentence(s), values))).ToList(),
                        computers = Array.Empty<object>(),
                        about = p.State == "scheduled" ? $"Scheduled by {p.By.Name}. It runs with their permissions at that time." : null,
                    };
                case Person when seesPeople && Get<PeopleWorkflows>().All().SelectMany(f => f.Runs.Select(r => (Flow: f, Run: r))).FirstOrDefault(x => x.Run.Id == id) is { Run: not null } found:
                    return new { row = Of(found.Flow, found.Run), steps = Steps(found.Run), computers = Array.Empty<object>() };
                case Stage when seesPeople && id.LastIndexOf('~') is > 0 and var at && Get<Offboarding>().Find(id[..at]) is { } plan
                        && OffboardingApi.Covers(Get<Roles>().Reach(Who.Of(context.User), Permissions.AdView), plan.Dn) && plan.Stages.FirstOrDefault(s => s.N.ToString(CultureInfo.InvariantCulture) == id[(at + 1)..]) is { } stage:
                    return new
                    {
                        row = Of(plan, stage),
                        steps = stage.Steps.Select(k => stage.Results.FirstOrDefault(r => r.Key == k) is { } r ? StepOf(StepLabel(k), r.State, r.Detail) : StepOf(Offboarding.Line(plan, k), "")).ToList(),
                        computers = Array.Empty<object>(),
                        about = stage.State == Offboarding.Scheduled ? $"Saved by {plan.By.Name}. It runs with their permissions at that time." : null,
                    };
                default:
                    return null;
            }
        }

        private static List<object> Steps(FlowRun run) => [.. run.Steps.Select(s => StepOf(s.Label, s.State, s.Detail))];

        private object RunDetail(JobRun run)
        {
            var together = history.Of(run.Job).Where(r => Together(run, r, runner)).ToList();
            var sent = run.Steps.Select(s => s.Device).OfType<string>().Distinct().ToDictionary(d => d, Targets);
            Dictionary<string, int> at = [];
            var steps = run.Steps.Select(s =>
            {
                if (s.Device is null || sent[s.Device] is not { Count: > 0 } targets)
                {
                    return StepOf(s.Title, s.State, s.Note);
                }
                // Its part of what each computer reported, as steps go out together.
                var from = at.GetValueOrDefault(s.Device);
                at[s.Device] = from + s.Parts;
                var good = targets.Count(t => t.Steps.Count >= from + s.Parts && t.Steps.Skip(from).Take(s.Parts).All(x => x is { Exit: 0, TimedOut: false }));
                return StepOf(s.Title, s.State, s.Note, s.State == JobRunner.Running ? targets.Count(t => !Going(t)) : good, targets.Count);
            }).ToList();
            return new
            {
                row = Of(run, Math.Max(run.By == JobRunner.BySchedule ? run.Times : 1, together.Count)),
                steps, computers = Computers([.. sent.Keys]), why = run.State == JobRunner.Failed ? run.Problem : null,
            };
        }

        // Each computer once, as the last thing sent to it went, with every step it ran and the Devices job to read what that wrote from. The ones that failed are first.
        private List<object> Computers(List<string> sent) => !seesDevices ? [] :
        [
            .. sent.SelectMany(d => TitlesOf(d) is var titles ? Targets(d).Select(t => (Device: d, Titles: titles, Target: t)) : []).Where(x => !hidden.Contains(x.Target.Client)).GroupBy(x => x.Target.Client)
                .Select(g => (Last: g.Last().Target, Steps: g.SelectMany(x => x.Target.Steps.Select((s, i) => new { device = x.Device, i, title = x.Titles.ElementAtOrDefault(i) ?? $"Step {i + 1}", exit = s.Exit, seconds = s.Seconds, timedOut = s.TimedOut })).ToList()))
                .OrderBy(x => Bad(x.Last) ? 0 : Going(x.Last) ? 1 : 2).ThenBy(x => x.Last.Computer, StringComparer.OrdinalIgnoreCase)
                .Select(x => new { client = x.Last.Client, name = x.Last.Computer, state = x.Last.State, problem = x.Last.Problem, finished = x.Last.Finished, steps = x.Steps }),
        ];
    }
}
