namespace RabbidLab.Server;

/// <summary>the saved jobs, JobRunner runs them</summary>
public sealed partial class Jobs(
    DataFolder folder,
    TimeProvider clock,
    DeviceScripts scripts,
    DeviceApps apps,
    Clients clients,
    DeviceGroups groups,
    SoftwareGroups softwareGroups,
    SetupStore setups,
    Images images)
{
    // what a step does, scan and wake run on this server
    public const string RunScript = "script";
    public const string Updates = "updates";
    public const string Restart = "restart";
    public const string Shutdown = "shutdown";
    public const string Install = "install";
    public const string InstallGroup = "swgroup";
    public const string GpUpdate = "gpupdate";
    public const string Message = "message";
    public const string Scan = "scan";
    public const string Wake = "wake";
    public const string BitLocker = "bitlocker";
    public const string PowerPlan = "power";
    public const string RemoveApps = "apps";
    public const string Reimage = "reimage"; // erases the whole computer

    // when a restart step restarts
    public const string IfPending = "pending";
    public const string Always = "always";

    // what the setup steps can be set to, the first one is the default
    public const string KeyInAd = "ad";
    public static readonly IReadOnlyList<string> Plans = ["balanced", "high"];
    public static readonly IReadOnlyList<string> AppSets = ["consumer", "all"];

    // when something goes wrong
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

    private readonly JsonFile<JobsFile> file = folder.Json<JobsFile>("jobs.json", JsonStyle.Indented);

    // WorkflowJobs turns old files into jobs and needs the raw one
    internal JsonFile<JobsFile> File => file;

    public IReadOnlyList<Job> All()
    {
        lock (file.Gate)
        {
            return [.. file.Read().Jobs.OrderBy(job => job.Name, StringComparer.OrdinalIgnoreCase)];
        }
    }

    public Job? Find(string? id)
    {
        lock (file.Gate)
        {
            return file.Read().Jobs.FirstOrDefault(job => job.Id == id);
        }
    }

    /// <summary>jobs with this script in a step</summary>
    public IReadOnlyList<Job> Using(string script) => WithStep(step => step.Kind == RunScript && step.Pick == script);

    /// <summary>jobs that install this package by itself, not in a software group</summary>
    public IReadOnlyList<Job> Installing(string app) => WithStep(step => step.Kind == Install && step.Pick == app);

    /// <summary>jobs that scan the network</summary>
    public IReadOnlyList<Job> Scanning() => WithStep(step => step.Kind == Scan);

    private List<Job> WithStep(Func<JobPart, bool> fits) => [.. All().Where(job => job.Steps.Any(fits))];

    /// <summary>add or change a job, an import brings its own id for a new one</summary>
    public (Job? Job, string? Problem) Save(JobForm form, string by, string? newId = null)
    {
        if (Problem(form) is { } problem)
        {
            return (null, problem);
        }

        var name = form.Name!.Trim();
        lock (file.Gate)
        {
            var saved = file.Read();
            if (saved.Jobs.Any(other => other.Id != form.Id && string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return (null, $"A job named {name} already exists.");
            }

            var now = clock.GetUtcNow().UtcDateTime;
            var job = saved.Jobs.FirstOrDefault(old => old.Id == form.Id);
            if (job is null)
            {
                if (!string.IsNullOrEmpty(form.Id))
                {
                    return (null, "That job no longer exists.");
                }

                if (saved.Jobs.Count >= MaxJobs)
                {
                    return (null, $"You can have up to {MaxJobs} jobs.");
                }

                job = new Job { Id = newId ?? Ids.New(), Made = now };
                saved.Jobs.Add(job);
            }

            Fill(job, form);
            job.By = by;
            job.Changed = now;
            file.Save(saved);
            return (job, null);
        }
    }

    // only called once Problem has nothing to say
    private void Fill(Job job, JobForm form)
    {
        FillSchedule(job, form);

        var about = form.About?.Trim();
        job.Name = form.Name!.Trim();
        job.About = string.IsNullOrEmpty(about) ? null : about;
        job.On = form.On ?? true;
        job.Steps = [.. form.Steps!.Select(Kept)];

        var (inGroups, single) = On(form);
        job.Groups = inGroups;
        job.Clients = single;
        job.If = form.If ?? RunsOn.Always;
        job.IfText = RunsOn.Kept(form.If, form.IfText);

        job.Busy = form.Busy ?? Skip;
        job.Offline = form.Offline ?? Wait;
        job.Fails = form.Fails ?? Stop;
        job.Alert = form.Alert ?? true;

        // a retry would erase the computer all over again
        job.Retry = Reimages(job.Steps) ? 0 : form.Retry ?? 0;
    }

    private static void FillSchedule(Job job, JobForm form)
    {
        var when = form.When!;
        var at = JobSchedule.HasTime(when) ? form.At! : "00:00";
        var date = when == JobSchedule.Once ? form.Date : null;
        var day = Math.Clamp(form.Day ?? 0, 0, 6);
        var monthDay = when == JobSchedule.Monthly ? form.MonthDay! : "1";
        var ends = JobSchedule.Repeats(when) ? form.Ends ?? JobSchedule.Never : JobSchedule.Never;

        var sameTime = job.When == when && job.At == at && job.Date == date;
        var sameDay = job.Day == day && job.MonthDay == monthDay;
        if (!sameTime || !sameDay || job.Ends != ends)
        {
            // new schedule, so the count of runs starts over
            job.Runs = 0;
            job.LastSlot = null;
            job.Skips = [];
        }

        job.When = when;
        job.At = at;
        job.Date = date;
        job.Day = day;
        job.MonthDay = monthDay;
        job.Ends = ends;
        job.Until = ends == JobSchedule.OnDate ? form.Until : null;
        job.Times = ends == JobSchedule.AfterRuns ? form.Times!.Value : 10;
    }

    /// <summary>move the one group of an old file into the list</summary>
    public void GroupToGroups()
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var old = saved.Jobs.Where(job => job.Group is not null).ToList();
            foreach (var job in old)
            {
                job.Groups = [job.Group!];
                job.Clients = []; // null here would mean every computer to an older version
                job.Group = null;
            }

            if (old.Count > 0)
            {
                file.Save(saved);
            }
        }
    }

    public Job? TurnOn(string id, bool on) => Change(id, job => job.On = on);

    /// <summary>the schedule started it for this due time</summary>
    public void Started(string id, string slot) => Change(id, job =>
    {
        job.LastSlot = slot;
        job.Runs++;
    });

    /// <summary>the schedule let this due time go by</summary>
    public void Passed(string id, string slot) => Change(id, job =>
    {
        job.LastSlot = slot;
        job.Skips.Remove(slot);
    });

    /// <summary>skip just the next run, false when there isn't one</summary>
    public bool SkipNext(string id)
    {
        var skipped = false;
        Change(id, job =>
        {
            var now = clock.GetLocalNow().DateTime;
            if (!job.On || JobSchedule.NextSlot(job, now) is not { } next)
            {
                return;
            }

            var yesterday = JobSchedule.Slot(now.AddDays(-1));
            var recent = job.Skips.Where(slot => string.CompareOrdinal(slot, yesterday) > 0);
            job.Skips = [.. recent, JobSchedule.Slot(next)];
            skipped = true;
        });
        return skipped;
    }

    public Job? Delete(string id)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var job = saved.Jobs.FirstOrDefault(job => job.Id == id);
            if (job is null)
            {
                return null;
            }

            saved.Jobs.Remove(job);
            file.Save(saved);
            return job;
        }
    }

    private Job? Change(string id, Action<Job> change)
    {
        lock (file.Gate)
        {
            var saved = file.Read();
            var job = saved.Jobs.FirstOrDefault(job => job.Id == id);
            if (job is null)
            {
                return null;
            }

            change(job);
            file.Save(saved);
            return job;
        }
    }
}
