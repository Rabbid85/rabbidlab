using System.Globalization;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>A step for one person: left out (Off), and how it went. State is empty until it runs, then done, skipped (nothing to do) or failed.</summary>
public sealed class PlanStep : PersonStep
{
    public bool Off { get; set; }
    public string State { get; set; } = "";
    public string Detail { get; set; } = "";
}

/// <summary>One job for one person, on its day. The steps are a copy, so changing the job later does not change what is already scheduled.</summary>
public sealed class PlanStage
{
    public int N { get; set; }
    public int Days { get; set; }
    public DateTime At { get; set; }
    public string Job { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Goon { get; set; }
    public List<PlanStep> Steps { get; set; } = [];

    /// <summary>scheduled, running, done, failed or cancelled.</summary>
    public string State { get; set; } = PersonPlans.Scheduled;
    public DateTime? Ran { get; set; }
    public string? RanBy { get; set; }

    /// <summary>Why it failed, when it was not one of its steps.</summary>
    public string? Problem { get; set; }

    /// <summary>Who marked it as resolved, after it failed.</summary>
    public string? Resolved { get; set; }
    public bool Reminded { get; set; }

    /// <summary>Whether it made the account, and the changes it made (ChangeJournal), so it can be undone as one.</summary>
    public bool Created { get; set; }
    public List<string> Changes { get; set; } = [];

    public PlanStep? Wrong => Steps.FirstOrDefault(s => s.State == PersonPlans.Failed);
}

/// <summary>Who something runs as: the person who last saved it, with their roles as they are when it runs.</summary>
public sealed class PlanWho
{
    public string Source { get; set; } = "";
    public string Username { get; set; } = "";
    public string? Domain { get; set; }
    public List<string> Groups { get; set; } = [];
    public string Name { get; set; } = "";

    public Who Who() => new(Source, Username, Domain, Groups);

    public static PlanWho Of(Who who, string name) => new() { Source = who.Source, Username = who.Username, Domain = who.Domain, Groups = [.. who.Groups], Name = name };
}

/// <summary>A workflow or a job for one person: what was filled in, the day it counts from, and each job with how it went.</summary>
public sealed class PersonPlan
{
    public string Id { get; set; } = "";

    /// <summary>The workflow, or empty when a job was run by itself.</summary>
    public string Flow { get; set; } = "";
    public string FlowName { get; set; } = "";
    public string When { get; set; } = PersonJobs.Hand;

    /// <summary>The logon name, once there is an account.</summary>
    public string? User { get; set; }
    public string Name { get; set; } = "";
    public string? Dn { get; set; }
    public string? Sid { get; set; }
    public Dictionary<string, string> Values { get; set; } = [];
    public DateTime Day { get; set; }
    public PlanWho By { get; set; } = new();
    public DateTime Made { get; set; }

    /// <summary>Where the home folder went in the archive share, for a later job to delete.</summary>
    public string? Archived { get; set; }
    public List<PlanStage> Stages { get; set; } = [];

    public bool Leaving => When == PersonJobs.Last;

    /// <summary>The next job: scheduled, running or failed, which holds the rest until it is retried or marked as resolved. Null when nothing is left.</summary>
    public PlanStage? Next() => Stages.FirstOrDefault(s => s.State is PersonPlans.Scheduled or PersonPlans.Running || (s.State == PersonPlans.Failed && s.Resolved is null));
}

/// <summary>A change to a step for one person: leave it out, or its own value (PersonSteps.Settable).</summary>
public sealed record StepChange(int Stage, int Step, bool Off, string? Value);

/// <summary>What is scheduled and what ran for each person (in people.json). Each step goes through the directory tools as whoever scheduled it, so scope, rank, the journal and the activity log all apply.</summary>
public sealed class PersonPlans(PersonJobs store, TimeProvider clock, Roles roles, IDirectoryTools tools, IDirectoryActions actions, IOffboardDirectory directory,
    IHomeFolders homes, IPersonMail mail, ChangeJournal journal, ActivityLog log, Notes notes, Clients clients, DeviceJobs devices, ILogger<PersonPlans> logger)
{
    public const string Scheduled = "scheduled";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
    public const string Skipped = "skipped"; // a step with nothing to do

    /// <summary>The most people who can have something waiting at once.</summary>
    public const int MostWaiting = 200;

    // Finished ones are kept 30 days, and the newest of each workflow or job longer.
    private static readonly TimeSpan Keep = TimeSpan.FromDays(30);
    private const int KeepNewest = 20;

    private readonly SemaphoreSlim one = new(1, 1); // one job runs at a time, by the worker or by hand

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private TimeZoneInfo Zone => clock.LocalTimeZone;

    // --- Reading ---

    public List<PersonPlan> All()
    {
        lock (store.File.Gate)
        {
            return PersonJobs.Copy(store.File.Read().Plans);
        }
    }

    public PersonPlan? Find(string id) => All().FirstOrDefault(p => p.Id == id);

    /// <summary>The offboarding of someone, the newest when there were several.</summary>
    public PersonPlan? Leaving(string username) => All().LastOrDefault(p => p.Leaving && Same(p.User, username));

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The time on this server's clock, as the window's boxes take it, and its time zone.</summary>
    public string Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone).ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    public string LocalNow => Local(Now);

