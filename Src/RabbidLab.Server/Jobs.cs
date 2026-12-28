using System.Security.Cryptography;
using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>One step of a job. Pick is what the step works with: a script's, app's, software group's or setup's id, a message's text, or for a restart "pending" or "always". A scan keeps its ranges and settings in Scan.</summary>
public sealed class JobPart
{
    public string Kind { get; set; } = Jobs.RunScript;
    public string? Pick { get; set; }
    public ScanStep? Scan { get; set; }

    /// <summary>What a script's options are set to (ScriptOptions.cs), or how a Reimage step treats user files and people signed in (Installs.cs).</summary>
    public Dictionary<string, List<string>>? Set { get; set; }
}

/// <summary>A job (Automation, Jobs): steps that run in order on computers or on this server: by hand, on a schedule, or when a workflow starts it (Workflows.cs).</summary>
public sealed class Job : IRunsOn
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? About { get; set; }
    public bool On { get; set; } = true;
    public List<JobPart> Steps { get; set; } = [];

    /// <summary>The groups it runs on, each with the groups inside it, and the computers added one by one. Both null means every computer; both empty means none.</summary>
    public List<string>? Groups { get; set; }
    public List<string>? Clients { get; set; }

    /// <summary>Of those computers, only the ones that match (RunsOn).</summary>
    public string If { get; set; } = RunsOn.Always;
    public string? IfText { get; set; }

    /// <summary>From when a job had one group: read once (Jobs.GroupToGroups).</summary>
    public string? Group { get; set; }

    // When it runs (JobSchedule). At is HH:mm. Date is the day of a job that runs once, Day the day of a weekly one (0 is Sunday), MonthDay the day of a monthly one.
    public string When { get; set; } = JobSchedule.Daily;
    public string At { get; set; } = "02:00";
    public string? Date { get; set; }
    public int Day { get; set; }
    public string MonthDay { get; set; } = "1";

    // When a repeating job stops: never, after the day Until, or after Times runs.
    public string Ends { get; set; } = JobSchedule.Never;
    public string? Until { get; set; }
    public int Times { get; set; } = 10;

    /// <summary>If the run before is still going when this one is due: skip this one, or queue it after.</summary>
    public string Busy { get; set; } = Jobs.Skip;

    /// <summary>How many times a failed run is tried again, 5 minutes apart.</summary>
    public int Retry { get; set; }

    /// <summary>A computer that is off: it runs the steps when it comes back online, or skips them this time.</summary>
    public string Offline { get; set; } = Jobs.Wait;

    /// <summary>A step that fails on a computer: the steps after it don't run there, or run all the same.</summary>
    public string Fails { get; set; } = Jobs.Stop;

    /// <summary>Whether a failed run sends the alert A job fails.</summary>
    public bool Alert { get; set; } = true;

    public string? By { get; set; }
    public DateTime Made { get; set; }
    public DateTime Changed { get; set; }

    /// <summary>How many times the schedule has started it, for a job that ends after a number of runs.</summary>
    public int Runs { get; set; }

    /// <summary>The due time it last ran for, so the same time never runs twice.</summary>
    public string? LastSlot { get; set; }

    /// <summary>Due times to come that someone chose to skip.</summary>
    public List<string> Skips { get; set; } = [];
}

public sealed class JobsFile
{
    public List<Job> Jobs { get; set; } = [];
}

/// <summary>What the page sends to add or change a job. Run asks for a run as soon as it is saved. Count is how many computers it erases, typed, for a job that reimages many. All asks for every computer, in place of Groups and Clients.</summary>
public sealed record JobForm(string? Id, string? Name, string? About, bool? On, List<JobPart>? Steps, string? When, string? At, string? Date, int? Day, string? MonthDay,
    string? Ends, string? Until, int? Times, string? Busy, int? Retry, string? Offline, bool? Alert, bool Run = false, string? Fails = null, bool All = false, List<string>? Groups = null, List<string>? Clients = null, int? Count = null,
    string? If = null, string? IfText = null);

