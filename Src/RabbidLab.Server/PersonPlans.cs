namespace RabbidLab.Server;

/// <summary>what's scheduled and what ran for each person</summary>
public sealed class PersonPlans(PersonJobs store, TimeProvider clock)
{
    public const string Scheduled = "scheduled";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";

    /// <summary>a step that had nothing to do</summary>
    public const string Skipped = "skipped";

    public const int MostWaiting = 200;

    private const int KeepNewest = 20;
    private static readonly TimeSpan Keep = TimeSpan.FromDays(30);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public List<PersonPlan> All() => store.Read(file => file.Plans);

    public List<PersonPlan> Waiting() => store.Read(file => file.Plans.Where(plan => plan.Next() is { State: Scheduled }).ToList());

    public PersonPlan? Find(string id) => store.Read(file => file.Plans.Find(plan => plan.Id == id));

    /// <summary>their newest offboarding</summary>
    public PersonPlan? Leaving(string username) => store.Read(file => file.Plans.FindLast(plan => plan.Leaving && IsUser(plan, username)));

    /// <summary>the ou and share that were used last</summary>
    public (string? MoveTo, string? ArchiveTo) Used()
    {
        lock (store.File.Gate)
        {
            var file = store.File.Read();
            return (file.MoveTo, file.ArchiveTo);
        }
    }

    /// <summary>offboarding somebody again cancels what's left of the first one</summary>
    public List<PersonPlan> Add(List<PersonPlan> plans) => Change(file =>
    {
        if (file.Plans.Count(plan => plan.Next() is not null) + plans.Count > MostWaiting)
        {
            throw new ToolProblem($"Up to {MostWaiting} people can have something scheduled. Cancel one, or wait until one has run.");
        }

        foreach (var plan in plans)
        {
            if (plan is { Leaving: true, User: { } user })
            {
                file.Plans.FindAll(old => old.Leaving && IsUser(old, user)).ForEach(old => CancelRest(old));
            }

            plan.Id = Ids.New();
            plan.Made = Now;
            file.Plans.Add(plan);
            RememberPlaces(file, plan);
        }
        return PersonJobs.Copy(plans);
    });

    /// <summary>what already ran stays. False when a job of it started in the meantime</summary>
    public bool Edit(PersonPlan changed) => Change(file =>
    {
        if (file.Plans.Find(plan => plan.Id == changed.Id) is not { } plan || !IsAsBefore(plan, changed))
        {
            return false;
        }

        plan.Day = changed.Day;
        plan.By = changed.By;
        plan.Values = changed.Values;
        plan.Stages = [.. plan.Stages.Select(stage => stage.IsWaiting ? changed.Stages.First(other => other.N == stage.N) : stage)];
        RememberPlaces(file, plan);
        return true;
    });

    /// <summary>how many jobs won't run now</summary>
    public int Cancel(string id) => Change(file => file.Plans.Find(plan => plan.Id == id) is { } plan ? CancelRest(plan) : 0);

    /// <summary>so the jobs after the failed one can go on</summary>
    public PlanStage? Resolve(string id, string by) => Change(file =>
    {
        if (file.Plans.Find(plan => plan.Id == id)?.Next() is not { State: Failed } stage)
        {
            return null;
        }

        stage.Resolved = by;
        return PersonJobs.Copy(stage);
    });

    /// <summary>nothing can be running right after a start, those got cut off</summary>
    public void Recover()
    {
        bool IsCutOff(PersonPlan plan) => plan.Next()?.State == Running;

        if (!All().Exists(IsCutOff))
        {
            return;
        }

        Change(file =>
        {
            foreach (var stage in file.Plans.Where(IsCutOff).Select(plan => plan.Next()!))
            {
                stage.State = Failed;
                stage.Ran = Now;
                stage.Problem = "The server restarted while this was running. Check the user, then retry it.";
            }
            return true;
        });
    }

    /// <summary>how far a run got, saved after every step</summary>
    public void Store(PersonPlan plan, PlanStage stage) => Change(file =>
    {
        if (file.Plans.Find(saved => saved.Id == plan.Id) is { } saved)
        {
            saved.Stages = [.. saved.Stages.Select(old => old.N == stage.N ? PersonJobs.Copy(stage) : old)];
            saved.User = plan.User;
            saved.Name = plan.Name;
            saved.Dn = plan.Dn;
            saved.Sid = plan.Sid;
            saved.Values = new(plan.Values);
            saved.Archived = plan.Archived;
        }
        return true;
    });

    private T Change<T>(Func<PeopleFile, T> change)
    {
        lock (store.File.Gate)
        {
            var file = store.File.Read();
            var result = change(file);
            DropOld(file);
            store.File.Save(file);
            return result;
        }
    }

    // 30 days, but the newest 20 of each workflow or job stay longer
    private void DropOld(PeopleFile file)
    {
        var oldest = Now - Keep;
        var old = file.Plans
            .Where(plan => plan.Next() is null)
            .GroupBy(plan => plan.Flow.Length > 0 ? plan.Flow : plan.Stages.FirstOrDefault()?.Job)
            .SelectMany(plans => plans.OrderByDescending(LastRun).Skip(KeepNewest))
            .Where(plan => LastRun(plan) < oldest)
            .ToHashSet();
        file.Plans.RemoveAll(old.Contains);
    }

    private static DateTime LastRun(PersonPlan plan) => plan.Stages.Select(stage => stage.Ran ?? stage.At).DefaultIfEmpty(plan.Made).Max();

    private static bool IsUser(PersonPlan plan, string username) => string.Equals(plan.User, username, StringComparison.OrdinalIgnoreCase);

    private static bool IsAsBefore(PersonPlan plan, PersonPlan changed) =>
        !plan.Stages.Exists(stage => stage.State == Running)
        && changed.Stages.Where(stage => stage.State is Scheduled or Failed)
            .All(stage => plan.Stages.Find(now => now.N == stage.N)?.State == stage.State);

    private static int CancelRest(PersonPlan plan)
    {
        var left = plan.Stages.FindAll(stage => stage.IsWaiting);
        left.ForEach(stage => stage.State = Cancelled);
        return left.Count;
    }

    private static void RememberPlaces(PeopleFile file, PersonPlan plan)
    {
        foreach (var step in plan.Stages.SelectMany(stage => stage.ActiveSteps))
        {
            if (step.Kind == "move")
            {
                file.MoveTo = PlaceOf(step, "ou") ?? file.MoveTo;
            }
            else if (step.Kind == "archive")
            {
                file.ArchiveTo = PlaceOf(step, "to") ?? file.ArchiveTo;
            }
        }
    }

    // {Office} only means something in the job it came from
    private static string? PlaceOf(PersonStep step, string key) =>
        step.Values.GetValueOrDefault(key) is { Length: > 0 } place && !PersonSteps.HasField(place) ? place : null;
}
