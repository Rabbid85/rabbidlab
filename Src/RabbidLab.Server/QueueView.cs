namespace RabbidLab.Server;

/// <summary>the Queue as one person sees it, only what their roles cover</summary>
public sealed partial class QueueView
{
    // state of a line, the page has the same words
    private const string Running = "running";
    private const string Queued = "queued";
    private const string Failed = "failed";
    private const string Scheduled = "scheduled";
    private const string Done = "done";
    private const string Stopped = "stopped";
    private const string Skipped = "skipped";
    private const string Retried = "retried";

    // first half of a line's id
    public const string FromRun = "run";
    public const string FromDevices = "device";
    private const string FromJob = "job";
    private const string FromPerson = "person";

    private const int MostErrors = 2;
    private const int MostNext = 6;
    public const int MostFinished = 500;

    private readonly HttpContext context;
    private readonly bool seesJobs;
    private readonly bool seesDevices;
    private readonly bool seesWorkflows;
    private readonly bool seesPeople;
    private readonly HashSet<string> hidden;
    private readonly PeopleAccess people;
    private readonly Clients clients;
    private readonly ClientCommands commands;
    private readonly JobRunner runner;
    private readonly JobHistory history;
    private readonly DeviceJobs devices;
    private readonly Installs installs;
    private readonly Jobs jobs;
    private readonly Workflows workflows;
    private readonly TimeProvider clock;
    private readonly Dictionary<string, bool> mayChange = [];

    public QueueView(HttpContext context)
    {
        this.context = context;
        seesJobs = JobPermissions.CanSee(context);
        seesDevices = DeviceAccess.SeesJobs(context);
        seesWorkflows = Access.Can(context, Permissions.Workflows);
        seesPeople = Access.Can(context, Permissions.AdView);
        hidden = DeviceGroups.HiddenIds(context);
        people = new PeopleAccess(context);
        clients = Get<Clients>();
        commands = Get<ClientCommands>();
        runner = Get<JobRunner>();
        history = Get<JobHistory>();
        devices = Get<DeviceJobs>();
        installs = Get<Installs>();
        jobs = Get<Jobs>();
        workflows = Get<Workflows>();
        clock = Get<TimeProvider>();
    }

    public bool SeesAnything => seesJobs || seesDevices || seesWorkflows || seesPeople;

    public bool SeesJobs => seesJobs;

    public bool SeesPeople => seesPeople;

    private T Get<T>() where T : notnull => context.RequestServices.GetRequiredService<T>();

    /// <summary>may stop a run or call it resolved</summary>
    public bool Manages(JobRun run) =>
        Access.Can(context, WorkflowOf(run) is null ? Permissions.JobsManage : Permissions.Workflows);

    /// <summary>may run it again</summary>
    public bool MayRepeat(JobRun run)
    {
        if (jobs.Find(run.Job) is { } job)
        {
            return MayChange(job);
        }

        // what's left is a workflow, a setup, or a deleted job and that one stays gone
        var isSetup = run.Job.StartsWith(Imaging.RunPrefix, StringComparison.Ordinal);
        if (WorkflowOf(run) is null && !isSetup)
        {
            return false;
        }

        return Manages(run) && !Jobs.Reimages(run.Parts);
    }

    private static string? WorkflowOf(JobRun run) =>
        run.Job.StartsWith(Workflows.RunPrefix, StringComparison.Ordinal) ? run.Job[Workflows.RunPrefix.Length..] : null;

    private bool MayChange(Job job)
    {
        if (!mayChange.TryGetValue(job.Id, out var may))
        {
            may = JobPermissions.MayChange(context, job);
            mayChange[job.Id] = may;
        }

        return may;
    }

    /// <summary>every line, newest first. since and most are only for what's finished</summary>
    public List<QueueRow> Rows(DateTime? since = null, int most = MostFinished)
    {
        var from = since ?? DateTime.MinValue;
        List<QueueRow> rows = [.. RunRows(from, most)];
        if (seesDevices)
        {
            rows.AddRange(ByHand().Select(DeviceRow).OfType<QueueRow>());
        }

        if (seesJobs)
        {
            rows.AddRange(jobs.All().Select(NextRow).OfType<QueueRow>());
        }

        if (seesPeople)
        {
            rows.AddRange(PersonRows());
        }

        var open = rows.Where(IsOpen);
        var finished = rows.Where(row => !IsOpen(row) && row.At >= from).OrderByDescending(row => row.At).Take(most);
        return [.. open.Concat(finished).OrderByDescending(row => row.At)];
    }

    /// <summary>running, queued or scheduled</summary>
    public static bool IsOpen(QueueRow row) => row.State is Running or Queued or Scheduled;

    /// <summary>every run and job by hand they see, however old</summary>
    public HashSet<string> Ids()
    {
        var runs = history.All().Where(Shows).Select(run => run.Id);
        var byHand = seesDevices ? ByHand().Where(Shows).Select(job => job.Id) : [];
        return [.. runs, .. byHand];
    }

    // what someone started on computers, not what a job sent there
    private List<DeviceJob> ByHand() => devices.Read(all => all.Where(job => job.Kind != DeviceJobs.ByJob).ToList());

    private string NameOf(string client) =>
        clients.Find(client)?.Computer ?? clients.FindGone(client)?.Computer ?? "a removed computer";

    private static string Computers(int count) => PlainText.Count(count, "computer", "computers");

    private static string Offline(int count) => $"{Computers(count)} {(count == 1 ? "is" : "are")} offline";

    private string Offline(List<string> waiting) =>
        waiting.Count == 1 && !hidden.Contains(waiting[0]) ? $"{NameOf(waiting[0])} is offline" : Offline(waiting.Count);

    private static string HowFar(int done, int failed, int queued, int of)
    {
        var text = $"{done} of {of} done";
        if (failed > 0)
        {
            text += $", {failed} failed";
        }

        if (queued > 0)
        {
            text += $", {queued} still queued";
        }

        return text;
    }

    private static string Join(params string[] parts) => string.Join(", ", parts.Where(part => part.Length > 0));

    private static List<string> Only(params string?[] buttons) => [.. buttons.OfType<string>()];
}