/// <summary>The jobs, kept in jobs.json: adding, changing and deleting them, and what they do in words. Running them is JobRunner's.</summary>
public sealed class Jobs(DataFolder folder, TimeProvider clock, DeviceScripts scripts, DeviceApps apps, Clients clients, DeviceGroups groups, SoftwareGroups swgroups, SetupStore setups, Images images)
{
    // What a step can do. Scan and Wake run on this server; the rest run on each computer.
    public const string RunScript = "script";
    public const string Updates = "updates";
    public const string Restart = "restart";
    public const string Shutdown = "shutdown";
    public const string Install = "install";
    public const string InstallGroup = "swgroup"; // a software group's packages, in its order
    public const string GpUpdate = "gpupdate";
    public const string Message = "message";
    public const string Scan = "scan";
    public const string Wake = "wake";
    public const string BitLocker = "bitlocker";
    public const string PowerPlan = "power";
    public const string RemoveApps = "apps";
    public const string Reimage = "reimage"; // erases the computer, installs a setup's image and runs its steps

    // A restart step restarts only when Windows is waiting for one, or always.
    public const string IfPending = "pending";
    public const string Always = "always";

    // What the setup steps (SetupActions) do: BitLocker keeps its recovery key in Active Directory; the power plan is Balanced, never sleeping on power, or High performance;
    // Remove built-in apps takes games and consumer apps, or everything but the Store and system apps.
    public const string KeyInAd = "ad";
    public static readonly IReadOnlyList<string> Plans = ["balanced", "high"];
    public static readonly IReadOnlyList<string> AppSets = ["consumer", "all"];

    // What happens when something goes wrong (Job.Busy, Job.Offline, Job.Fails, Job.Retry).
    public const string Skip = "skip";
    public const string Queue = "queue";
    public const string Wait = "wait";
    public const string Stop = "stop";
    public const string GoOn = "goon";
    public static readonly IReadOnlyList<int> Retries = [0, 1, 3];

    public const int MaxJobs = 200;
    public const int MaxSteps = 20;
    public const int MaxName = 80;
    public const int MaxAbout = 200;
    public const int MaxPicked = 500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly JsonFile<JobsFile> file = folder.Json<JobsFile>("jobs.json", Json);

    /// <summary>The file itself, for turning what other versions kept into jobs (WorkflowJobs.cs).</summary>
    internal JsonFile<JobsFile> File => file;

    /// <summary>Whether a step runs on each computer, rather than on this server.</summary>
    public static bool RunsOnComputers(string kind) => kind is not (Scan or Wake);

    /// <summary>Whether a job works on computers at all. One that only scans the network doesn't.</summary>
    public static bool UsesComputers(Job job) => job.Steps.Any(s => s.Kind != Scan);

    /// <summary>Whether a job does nothing but scan the network: Network's Scan now runs these, and they are changed in their own window.</summary>
    public static bool OnlyScans(Job job) => job.Steps.Count > 0 && job.Steps.All(s => s.Kind == Scan);

    /// <summary>Whether these steps erase the computers they run on.</summary>
    public static bool Reimages(IEnumerable<JobPart> steps) => steps.Any(s => s.Kind == Reimage);

    /// <summary>Whether a job has no computers of its own: only workflows run it.</summary>
    public static bool Nowhere(IRunsOn on) => on is { Groups.Count: 0, Clients.Count: 0 };

    /// <summary>The jobs a library script is a step of.</summary>
    public IReadOnlyList<Job> Using(string script) => [.. All().Where(j => j.Steps.Any(s => s.Kind == RunScript && s.Pick == script))];

    /// <summary>The jobs that install a package by itself.</summary>
    public IReadOnlyList<Job> Installing(string app) => [.. All().Where(j => j.Steps.Any(s => s.Kind == Install && s.Pick == app))];

    /// <summary>The jobs that scan the network, in a step or as all they do.</summary>
    public IReadOnlyList<Job> Scanning() => [.. All().Where(j => j.Steps.Any(s => s.Kind == Scan))];