    public string ZoneName => Zone.IsDaylightSavingTime(Now) ? Zone.DaylightName : Zone.StandardName;

    private string Shown(DateTime utc, string format) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone).ToString(format, CultureInfo.InvariantCulture);

    /// <summary>A time as people read it, on this server's clock: Friday, November 27 at 5:00 PM.</summary>
    public string Shown(DateTime utc) => Shown(utc, "dddd, MMMM d 'at' h:mm tt");

    /// <summary>When it starts: now, or a time on this server's clock. Null when it is not a time to come.</summary>
    public DateTime? When(string? when)
    {
        if (string.IsNullOrWhiteSpace(when) || when.Trim() == "now")
        {
            return Now;
        }
        if (!DateTime.TryParseExact(when.Trim(), "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return null;
        }
        var utc = ToUtc(local);
        return utc > Now.AddMinutes(-1) ? utc : null;
    }

    /// <summary>That many days later at the same time on the clock, also over a change to or from daylight saving time.</summary>
    public DateTime After(DateTime utc, int days) => days == 0 ? utc : ToUtc(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone).AddDays(days));

    private DateTime ToUtc(DateTime local)
    {
        var t = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(Zone.IsInvalidTime(t) ? t.AddHours(1) : t, Zone);
    }

    /// <summary>Everything that can be in braces for this person: what was filled in, and what is known of them.</summary>
    public Dictionary<string, string> ValuesOf(PersonPlan p)
    {
        var day = Shown(p.Day, "MMMM d, yyyy");
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Start date"] = day, ["Last day"] = day, ["Started by"] = p.By.Name, ["Name"] = p.Name, ["Logon name"] = p.User ?? "" };
        foreach (var (key, value) in p.Values)
        {
            all[key] = value;
        }
        return all;
    }

    // --- Scheduling ---

    private T Change<T>(Func<PeopleFile, T> change)
    {
        lock (store.File.Gate)
        {
            var f = store.File.Read();
            var got = change(f);
            var old = f.Plans.Where(p => p.Next() is null).Select(p => (Plan: p, At: p.Stages.Select(s => s.Ran ?? s.At).DefaultIfEmpty(p.Made).Max())).GroupBy(x => x.Plan.Flow.Length > 0 ? x.Plan.Flow : x.Plan.Stages.FirstOrDefault()?.Job)
                .SelectMany(g => g.OrderByDescending(x => x.At).Skip(KeepNewest)).Where(x => x.At < Now - Keep).Select(x => x.Plan).ToHashSet();
            f.Plans.RemoveAll(old.Contains);
            store.File.Save(f);
            return got;
        }
    }

    /// <summary>Saves what a workflow or a job will do for these people. Someone already being offboarded has the rest of that one cancelled.</summary>
    public List<PersonPlan> Add(List<PersonPlan> plans) => Change(f =>
    {
        if (f.Plans.Count(p => p.Next() is not null) + plans.Count > MostWaiting)
        {
            throw new ToolProblem($"Up to {MostWaiting} people can have something scheduled. Cancel one, or wait until one has run.");
        }
        foreach (var p in plans)
        {
            foreach (var s in f.Plans.Where(x => p.Leaving && x.Leaving && Same(x.User, p.User)).SelectMany(x => x.Stages).Where(s => s.State == Scheduled || (s.State == Failed && s.Resolved is null)))
            {
                s.State = Cancelled;
            }
            (p.Id, p.Made) = (PersonJobs.NewId(), Now);
            f.Plans.Add(p);
            Remember(f, p);
        }
        return PersonJobs.Copy(plans);
    });

    // The OU and the archive share the next run starts from.
    private static void Remember(PeopleFile f, PersonPlan p)
    {
        foreach (var s in p.Stages.SelectMany(s => s.Steps).Where(s => !s.Off))
        {
            f.MoveTo = s.Kind == "move" ? s.Values.GetValueOrDefault("ou", f.MoveTo ?? "") : f.MoveTo;
            f.ArchiveTo = s.Kind == "archive" ? s.Values.GetValueOrDefault("to", f.ArchiveTo ?? "") : f.ArchiveTo;
        }
    }

    /// <summary>What was left open is filled with what was used last.</summary>
    public (string? MoveTo, string? ArchiveTo) Used()
    {
        lock (store.File.Gate)
        {
            var f = store.File.Read();
            return (f.MoveTo, f.ArchiveTo);
        }
    }

    /// <summary>Changes one that is waiting. Jobs that ran, were cancelled or are running stay as they are. False when one of them started in the meantime.</summary>
    public bool Edit(PersonPlan changed) => Change(f =>
    {
        if (f.Plans.FirstOrDefault(p => p.Id == changed.Id) is not { } p || p.Stages.Any(s => s.State == Running))
        {
            return false;
        }
        foreach (var s in changed.Stages.Where(s => s.State is Scheduled or Failed))
        {
            if (p.Stages.FirstOrDefault(x => x.N == s.N) is { } now && now.State != s.State)
            {
                return false;
            }
        }
        (p.Day, p.By, p.Values) = (changed.Day, changed.By, changed.Values);
        p.Stages = [.. p.Stages.Select(x => x.State is Scheduled or Failed && x.Resolved is null ? changed.Stages.First(s => s.N == x.N) : x)];
        Remember(f, p);
        return true;
    });

    /// <summary>What has not run doesn't. What ran is not undone. How many jobs were cancelled.</summary>
    public int Cancel(string id) => Change(f =>
    {
        var left = f.Plans.FirstOrDefault(p => p.Id == id)?.Stages.Where(s => s.State == Scheduled || (s.State == Failed && s.Resolved is null)).ToList() ?? [];
        left.ForEach(s => s.State = Cancelled);
        return left.Count;
    });

    /// <summary>Marks the job that failed as resolved: the ones after it run on their days.</summary>
    public PlanStage? Resolve(string id, string by) => Change(f =>
    {
        if (f.Plans.FirstOrDefault(p => p.Id == id)?.Next() is not { State: Failed } s)
        {
            return null;
        }
        s.Resolved = by;
        return PersonJobs.Copy(s);
    });

    /// <summary>After a restart: a job that was under way did not finish, and says so instead of running for ever.</summary>
    public void Recover()
    {
        if (All().All(p => p.Next()?.State != Running))
        {
            return;
        }
        Change(f =>
        {
            foreach (var s in f.Plans.SelectMany(p => p.Stages).Where(s => s.State == Running))
            {
                (s.State, s.Ran, s.Problem) = (Failed, Now, "The server restarted while this was running. Check the user, then retry it.");
            }
            return true;
        });
    }

    // --- Running ---

    /// <summary>One look: runs the jobs that are due, and emails the day-before reminders. How many ran.</summary>
    public async Task<int> Tick(CancellationToken stop)
    {
        var ran = 0;
        foreach (var p in All())
        {
            if (p.Next() is not { State: Scheduled } s)
            {
                continue;
            }
            if (s.At <= Now)
            {
                ran += await Run(p.Id, p.By.Who(), p.By.Name, null, stop) is null ? 0 : 1;
            }
            else if (p.Leaving && !s.Reminded && s.At - Now <= TimeSpan.FromDays(1) && s.At - Now > TimeSpan.FromMinutes(30))
            {
                await Remind(p, s, stop);
            }
        }
        return ran;
    }

    // What the steps of a job share as they go.
    private sealed record Going(PersonPlan Plan, PlanStage Stage, Dictionary<string, string> Values, Who Who, string By, string? From);

    /// <summary>Runs the next job now as who: all of a scheduled one, or what did not work and did not run of a failed one. Null when nothing is left to run.</summary>
    public async Task<PlanStage?> Run(string id, Who who, string by, string? from, CancellationToken stop)
    {
        await one.WaitAsync(stop);
        try
        {
            if (Find(id) is not { } plan || plan.Next() is not { State: not Running } stage)
            {
                return null;
            }
            var retry = stage.State == Failed;
            (stage.State, stage.Problem, stage.Ran, stage.RanBy) = (Running, null, Now, by);
            Store(plan, stage);
            var todo = stage.Steps.Where(s => !s.Off && s.State is not (Done or Skipped)).ToList();
            todo.ForEach(s => (s.State, s.Detail) = ("", ""));
            var allowed = roles.Allowed(who);
            // A job that stops at a failure does not start when one of its steps can't run.
            if (!stage.Goon && todo.FirstOrDefault(s => !allowed.Contains(PersonSteps.Of(s.Kind).Permission)) is { } missing)
            {
                stage.Problem = Lost(by, missing);
            }
            else
            {
                await Prepare(plan, who, stop);
                var going = new Going(plan, stage, ValuesOf(plan), who, by, from);
                foreach (var step in todo)
                {
                    (step.State, step.Detail) = allowed.Contains(PersonSteps.Of(step.Kind).Permission) ? await Try(step, going, stop) : (Failed, Lost(by, step));
                    Store(plan, stage);
                    if (step.State == Failed && !stage.Goon)
                    {
                        break;
                    }
                }
            }
            (stage.State, stage.Ran) = (stage.Problem is null && stage.Wrong is null ? Done : Failed, Now);
            Store(plan, stage);
            var wrong = stage.Problem is { } why ? why : string.Join(" ", stage.Steps.Where(s => s.State == Failed).Select(s => $"{PersonSteps.Of(s.Kind).Label}: {s.Detail}"));
            log.Record(by, from, "users", "ad.workflow.run", $"{(retry ? "Retried" : "Ran")} {stage.Name} for {plan.User ?? plan.Name}", stage.State == Done ? "ok" : "failed",
                stage.State == Failed ? wrong : plan.Flow.Length > 0 ? $"Part of {plan.FlowName}." : null);
            return stage;
        }
        finally
        {
            one.Release();
        }
    }

    private static string Lost(string by, PersonStep step) => $"{by} no longer has the {Permissions.NameOf(PersonSteps.Of(step.Kind).Permission)} permission.";

    // Who they report to, before a step clears it: a later job may still email that manager.
    private async Task Prepare(PersonPlan plan, Who who, CancellationToken stop)
    {
        if (plan.User is not { } user)
        {
            return;
        }
        try
        {
            var u = await As(who, Permissions.AdView, () => tools.User(user, stop));
            (plan.Name, plan.Dn, plan.Sid) = (u.Name ?? u.Username, u.Dn, u.More?.Sid ?? plan.Sid);
            if (u.ManagerDn is { Length: > 0 } boss && !plan.Values.Keys.Any(k => Same(k, "Manager")))
            {
                plan.Values["Manager"] = boss;
            }
        }
        catch (Exception e) when (e is ToolProblem or DirectoryProblem or LdapRefused)
        {
            // Deleted by hand, or no domain controller answers: each step says so for itself.
        }
    }

    private void Store(PersonPlan plan, PlanStage stage) => Change(f =>
    {
        if (f.Plans.FirstOrDefault(p => p.Id == plan.Id) is { } p)
        {
            p.Stages = [.. p.Stages.Select(s => s.N == stage.N ? PersonJobs.Copy(stage) : s)];
            (p.User, p.Name, p.Dn, p.Sid, p.Values, p.Archived) = (plan.User, plan.Name, plan.Dn, plan.Sid, new(plan.Values), plan.Archived);
        }
        return true;
    });

    private async Task<(string State, string Detail)> Try(PlanStep step, Going run, CancellationToken stop)
    {
        try
        {
            return await Do(step, run, stop);
        }
        catch (LdapRefused e)
        {
            return (Failed, $"Active Directory returned an error: {e.Message}.");
        }
        catch (Exception e) when (e is ToolProblem or DirectoryProblem)
        {
            return (Failed, e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The step {Step} for {User} failed", step.Kind, run.Plan.User);
            return (Failed, e.Message);
        }
    }

    // Work as who, with that permission, noted in the change journal when it changes Active Directory.
    private Task<T> As<T>(Who who, string permission, Func<Task<T>> work, bool note = false, bool confirm = false)
    {
        Caller.Set(new Caller(who, permission, roles));
        ChangeNote.Set(note ? new ChangeNote(journal, permission, confirm) : null);
        return work();
    }

    private static UserEdit Only(string? description = null, string? manager = null) => new(null, null, null, description, null, null, null, null, null, null, manager);

    private async Task<(string State, string Detail)> Do(PlanStep step, Going run, CancellationToken stop)
    {
        var (plan, stage, who, by) = (run.Plan, run.Stage, run.Who, run.By);
        var kind = PersonSteps.Of(step.Kind);
        var u = plan.User ?? (step.Kind == "create" ? "" : throw new ToolProblem("There is no user to run this step on."));
        string V(string key) => PersonSteps.Fill(step.Values.GetValueOrDefault(key), run.Values);
        (string, string) Ok(string detail) => (Done, detail);
        (string, string) None(string detail) => (Skipped, detail);
        void Record(string area, string action, string title, string? more = null, string result = "ok") => log.Record(by, run.From, area, action, title, result, more is null ? stage.Name : $"{stage.Name}. {more}");
        // Each change is its own entry in the activity log and the change journal, as if made by hand.
        async Task<T> Note<T>(Func<Task<T>> work, Action<T> record)
        {
            var got = await As(who, kind.Permission, work, note: true, confirm: kind.Confirm);
            record(got); // the log keeps the change in the journal
            if (ChangeNote.Current?.Kept is { } kept)
            {
                stage.Changes.Add(kept.Id);
            }
            return got;
        }
        Task Changed(string action, string title, Func<Task> work, string? more = null) => Note(async () => { await work(); return true; }, _ => Record("users", action, title, more));
        Task<AdUser> Person(string username) => As(who, Permissions.AdView, () => tools.User(username, stop));
        // A user as a field gives them (a logon name), or as their manager is kept (a DN).
        async Task<(string Dn, string Name)> Whom(string text)
        {
            if (PersonSteps.IsDn(text))
            {
                return (text, Ldap.Name(text));
            }
            var x = await Person(text);
            return (x.Dn, x.Name ?? x.Username);
        }
        switch (step.Kind)
        {
            case "create":
            {
                var name = V("name");
                var logon = V("logon").Replace(" ", "").ToLowerInvariant();
                var (first, last) = name.Split(' ', 2) is [var a, var b] ? (a, b) : (name, "");
                var template = V("template") is { Length: > 0 } t ? await Person(t) : null;
                var ou = V("ou") is { Length: > 0 } o ? o : template is null ? null : Ldap.Parent(template.Dn);
                // The template's groups, and the ones every new user joins.
                var join = (template?.Groups ?? []).Concat(tools.State()?.NewUserGroups ?? []).Select(g => g.Dn).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                AdUser made = null!;
                string? warning = null;
                await Changed("ad.create", $"Created the AD user {logon}", async () =>
                {
                    (made, warning) = await tools.Create(new NewAdUser(first, last, name, logon, ou, null, true, true, false, null, null, template?.Title,
                        join), Passwords.Make(), stop);
                });
                (plan.User, plan.Name, plan.Dn, plan.Sid, stage.Created) = (made.Username, made.Name ?? made.Username, made.Dn, made.More?.Sid, true);
                (run.Values["Logon name"], run.Values["Name"]) = (plan.User, plan.Name);
                if (template is not null && (template.Department ?? template.Company ?? template.Office) is not null)
                {
                    await Changed("ad.edit", $"Edited properties of {made.Username}", () => actions.Edit(made.Username,
                        new UserEdit(null, null, null, null, template.Office, null, null, null, template.Department, template.Company, null), stop), "Copied from the template user");
                }
                return Ok($"Created {made.Name} ({made.Username}) in {made.Where}{(template is null ? "" : $", with the groups of {template.Name}")}. The password is random and must be changed at next sign-in.{(warning is null ? "" : $" {warning}")}");
            }
            case "enable":
            case "disable":
            {
                var on = step.Kind == "enable";
                await Changed(on ? "ad.enable" : "ad.disable", on ? $"Enabled {u}" : $"Disabled {u}", () => tools.Enable(u, on, stop));
                return Ok(on ? "The account is enabled." : "The account is disabled.");
            }
            case "password":
            {
                var change = PersonSteps.Changes(step);
                await Changed("ad.password", $"Reset the password for {u}", () => tools.Password(u, Passwords.Make(), change, stop), change ? "Must change at next sign-in" : null);
                return Ok($"The password was reset to a random value that was not shown or kept{(change ? ", and must be changed at next sign-in" : "")}.");
            }
            case "expire":
            {
                if (!DateOnly.TryParse(V("date"), CultureInfo.InvariantCulture, out var day))
                {
                    throw new ToolProblem($"“{V("date")}” is not a date. Use a date field, or a date such as 2026-12-31.");
                }
                await Changed("ad.expiry", $"Set {u}'s account to expire at the end of {day:yyyy-MM-dd}", () => actions.SetExpiry(u, day, stop));
                return Ok($"The account expires at the end of {day:MMMM d, yyyy}.");
            }
            case "delete":
                await Changed("ad.delete", $"Deleted the AD user {u}", () => tools.Delete(u, stop));
                return Ok("The account was deleted. It can be restored from the Recycle Bin.");
            case "props":
            {
                string? Or(string key) => V(key) is { Length: > 0 } x ? x : null;
                if ((Or("title") ?? Or("department") ?? Or("company") ?? Or("office")) is null)
                {
                    return None("Nothing was filled in.");
                }
                await Changed("ad.edit", $"Edited properties of {u}", () => actions.Edit(u, new UserEdit(null, null, null, null, Or("office"), null, null, Or("title"), Or("department"), Or("company"), null), stop));
                return Ok("The properties are set.");
            }
            case "manager":
            {
                var boss = V("manager") is { Length: > 0 } m ? await Whom(m) : default;
                await Changed("ad.edit", $"Edited properties of {u}", () => actions.Edit(u, Only(manager: boss.Dn ?? ""), stop), boss.Dn is null ? "Cleared the manager" : $"Manager set to {boss.Name}");
                return Ok(boss.Dn is null ? "The manager is cleared." : $"The manager is {boss.Name}.");
            }
            case "reports":
            {
                var user = await Person(u);
                var reports = await As(who, Permissions.AdView, () => directory.Reports(user.Dn, stop));
                var moved = new List<string>();
                var to = V("to") is { Length: > 0 } x ? await Whom(x) : default;
                foreach (var r in reports.Where(r => to.Dn is not null && r.Username is not null && !Same(r.Dn, to.Dn)))
                {
                    await Changed("ad.edit", $"Edited properties of {r.Username}", () => actions.Edit(r.Username!, Only(manager: to.Dn), stop), $"Manager set to {to.Name}");
                    moved.Add(r.Name);
                }
                var had = user.ManagerDn is { Length: > 0 };
                if (had)
                {
                    await Changed("ad.edit", $"Edited properties of {u}", () => actions.Edit(u, Only(manager: ""), stop), "Cleared the manager");
                }
                return moved.Count > 0 ? Ok($"{string.Join(", ", moved)} now {(moved.Count == 1 ? "reports" : "report")} to {to.Name}.")
                    : had ? Ok(reports.Count == 0 ? "The manager is cleared. There were no direct reports to move." : "The manager is cleared. The direct reports still report to them.")
                    : None("There was no manager to clear and no direct reports to move.");
            }
            case "contact":
            {
                var cleared = await Note(() => directory.ClearContact(u, stop), list =>
                {
                    if (list.Count > 0)
                    {
                        Record("users", "ad.edit", $"Edited properties of {u}", $"Cleared {string.Join(", ", list)}");
                    }
                });
                return cleared.Count > 0 ? Ok($"Cleared the {string.Join(", ", cleared)}.") : None("No phone number, mobile number or office was set.");
            }
            case "hide":
                return await Note(() => directory.HideFromAddressLists(u, stop), hid =>
                {
                    if (hid)
                    {
                        Record("users", "ad.edit", $"Edited properties of {u}", "Hid from address lists");
                    }
                }) ? Ok("Hidden from address lists.") : None("This domain has no Exchange attributes, so there are no address lists to hide from.");
            case "note":
            {
                if (V("text") is not { Length: > 0 } text)
                {
                    return None("No note was entered.");
                }
                var user = await Person(u);
                var description = $"{text} {user.Description}".Trim();
                await Changed("ad.edit", $"Edited properties of {u}", () => actions.Edit(u, Only(description: description.Length > 1024 ? description[..1024] : description), stop), "Added a note to the description");
                if (user.More?.Sid is { } sid)
                {
                    notes.Add($"ad:{sid}", System.Net.WebUtility.HtmlEncode(text), by);
                }
                return Ok($"Added “{text}” to the description and the Notes tab.");
            }
            case "move":
            {
                if (V("ou") is not { Length: > 0 } ou)
                {
                    throw new ToolProblem("No OU was selected to move to.");
                }
                var where = "";
                await Changed("ad.move", $"Moved {u}", async () => where = await actions.Move(u, ou, stop));
                return Ok($"Moved to {where}.");
            }
            case "groups":
            {
                var add = PersonSteps.Lines(V("groups"));
                var warning = await Note(() => tools.ChangeGroups(u, add, [], stop),
                    said => Record("users", "ad.groups", $"Changed group membership for {u}: added to {string.Join(", ", add.Select(Ldap.Name))}", said, said is null ? "ok" : "warning"));
                return warning is null ? Ok($"Added to {string.Join(", ", add.Select(Ldap.Name))}.") : (Failed, warning);
            }
            case "ungroup":
            {
                var user = await Person(u);
                var keep = PersonSteps.Lines(V("keep"));
                var leave = user.Groups.Where(g => !keep.Contains(g.Dn, StringComparer.OrdinalIgnoreCase)).ToList();
                if (leave.Count == 0)
                {
                    return None(keep.Length > 0 ? "Only the groups to keep were left." : $"{plan.Name} is in no groups other than the primary group.");
                }
                var names = string.Join(", ", leave.Select(g => g.Name));
                var warning = await Note(() => tools.ChangeGroups(u, [], [.. leave.Select(g => g.Dn)], stop),
                    said => Record("users", "ad.groups", $"Changed group membership for {u}: removed from {names}", said, said is null ? "ok" : "warning"));
                return warning is null ? Ok($"Removed from {leave.Count} {(leave.Count == 1 ? "group" : "groups")}: {names}.") : (Failed, warning);
            }
            case "home":
            {
                var user = await Person(u);
                if (user.More?.Sid is not { } sid)
                {
                    throw new ToolProblem("The user's SID could not be read, so the folder cannot be given to them.");
                }
                var made = await homes.Create(V("path"), sid, stop);
                Record("users", "ad.home.create", $"Created the home folder of {u}", made);
                return Ok($"Created {made}. Set it as the home folder{(V("drive").Length > 0 ? $" on {V("drive")}" : "")} in the user's Profile tab.");
            }
            case "archive":
            {
                var user = await Person(u);
                if (user.More?.HomeFolder is not { Length: > 0 } home)
                {
                    return None($"{plan.Name} has no home folder set.");
                }
                if (V("to") is not { Length: > 0 } into)
                {
                    throw new ToolProblem("No archive share was entered.");
                }
                plan.Archived = await homes.Move(home, into, stop);
                Record("users", "ad.home.archive", $"Moved the home folder of {u} to {plan.Archived}");
                return Ok($"Moved {home} to {plan.Archived}.");
            }
            case "purge":
            {
                if (plan.Archived is not { } path)
                {
                    return None("The home folder was not moved to the archive share, so there is nothing to delete.");
                }
                await homes.Delete(path, stop);
                Record("users", "ad.home.delete", $"Deleted the archived home folder of {u}", path);
                return Ok($"Deleted {path}.");
            }
            case "signout":
            {
                var on = SignedIn(u);
                if (on.Count == 0)
                {
                    return None($"{plan.Name} is not signed in to any computer in Devices.");
                }
                var names = string.Join(", ", on.Select(c => c.Computer));
                devices.Add(new NewDeviceJob(by, DeviceJobs.SignOut, $"Sign out {u}", [DeviceActions.SignOutUser(u)], TimeSpan.FromHours(1)), on);
                Record("clients", "jobs.signout", $"Signed {u} out of {names}");
                return Ok($"Signing out of {names}. This is in the Queue.");
            }
            case "computers":
            {
                var user = await Person(u);
                var theirs = await As(who, Permissions.AdView, () => directory.ManagedComputers(user.Dn, stop));
                if (theirs.Count == 0)
                {
                    return None($"No computers have {plan.Name} as Managed by.");
                }
                foreach (var name in theirs.Select(c => (c.Username ?? c.Name).TrimEnd('$')))
                {
                    await Changed("ad.computer.disable", $"Disabled the computer {name} in AD", () => tools.EnableComputer(name, false, stop));
                }
                return Ok($"Disabled {string.Join(", ", theirs.Select(c => c.Name))}.");
            }
            case "email":
                return await Email(step, V, run, stop);
            default:
                throw new ToolProblem("This step is not supported.");
        }
    }

    // A message, or what this job did and what comes next.
    private async Task<(string State, string Detail)> Email(PlanStep step, Func<string, string> value, Going run, CancellationToken stop)
    {
        var (plan, stage) = (run.Plan, run.Stage);
        var what = step.Values.GetValueOrDefault("about") == PersonSteps.Finished;
        if (value("to") is not { Length: > 0 } to)
        {
            return (Skipped, $"{plan.Name} has no manager to email.");
        }
        var name = PersonSteps.Shown(to);
        var address = to.Contains('@') ? to : await As(run.Who, Permissions.AdView, () => PersonSteps.IsDn(to) ? directory.MailAt(to, stop) : directory.MailOf(to, stop));
        if (address is null)
        {
            return (what ? Skipped : Failed, $"{name} has no email address in Active Directory.");
        }
        var note = new MailNote(value("subject"), "note", [("Message", value("text") is { Length: > 0 } text ? text : value("subject"))]);
        if (what)
        {
            var done = stage.Steps.Where(s => s.State == Done).Select(s => PersonSteps.Of(s.Kind).Label).ToList();
            var next = plan.Stages.FirstOrDefault(s => s.N > stage.N && s.State == Scheduled);
            note = new MailNote(plan.Leaving ? $"{plan.Name} has been offboarded" : $"{stage.Name}: {plan.Name}", "note",
            [
                ("User", $"{plan.Name} ({plan.User})"), ("Done", done.Count > 0 ? string.Join("; ", done) : "Nothing else was changed"),
                ("Next", next is null ? "Nothing else is scheduled." : $"{next.Name} on {Shown(next.At)}"), ("By", run.By),
            ]);
        }
        var said = await mail.Send(address, note, stop);
        return said is null ? (Done, to == address ? $"Emailed {address}." : $"Emailed {name} at {address}.") : (Failed, $"Could not email {name}: {said}");
    }

    /// <summary>The approved computers someone is signed in to now.</summary>
    public List<Client> SignedIn(string username) => [.. clients.All().Where(c => c.Approved is not null && c.User is { } on && Same(on[(on.LastIndexOf('\\') + 1)..], username))];

    /// <summary>The day before a part of an offboarding, emails whoever scheduled it, if they signed in with AD and have an address.</summary>
    private async Task Remind(PersonPlan p, PlanStage s, CancellationToken stop)
    {
        s.Reminded = true;
        Store(p, s);
        try
        {
            var to = p.By.Source == SignIn.Directory ? await As(p.By.Who(), Permissions.AdView, () => directory.MailOf(p.By.Username, stop)) : null;
            if (to is null)
            {
                return;
            }
            var values = ValuesOf(p);
            var said = await mail.Send(to, new MailNote($"Offboarding tomorrow: {s.Name} for {p.Name}", "warn",
            [
                ("User", $"{p.Name} ({p.User})"), ("When", Shown(s.At)), ("Steps", string.Join("; ", s.Steps.Where(x => !x.Off).Select(x => PersonSteps.Sentence(x, values)))),
                ("Edit or cancel", "Open Active Directory > Users, select the user, then the Offboarding tab to edit or cancel it."),
            ]), stop);
            if (said is not null)
            {
                logger.LogWarning("The offboarding reminder for {User} could not be emailed: {Why}", p.User, said);
            }
        }
        catch (Exception e) when (e is ToolProblem or DirectoryProblem or LdapRefused)
        {
            logger.LogWarning("The offboarding reminder for {User} could not be sent: {Why}", p.User, e.Message);
        }
    }

    // --- What the pages get ---

    /// <summary>Where it is, in a few words: Remove access on Nov 29, Close the account failed, Complete.</summary>
    public string Status(PersonPlan p) => p.Next() switch
    {
        null => p.Stages.Any(x => x.State == Cancelled) ? "Cancelled" : "Complete",
        { State: Failed } s => $"{s.Name} failed",
        { State: Running } s => $"{s.Name} running",
        var s => $"{s.Name} on {Shown(s.At, "MMM d")}",
    };

    public object Brief(PersonPlan p) => new { username = p.User, status = Status(p), state = p.Next()?.State ?? Done, next = p.Next()?.At };

    public object View(PersonPlan p, bool canChange)
    {
        var values = ValuesOf(p);
        return new
        {
            id = p.Id, flow = p.Flow, flowName = p.FlowName, when = p.When, username = p.User, name = p.Name, day = p.Day, dayLocal = Local(p.Day), values = p.Values, by = p.By.Name, made = p.Made,
            status = Status(p), state = p.Next()?.State ?? Done, canChange,
            stages = p.Stages.Select(s => new
            {
                n = s.N, name = s.Name, days = s.Days, at = s.At, shown = Shown(s.At), state = s.State, ran = s.Ran, ranShown = s.Ran is { } r ? Shown(r) : null, ranBy = s.RanBy, problem = s.Problem, resolved = s.Resolved,
                created = s.Created, changes = s.Changes,
                steps = s.Steps.Select(x => new { kind = x.Kind, label = PersonSteps.Of(x.Kind).Label, line = PersonSteps.Sentence(x, values), values = x.Values, off = x.Off, state = x.State, detail = x.Detail }),
            }),
        };
    }
}

/// <summary>Runs what is due for people, looking every 30 seconds.</summary>
public sealed class PersonPlanWorker(PersonPlans plans, TimeProvider clock, ILogger<PersonPlanWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        plans.Recover();
        while (!stop.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), clock, stop);
            try
            {
                await plans.Tick(stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "The jobs for people that are due could not be run");
            }
        }
    }
}