    public IReadOnlyList<Job> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Jobs.OrderBy(j => j.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public Job? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Jobs.FirstOrDefault(j => j.Id == id);
        }
    }

    /// <summary>Adds a job, or changes the one with this id. make: the id a new one gets, from an import. Returns the job, or why it can't be saved.</summary>
    public (Job? Job, string? Problem) Save(JobForm form, string by, string? make = null)
    {
        if (Problem(form) is { } problem)
        {
            return (null, problem);
        }
        var name = form.Name!.Trim();
        lock (file.Gate)
        {
            var f = file.Read();
            if (f.Jobs.Any(j => j.Id != form.Id && string.Equals(j.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A job named {name} already exists.");
            }
            var job = f.Jobs.FirstOrDefault(j => j.Id == form.Id);
            if (job is null && !string.IsNullOrEmpty(form.Id))
            {
                return (null, "That job no longer exists.");
            }
            if (job is null && f.Jobs.Count >= MaxJobs)
            {
                return (null, $"You can have up to {MaxJobs} jobs.");
            }
            if (job is null)
            {
                job = new Job { Id = make ?? NewId(), Made = clock.GetUtcNow().UtcDateTime };
                f.Jobs.Add(job);
            }
            Fill(job, form);
            job.By = by;
            job.Changed = clock.GetUtcNow().UtcDateTime;
            file.Save(f);
            return (job, null);
        }
    }

    // Why a job can't be saved as the page sent it, or null when it can.
    private string? Problem(JobForm form)
    {
        var name = form.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return "Name is required.";
        }
        if (name.Length > MaxName)
        {
            return $"Names can be up to {MaxName} characters.";
        }
        if ((form.About?.Trim().Length ?? 0) > MaxAbout)
        {
            return $"The description can be up to {MaxAbout} characters.";
        }
        var steps = form.Steps ?? [];
        if (steps.Count == 0)
        {
            return "Add at least one step.";
        }
        if (steps.Count > MaxSteps)
        {
            return $"Jobs can have up to {MaxSteps} steps.";
        }
        foreach (var step in steps)
        {
            if (StepProblem(step) is { } problem)
            {
                return problem;
            }
        }
        if (!form.All && steps.Any(s => s.Kind != Scan))
        {
            var (inGroups, single) = On(form);
            if (form.Groups?.Any(id => groups.Find(id) is null) == true)
            {
                return "One of the groups no longer exists. Remove it from the job.";
            }
            if (single!.Count > MaxPicked)
            {
                return $"You can add up to {MaxPicked} computers one by one. Add a group for more.";
            }
            if (inGroups!.Count + single.Count == 0 && form.When != JobSchedule.Manual && form.On != false)
            {
                return "Add at least one computer or group.";
            }
        }
        if (Reimages(steps))
        {
            if (steps.Count(s => s.Kind == Reimage) > 1)
            {
                return "A job can have one Reimage step.";
            }
            if (form.All && !RunsOn.Narrows(form.If))
            {
                return "Add the computers or groups to reimage. A job that reimages cannot run on every computer.";
            }
        }
        return RunsOn.Problem(form.If, form.IfText) ?? WhenProblem(form) ?? WrongProblem(form);
    }

    /// <summary>Why a step can't be kept as it is, or null when it can. Imaging's setups check their steps here too.</summary>
    public string? StepProblem(JobPart step)
    {
        var pick = step.Pick?.Trim();
        switch (step.Kind)
        {
            case BitLocker or PowerPlan or RemoveApps:
                return null; // their settings are taken as they are kept (Kept)
            case RunScript when scripts.Find(pick) is null:
                return "Select a script for each Run a script step.";
            case RunScript:
                return ScriptOptions.Problem(scripts.Find(pick)!, step.Set);
            case Reimage when setups.Find(pick) is not { } setup:
                return "Select a setup for the Reimage step.";
            case Reimage when images.Find(setups.Find(pick)!.Image) is null:
                return $"The setup {setups.Find(pick)!.Name} has no image to install. Select one on its page under Imaging.";
            case Reimage:
                return Installs.SetProblem(step.Set);
            case Install when apps.Find(pick) is null:
                return "Select a package for each Install software step.";
            case InstallGroup when swgroups.Find(pick) is null:
                return "Select a software group for each Install a software group step.";
            case Message:
                return DeviceActions.MessageProblem(pick);
            case Scan:
                return ScanSteps.Problem(step.Scan);
            case Install or InstallGroup or Restart or Updates or Shutdown or GpUpdate or Wake:
                return null;
            default:
                return "One of the steps is not something a job can do.";
        }
    }

    private string? WhenProblem(JobForm form)
    {
        var when = form.When ?? "";
        if (!JobSchedule.Whens.Contains(when))
        {
            return "Select when the job runs.";
        }
        var time = JobSchedule.Time(form.At);
        if (JobSchedule.HasTime(when) && time is null)
        {
            return "Enter the time as HH:mm, for example 02:00.";
        }
        var now = clock.GetLocalNow().DateTime;
        if (when == JobSchedule.Once)
        {
            if (JobSchedule.Day(form.Date) is not { } day)
            {
                return "Select the day it runs.";
            }
            if (day + time!.Value <= now)
            {
                return "Select a day and time that haven't passed.";
            }
        }
        if (when == JobSchedule.Monthly && !JobSchedule.IsMonthDay(form.MonthDay ?? ""))
        {
            return "Select the day of the month it runs.";
        }
        if (!JobSchedule.Repeats(when))
        {
            return null;
        }
        var ends = form.Ends ?? JobSchedule.Never;
        if (ends is not (JobSchedule.Never or JobSchedule.OnDate or JobSchedule.AfterRuns))
        {
            return "Select when the job stops.";
        }
        if (ends == JobSchedule.OnDate && (JobSchedule.Day(form.Until) is not { } until || until < now.Date))
        {
            return "Select the last day it runs, today or later.";
        }
        if (ends == JobSchedule.AfterRuns && form.Times is not (>= 1 and <= 9999))
        {
            return "Enter how many times it runs, from 1 to 9,999.";
        }
        return null;
    }

    private static string? WrongProblem(JobForm form)
    {
        var busy = form.Busy ?? Skip;
        var offline = form.Offline ?? Wait;
        var retry = form.Retry ?? 0;
        if (busy is not (Skip or Queue) || (form.Fails ?? Stop) is not (Stop or GoOn) || offline is not (Wait or Skip) || !Retries.Contains(retry))
        {
            return "Select what happens when something goes wrong.";
        }
        return null;
    }

    // Puts what the page sent into the job. A changed schedule starts its count of runs again.
    private void Fill(Job job, JobForm form)
    {
        var when = form.When!;
        var timed = JobSchedule.HasTime(when);
        var repeats = JobSchedule.Repeats(when);
        var at = timed ? form.At! : "00:00";
        var date = when == JobSchedule.Once ? form.Date : null;
        var day = Math.Clamp(form.Day ?? 0, 0, 6);
        var monthDay = when == JobSchedule.Monthly ? form.MonthDay! : "1";
        var ends = repeats ? form.Ends ?? JobSchedule.Never : JobSchedule.Never;
        var scheduleChanged = job.When != when || job.At != at || job.Date != date || job.Day != day || job.MonthDay != monthDay || job.Ends != ends;
        if (scheduleChanged)
        {
            job.Runs = 0;
            job.LastSlot = null;
            job.Skips = [];
        }

        job.Name = form.Name!.Trim();
        var about = form.About?.Trim();
        job.About = string.IsNullOrEmpty(about) ? null : about;
        job.On = form.On ?? true;
        job.Steps = [.. form.Steps!.Select(Kept)];
        (job.Groups, job.Clients) = On(form);
        job.If = form.If ?? RunsOn.Always;
        job.IfText = RunsOn.Kept(form.If, form.IfText);

        job.When = when;
        job.At = at;
        job.Date = date;
        job.Day = day;
        job.MonthDay = monthDay;
        job.Ends = ends;
        job.Until = ends == JobSchedule.OnDate ? form.Until : null;
        job.Times = ends == JobSchedule.AfterRuns ? form.Times!.Value : 10;

        job.Busy = form.Busy ?? Skip;
        job.Retry = Reimages(job.Steps) ? 0 : form.Retry ?? 0; // trying again would erase the computer again
        job.Offline = form.Offline ?? Wait;
        job.Fails = form.Fails ?? Stop;
        job.Alert = form.Alert ?? true;
    }

    /// <summary>The groups and computers a form asks for, as a job keeps them: every computer only when it asks for All.</summary>
    public (List<string>? Groups, List<string>? Clients) On(JobForm form) => On(form.All, form.Groups, form.Clients);

    /// <summary>The groups and computers a page asks for, without the ones that no longer exist.</summary>
    public (List<string>? Groups, List<string>? Clients) On(bool all, List<string>? inGroups, List<string>? single) => all ? (null, null)
        : ([.. (inGroups ?? []).Distinct().Where(id => groups.Find(id) is not null)], [.. (single ?? []).Distinct().Where(id => clients.Find(id) is not null)]);

    /// <summary>A job had one group: it goes into the list of them. The list of computers is made too, so an older version never reads the job as one for every computer.</summary>
    public void GroupToGroups()
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var old = f.Jobs.Where(j => j.Group is not null).ToList();
            foreach (var j in old)
            {
                (j.Groups, j.Clients, j.Group) = ([j.Group!], [], null);
            }
            if (old.Count > 0)
            {
                file.Save(f);
            }
        }
    }

    /// <summary>A step as it is kept: only what its kind uses. A restart is "pending" unless it was asked to always restart; a setup step keeps a setting it knows, or its first.</summary>
    public JobPart Kept(JobPart step)
    {
        if (step.Kind == Scan)
        {
            return new JobPart { Kind = Scan, Scan = ScanSteps.Kept(step.Scan!) };
        }
        var pick = step.Pick?.Trim();
        if (step.Kind == Restart)
        {
            pick = pick == Always ? Always : IfPending;
        }
        else if (step.Kind == BitLocker)
        {
            pick = KeyInAd;
        }
        else if (step.Kind == PowerPlan)
        {
            pick = Plans.Contains(pick) ? pick : Plans[0];
        }
        else if (step.Kind == RemoveApps)
        {
            pick = AppSets.Contains(pick) ? pick : AppSets[0];
        }
        else if (step.Kind is Updates or Shutdown or GpUpdate or Wake || string.IsNullOrEmpty(pick))
        {
            pick = null;
        }
        return new JobPart { Kind = step.Kind, Pick = pick, Set = step.Kind == RunScript ? ScriptOptions.Kept(scripts.Find(pick), step.Set) : step.Kind == Reimage ? Installs.Kept(step.Set) : null };
    }

    public Job? TurnOn(string id, bool on) => Change(id, job => job.On = on);

    /// <summary>The schedule started the job for this due time.</summary>
    public void Started(string id, string slot) => Change(id, job =>
    {
        job.LastSlot = slot;
        job.Runs++;
    });

    /// <summary>The schedule passed over this due time: the run before was still going, or someone chose to skip it.</summary>
    public void Passed(string id, string slot) => Change(id, job =>
    {
        job.LastSlot = slot;
        job.Skips.Remove(slot);
    });

    /// <summary>The next run doesn't happen; the ones after it do. False when it has none.</summary>
    public bool SkipNext(string id)
    {
        var skipped = false;
        Change(id, job =>
        {
            if (job.On && JobSchedule.NextSlot(job, clock.GetLocalNow().DateTime) is { } next)
            {
                var past = JobSchedule.Slot(clock.GetLocalNow().DateTime.AddDays(-1));
                job.Skips = [.. job.Skips.Where(s => string.CompareOrdinal(s, past) > 0), JobSchedule.Slot(next)];
                skipped = true;
            }
        });
        return skipped;
    }

    public Job? Delete(string id)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var job = f.Jobs.FirstOrDefault(j => j.Id == id);
            if (job is null)
            {
                return null;
            }
            f.Jobs.Remove(job);
            file.Save(f);
            return job;
        }
    }

    /// <summary>A step in words, as the lists and the side panel show it.</summary>
    public string Title(JobPart step) => Title(step, scripts.Find, id => apps.Find(id)?.Name, swgroups.Find, id => setups.Find(id)?.Name);

    public static string Title(JobPart step, Func<string?, DeviceScript?> script, Func<string?, string?> app, Func<string?, SoftwareGroup?> group, Func<string?, string?> setup) => step.Kind switch
    {
        RunScript => script(step.Pick) is { } s ? ScriptOptions.Title(s, step.Set) : "(deleted script)",
        Install => $"Install {app(step.Pick) ?? "(deleted app)"}",
        InstallGroup => group(step.Pick) is { } g ? $"Install {g.Name} ({g.Apps.Count} package{(g.Apps.Count == 1 ? "" : "s")})" : "Install (deleted software group)",
        Message => "Send a message",
        Restart when step.Pick == Always => "Restart",
        Restart => "Restart if a restart is pending",
        Updates => "Install Windows updates",
        Shutdown => "Shut down",
        GpUpdate => "Refresh Group Policy",
        Scan => $"Scan {ScanSteps.Label(step.Scan?.Targets ?? [])}",
        BitLocker => "Turn on BitLocker",
        PowerPlan => step.Pick == "high" ? "Set the power plan to High performance" : "Set the power plan to Balanced, never sleep on power",
        RemoveApps => step.Pick == "all" ? "Remove built-in apps, all but the Store and system apps" : "Remove built-in games and consumer apps",
        Reimage => $"Reimage with {setup(step.Pick) ?? "(deleted setup)"}",
        Wake => "Wake computers up",
        _ => "(deleted step)",
    };

    /// <summary>The computers a job runs on now, each once: the approved ones in its groups and the groups inside them, and the ones added to it, that match its condition.</summary>
    public IReadOnlyList<Client> Targets(IRunsOn on) => [.. clients.All().Where(c => c.Approved is not null && Takes(on, c))];

    /// <summary>Whether a computer is one a job runs on, or one that can start a workflow.</summary>
    public bool Takes(IRunsOn on, Client c) => Picked(on, c) && RunsOn.Matches(on, c);

    private bool Picked(IRunsOn on, Client c) => RunsOn.Everywhere(on) || on.Clients?.Contains(c.Id) == true || Grouped(on, c);

    private bool Grouped(IRunsOn on, Client c) => on.Groups is { Count: > 0 } its && groups.Chain(c).Any(its.Contains);

    /// <summary>How many computers a job erases: the ones it runs on, without the servers it leaves alone. None when it reimages nothing.</summary>
    public int Erases(Job job) => Reimages(job.Steps) ? Targets(job).Count(c => Installs.Never(c) is null) : 0;

    /// <summary>The groups a job reaches: its own and every group inside them, and the ones its computers are in, or all of them. A condition doesn't make it fewer: what matches can change.</summary>
    public IReadOnlyList<string> Reaches(IRunsOn on) => RunsOn.Everywhere(on) ? [.. groups.All().Select(g => g.Id)]
        : [.. (on.Groups ?? []).SelectMany(groups.With).Concat(clients.All().Where(c => Picked(on, c)).Select(groups.Of)).Distinct()];

    /// <summary>The groups a job runs on that still exist.</summary>
    public IReadOnlyList<DeviceGroup> GroupsOf(IRunsOn on) => [.. (on.Groups ?? []).Select(groups.Find).OfType<DeviceGroup>()];

    /// <summary>Where a job runs, in words: its groups, then the computers added to it that are in none of them.</summary>
    public string Where(IRunsOn on)
    {
        if (RunsOn.Everywhere(on))
        {
            return "All computers" + RunsOn.Words(on);
        }
        if (Nowhere(on))
        {
            return "No computers";
        }
        var its = GroupsOf(on);
        var single = clients.All().Where(c => c.Approved is not null && Picked(on, c) && !Grouped(on, c)).ToList();
        List<string> names = [.. its.Where(g => its.All(up => up.Id != g.Parent)).Select(g => g.Name)];
        names.AddRange(single.Count > 3 ? [$"{single.Count} computers"] : single.Select(c => c.Computer));
        return names.Count > 0 ? Reports.And(names) + RunsOn.Words(on) : on.Clients is { Count: > 0 } ? "(removed computers)" : "(deleted group)";
    }

    private Job? Change(string id, Action<Job> change)
    {
        lock (file.Gate)
        {
            var f = file.Read();
            var job = f.Jobs.FirstOrDefault(j => j.Id == id);
            if (job is null)
            {
                return null;
            }
            change(job);
            file.Save(f);
            return job;
        }
    }

    private static string NewId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
}
