using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>What to run on whom. Flow or Job: which. When: now, or a time on this server's clock. Days: a later day for a part, by its place.</summary>
public sealed record PersonRunForm(string? Flow, string? Job, List<string>? Users, Dictionary<string, string>? Values, string? When, List<int>? Days, List<StepChange>? Changes);

public sealed record PersonLookForm(string? Flow, string? Job, string? Plan, List<string>? Users);

public sealed record FlowOnForm(bool On);

/// <summary>Jobs and workflows for people, and running them. Making them takes Manage jobs and workflows for people; running one takes the permission for each of its steps on each person.</summary>
public static class PeopleApi
{
    public const int MostAtOnce = 50;

    public static void MapPeopleApi(this WebApplication app)
    {
        app.MapGet("/api/people", (HttpContext context, PersonJobs store, PersonPlans plans) =>
        {
            if (!Access.Can(context, Permissions.AdView))
            {
                return Access.NotAllowed();
            }
            var (jobs, flows, seen) = (store.Jobs(), store.Flows(), plans.All().Where(p => Sees(context, p)).ToList());
            return Results.Ok(new
            {
                canManage = Access.Can(context, Permissions.AdWorkflows),
                jobs = jobs.Select(j => new
                {
                    id = j.Id, name = j.Name, about = j.About, fields = j.Fields, goon = j.Goon, by = j.By, changed = j.Changed, makes = PersonSteps.Makes(j.Steps),
                    steps = j.Steps.Select(s => new { kind = s.Kind, values = s.Values, label = PersonSteps.Of(s.Kind).Label, sentence = PersonSteps.Sentence(s) }),
                    workflows = flows.Where(w => w.Jobs.Any(x => x.Job == j.Id)).Select(w => new { id = w.Id, name = w.Name, when = w.When }), last = LastOf(seen, s => s.Job == j.Id), next = NextOf(seen, s => s.Job == j.Id),
                }),
                flows = flows.Select(w => new
                {
                    id = w.Id, name = w.Name, about = w.About, on = w.On, when = w.When, by = w.By, changed = w.Changed, last = LastOf(seen.Where(p => p.Flow == w.Id), _ => true),
                    jobs = w.Jobs.Select(x => (x.Job, x.Days, Is: jobs.FirstOrDefault(j => j.Id == x.Job))).Select(x => new { id = x.Job, days = x.Days, name = x.Is?.Name, steps = x.Is?.Steps.Select(s => PersonSteps.Of(s.Kind).Label) ?? [] }),
                }),
                kinds = PersonSteps.All.Select(k => new { key = k.Key, group = k.Group, label = k.Label, values = k.Values }), fieldKinds = PersonSteps.FieldKinds, known = PersonSteps.Known,
            });
        });

        // The newest runs of a job or a workflow, for its side panel.
        app.MapGet("/api/people/{of:regex(^(jobs|flows)$)}/{id}/runs", (string of, string id, HttpContext context, PersonPlans plans) => !Access.Can(context, Permissions.AdView) ? Access.NotAllowed()
            : Results.Ok(plans.All().Where(p => Sees(context, p) && (of == "flows" ? p.Flow == id : p.Stages.Any(s => s.Job == id))).Reverse().Take(20).Select(p => plans.View(p, MayChange(context, p)))));

        app.MapPost("/api/people/jobs", (PersonJobForm form, HttpContext context, PersonJobs store, ActivityLog log) =>
            Saved(context, () => store.SaveJob(form, ActivityLog.Who(context)), job => { log.Record(context, "users", "ad.job.save", $"{(form.Id is { Length: > 0 } ? "Changed" : "Added")} the job {job.Name}"); return new { id = job.Id }; }));

        app.MapPost("/api/people/jobs/{id}/delete", (string id, HttpContext context, PersonJobs store, ActivityLog log) =>
            Saved(context, () => store.DeleteJob(id), job => { log.Record(context, "users", "ad.job.delete", $"Deleted the job {job.Name}"); return new { }; }));

        app.MapPost("/api/people/flows", (PersonFlowForm form, HttpContext context, PersonJobs store, ActivityLog log) =>
            Saved(context, () => store.SaveFlow(form, ActivityLog.Who(context)), flow => { log.Record(context, "users", form.Id is { Length: > 0 } ? "ad.workflow.edit" : "ad.workflow.create", $"{(form.Id is { Length: > 0 } ? "Edited" : "Created")} the workflow {flow.Name}"); return new { id = flow.Id }; }));

        app.MapPost("/api/people/flows/{id}/on", (string id, FlowOnForm form, HttpContext context, PersonJobs store, ActivityLog log) =>
            Saved(context, () => (store.TurnOn(id, form.On), "The workflow no longer exists."), flow => { log.Record(context, "users", "ad.workflow.edit", $"{(form.On ? "Enabled" : "Disabled")} the workflow {flow.Name}"); return new { }; }));

        app.MapPost("/api/people/flows/{id}/delete", (string id, HttpContext context, PersonJobs store, ActivityLog log) =>
            Saved(context, () => (store.DeleteFlow(id), "The workflow no longer exists."), flow => { log.Record(context, "users", "ad.workflow.delete", $"Deleted the workflow {flow.Name}"); return new { }; }));

        // What the run window shows: the parts and their steps, and about each person their groups, manager, direct reports, computers and home folder.
        app.MapPost("/api/people/look", (PersonLookForm form, HttpContext context, PersonJobs store, PersonPlans plans, IDirectoryTools tools, IOffboardDirectory directory, Channels channels) =>
            UsersApi.Try(context, Permissions.AdView, async () =>
            {
                var stop = context.RequestAborted;
                var plan = form.Plan is { Length: > 0 } ? plans.Find(form.Plan) ?? throw Gone() : null;
                if (plan is not null && !Sees(context, plan))
                {
                    return Access.NotAllowed();
                }
                var what = plan is null ? Source.Of(store, form.Flow, form.Job) : null;
                var kinds = (plan?.Stages ?? what!.Stages()).SelectMany(s => s.Steps).Select(s => s.Kind).ToHashSet();
                var people = new List<object>();
                foreach (var name in Names(plan?.User is { } on ? [on] : form.Users, none: true))
                {
                    var u = await tools.User(name, stop);
                    people.Add(new
                    {
                        username = u.Username, name = u.Name ?? u.Username, dn = u.Dn, where = u.Where, manager = u.Manager, managerDn = u.ManagerDn, groups = u.Groups, home = u.More?.HomeFolder,
                        reports = kinds.Contains("reports") ? await directory.Reports(u.Dn, stop) : [], computers = kinds.Contains("computers") ? await directory.ManagedComputers(u.Dn, stop) : [],
                        signedIn = plans.SignedIn(u.Username).Where(c => DeviceGroups.Sees(context, c)).Select(c => c.Computer),
                    });
                }
                // What a job leaves open: the share in Settings, and for an offboarding its OU too, or else the ones used last.
                var set = tools.State();
                var (lastOu, lastShare) = plans.Used();
                var leaving = plan?.Leaving ?? what!.When == PersonJobs.Last;
                var (moveTo, archiveTo) = ((leaving ? Words.Blank(set?.LeaverOu) : null) ?? lastOu, Words.Blank(set?.ArchiveShare) ?? lastShare);
                return Results.Ok(new
                {
                    people, fields = what?.Fields ?? [], stages = what?.Stages().Select(s => new { name = s.Name, days = s.Days, steps = s.Steps.Select(x => new { kind = x.Kind, values = x.Values }) }), plan = plan is null ? null : plans.View(plan, MayChange(context, plan)),
                    exchange = kinds.Contains("hide") && await directory.HasExchange(stop), mail = channels.CanEmail, moveTo, archiveTo, joins = (set?.NewUserGroups ?? []).Select(g => g.Name), now = plans.LocalNow, zone = plans.ZoneName, startedBy = ActivityLog.Who(context),
                });
            }, change: false));

        // Runs it now, or schedules it. Confirm it's you once when a step takes it by hand, and always for an offboarding.
        app.MapPost("/api/people/run", (PersonRunForm form, HttpContext context, PersonJobs store, PersonPlans plans, IDirectoryTools tools, ActivityLog log) => Tried(context, async () =>
        {
            var what = Source.Of(store, form.Flow, form.Job);
            var at = plans.When(form.When) ?? throw new ToolProblem("Pick a time later than now.");
            var now = string.IsNullOrWhiteSpace(form.When) || form.When == "now";
            var values = Filled(what.Fields, form.Values);
            var stages = what.Stages();
            Set(plans, stages, form.Days, form.Changes, at);
            Ready(stages);
            var makes = PersonSteps.Makes(stages[0].Steps);
            var steps = stages.SelectMany(s => s.Steps).Where(s => !s.Off).ToList();
            if (Refuse(context, steps, what.When == PersonJobs.Last, []) is { } refused)
            {
                return refused;
            }
            List<AdUser> users = [];
            foreach (var name in makes ? [] : Names(form.Users))
            {
                users.Add(await tools.User(name, context.RequestAborted));
            }
            if (Refuse(context, steps, false, users.Select(u => (u.Username, u.Dn))) is { } outside)
            {
                return outside;
            }
            var by = PlanWho.Of(Who.Of(context.User), ActivityLog.Who(context));
            PersonPlan Of(AdUser? u) => new()
            {
                Flow = what.Flow, FlowName = what.Name, When = what.When, User = u?.Username, Name = u is null ? PersonSteps.Fill(stages[0].Steps[0].Values.GetValueOrDefault("name"), values) : u.Name ?? u.Username, Dn = u?.Dn, Sid = u?.More?.Sid, Values = new(values), Day = at, By = by, Stages = PersonJobs.Copy(stages),
            };
            var made = plans.Add(makes ? [Of(null)] : [.. users.Select(Of)]);
            foreach (var p in made)
            {
                log.Record(context, "users", "ad.workflow.plan", $"{(now ? "Started" : "Scheduled")} {what.Name} for {p.User ?? p.Name}", detail: $"{p.Stages[0].Name} runs {(now && p.Stages[0].Days == 0 ? "now" : plans.Shown(p.Stages[0].At))}.");
                // Not tied to the page: closing it must not leave a job half done.
                if (now && p.Stages[0].Days == 0)
                {
                    await plans.Run(p.Id, by.Who(), by.Name, ActivityLog.Address(context), CancellationToken.None);
                }
            }
            return Results.Ok(new { plans = made.Select(p => plans.Find(p.Id)).OfType<PersonPlan>().Select(p => plans.View(p, true)) });
        }));

        // Changes one that is waiting: its day, the days of its later parts, and the steps that have not run.
        app.MapPost("/api/people/plans/{id}", (string id, PersonRunForm form, HttpContext context, PersonPlans plans, ActivityLog log) => Tried(context, () =>
        {
            var p = Theirs(context, plans, id);
            var open = p.Stages.Where(s => s.State == PersonPlans.Scheduled || (s.State == PersonPlans.Failed && s.Resolved is null)).ToList();
            if (open.Count == 0)
            {
                throw new ToolProblem("Nothing is left to change. What ran stays as it is.", StatusCodes.Status409Conflict);
            }
            // The day it counts from stays once its first part ran.
            var at = p.Stages[0].State == PersonPlans.Scheduled ? form.When == plans.Local(p.Day) ? p.Day : plans.When(form.When) ?? throw new ToolProblem("Pick a time later than now.") : p.Day;
            Set(plans, p.Stages, form.Days, form.Changes, at);
            Ready(open);
            if (Refuse(context, open.SelectMany(s => s.Steps).Where(s => !s.Off), p.Leaving, p is { User: { } u, Dn: { } dn } ? [(u, dn)] : []) is { } refused)
            {
                return Task.FromResult(refused);
            }
            (p.Day, p.By) = (at, PlanWho.Of(Who.Of(context.User), ActivityLog.Who(context)));
            if (!plans.Edit(p))
            {
                throw new ToolProblem("Part of it started running in the meantime. Open it again to change what is left.", StatusCodes.Status409Conflict);
            }
            log.Record(context, "users", "ad.workflow.plan", $"Changed {p.FlowName} for {p.User ?? p.Name}", detail: $"{open[0].Name} runs {plans.Shown(open[0].At)}.");
            return Task.FromResult(Results.Ok(new { plans = new[] { plans.View(plans.Find(id)!, true) } }));
        }));

        // The next part now, as the person asking: all of it, or what did not work and did not run when it failed.
        app.MapPost("/api/people/plans/{id}/run", (string id, HttpContext context, PersonPlans plans) => Tried(context, async () =>
        {
            var p = Theirs(context, plans, id);
            if (p.Next() is not { State: not PersonPlans.Running } s)
            {
                throw new ToolProblem("This has already run or was cancelled.", StatusCodes.Status409Conflict);
            }
            if (Refuse(context, s.Steps.Where(x => !x.Off && x.State is not (PersonPlans.Done or PersonPlans.Skipped)), p.Leaving, p is { User: { } u, Dn: { } dn } ? [(u, dn)] : []) is { } refused)
            {
                return refused;
            }
            var ran = await plans.Run(id, Who.Of(context.User), ActivityLog.Who(context), ActivityLog.Address(context), CancellationToken.None) ?? throw new ToolProblem("This has already run or was cancelled.", StatusCodes.Status409Conflict);
            return Results.Ok(new { state = ran.State, problem = ran.Problem ?? ran.Wrong?.Detail, plan = plans.View(plans.Find(id)!, true) });
        }));

        app.MapPost("/api/people/plans/{id}/cancel", (string id, HttpContext context, PersonPlans plans, ActivityLog log) => Tried(context, () =>
        {
            var p = Theirs(context, plans, id);
            var count = plans.Cancel(id);
            if (count == 0)
            {
                throw new ToolProblem("This has already run or was cancelled.", StatusCodes.Status409Conflict);
            }
            log.Record(context, "users", "ad.workflow.cancel", $"Cancelled {(p.Stages.Count > count ? "the rest of " : "")}{p.FlowName} for {p.User ?? p.Name}", detail: $"{count} {(count == 1 ? "job" : "jobs")} will not run");
            return Task.FromResult(Results.Ok(new { cancelled = count, plan = plans.View(plans.Find(id)!, true) }));
        }));

        app.MapPost("/api/people/plans/{id}/resolve", (string id, HttpContext context, PersonPlans plans, ActivityLog log) => Tried(context, () =>
        {
            var p = Theirs(context, plans, id);
            var s = plans.Resolve(id, ActivityLog.Who(context)) ?? throw new ToolProblem("This is no longer waiting for anyone.", StatusCodes.Status409Conflict);
            log.Record(context, "users", "ad.workflow.resolve", $"Marked {s.Name} for {p.User ?? p.Name} as resolved");
            return Task.FromResult(Results.Ok(new { plan = plans.View(plans.Find(id)!, true) }));
        }));

        // The Users column: everyone with an offboarding, inside what the person's roles show.
        app.MapGet("/api/people/leaving", (HttpContext context, PersonPlans plans) => !Access.Can(context, Permissions.AdView) ? Access.NotAllowed()
            : Results.Ok(plans.All().Where(p => p.Leaving && p.User is not null && Sees(context, p)).GroupBy(p => p.User, StringComparer.OrdinalIgnoreCase).Select(g => plans.Brief(g.Last()))));

        // One person's offboarding, for their Offboarding tab.
        app.MapGet("/api/people/leaving/{username}", (string username, HttpContext context, PersonPlans plans) => !Access.Can(context, Permissions.AdView) ? Access.NotAllowed()
            : Results.Ok(new { plan = plans.Leaving(username) is { } p && Sees(context, p) ? plans.View(p, MayChange(context, p)) : null }));
    }

    // --- Who may ---

    /// <summary>Whether these OUs hold someone. Someone without an account yet is in none, and shows to everyone who sees users.</summary>
    public static bool Covers(IReadOnlyList<string>? reach, string? dn) => dn is null || reach is null || reach.Any(ou => Ldap.Under(dn, ou));

    private static bool Covers(HttpContext context, string permission, string? dn) => Covers(context.RequestServices.GetRequiredService<Roles>().Reach(Who.Of(context.User), permission), dn);

    /// <summary>Whether they may know of it: anyone who sees users, for people their roles cover.</summary>
    public static bool Sees(HttpContext context, PersonPlan p) => Access.Can(context, Permissions.AdView) && Covers(context, Permissions.AdView, p.Dn);

    /// <summary>Whether they may run, change or cancel it: whoever scheduled it, whoever manages workflows for people, and for an offboarding whoever may disable that account.</summary>
    public static bool MayChange(HttpContext context, PersonPlan p)
    {
        var who = Who.Of(context.User);
        return Sees(context, p) && (Access.Can(context, Permissions.AdWorkflows) || (who.Source == p.By.Source && string.Equals(who.Username, p.By.Username, StringComparison.OrdinalIgnoreCase))
            || (p.Leaving && Access.Can(context, Permissions.AdEnable) && Covers(context, Permissions.AdEnable, p.Dn)));
    }

    private static PersonPlan Theirs(HttpContext context, PersonPlans plans, string id)
    {
        var p = plans.Find(id) is { } found && Sees(context, found) ? found : throw Gone();
        return MayChange(context, p) ? p : throw new ToolProblem($"Access denied. Only {p.By.Name}, or someone with the {Permissions.NameOf(Permissions.AdWorkflows)} permission, can change this.", StatusCodes.Status403Forbidden);
    }

    // Each step's permission, on each person, and Confirm it's you when a step takes it.
    private static IResult? Refuse(HttpContext context, IEnumerable<PlanStep> steps, bool confirm, IEnumerable<(string User, string Dn)> on)
    {
        var kinds = steps.Select(s => PersonSteps.Of(s.Kind)).ToList();
        var needs = kinds.Select(k => k.Permission).Distinct().ToList();
        if (needs.FirstOrDefault(p => !Access.Can(context, p)) is { } missing)
        {
            return JobsApi.Forbidden($"Access denied. This requires the {Permissions.NameOf(missing)} permission.");
        }
        foreach (var (user, dn) in on)
        {
            if (needs.FirstOrDefault(p => Permissions.Scoped.Contains(p) && !Covers(context, p, dn)) is { } outside)
            {
                return JobsApi.Forbidden($"Access denied. Your roles do not cover {user} for {Permissions.NameOf(outside)}.");
            }
        }
        return confirm || kinds.Any(k => k.Confirm) ? context.RequestServices.GetRequiredService<Confirmations>().Refuse(context) : null;
    }

    private static Task<IResult> Tried(HttpContext context, Func<Task<IResult>> work) => UsersApi.Try(context, Permissions.AdView, work);

    private static IResult Saved<T>(HttpContext context, Func<(T?, string?)> save, Func<T, object> done) where T : class
    {
        if (Access.RefuseUnless(context, Permissions.AdWorkflows) is { } refused)
        {
            return refused;
        }
        var (saved, problem) = save();
        return saved is null ? Results.BadRequest(new { error = problem }) : Results.Ok(done(saved));
    }

    private static ToolProblem Gone() => new("This is no longer in the Queue.", StatusCodes.Status404NotFound);

    // --- What is run ---

    /// <summary>The workflow or the job someone picked, with its fields and its jobs as they are now.</summary>
    private sealed record Source(string Flow, string Name, string When, List<PersonField> Fields, List<(PersonJob Job, int Days)> Jobs)
    {
        public static Source Of(PersonJobs store, string? flow, string? job)
        {
            List<(PersonJob, int)> parts;
            PersonFlow? w = null;
            if (flow is { Length: > 0 })
            {
                w = store.Flow(flow) ?? throw new ToolProblem("The workflow no longer exists.", StatusCodes.Status404NotFound);
                if (!w.On)
                {
                    throw new ToolProblem($"{w.Name} is disabled. Enable it to run it.");
                }
                var jobs = store.Jobs();
                parts = [.. w.Jobs.Select(x => (jobs.FirstOrDefault(j => j.Id == x.Job) ?? throw new ToolProblem($"A job of {w.Name} no longer exists."), x.Days))];
            }
            else
            {
                parts = [(store.Job(job) ?? throw new ToolProblem("That job no longer exists.", StatusCodes.Status404NotFound), 0)];
            }
            // A field two jobs ask for is filled in once.
            var fields = parts.SelectMany(p => p.Item1.Fields).GroupBy(f => f.Label, StringComparer.OrdinalIgnoreCase)
                .Select(g => new PersonField { Label = g.First().Label, Kind = g.First().Kind, Choices = g.First().Choices, Required = g.Any(f => f.Required) }).ToList();
            return new Source(w?.Id ?? "", w?.Name ?? parts[0].Item1.Name, w?.When ?? (PersonSteps.Makes(parts[0].Item1.Steps) ? PersonJobs.First : PersonJobs.Hand), fields, parts);
        }

        public List<PlanStage> Stages() => [.. Jobs.Select((p, i) => new PlanStage { N = i + 1, Days = p.Days, Job = p.Job.Id, Name = p.Job.Name, Goon = p.Job.Goon, Steps = [.. p.Job.Steps.Select(s => new PlanStep { Kind = s.Kind, Values = new(s.Values) })] })];
    }

    private static List<string> Names(List<string>? users, bool none = false)
    {
        var names = (users ?? []).Select(n => n?.Trim() ?? "").Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names.Count <= MostAtOnce && (none || names.Count > 0) ? names : throw new ToolProblem(names.Count == 0 ? "Select the user to run it on." : $"Select up to {MostAtOnce} users.");
    }

    private static Dictionary<string, string> Filled(List<PersonField> fields, Dictionary<string, string>? given)
    {
        var all = (given ?? []).ToDictionary(v => v.Key.Trim(), v => (v.Value ?? "").Trim(), StringComparer.OrdinalIgnoreCase);
        if (fields.FirstOrDefault(f => f.Required && all.GetValueOrDefault(f.Label, "").Length == 0) is { } empty)
        {
            throw new ToolProblem($"Enter {empty.Label}.");
        }
        if (fields.FirstOrDefault(f => f.Kind == "choice" && all.GetValueOrDefault(f.Label) is { Length: > 0 } v && !f.Choices.Contains(v)) is { } odd)
        {
            throw new ToolProblem($"Pick one of the choices for {odd.Label}.");
        }
        // Only what is asked for is kept: a field left empty is empty, and not the user's own manager.
        return fields.ToDictionary(f => f.Label, f => all.GetValueOrDefault(f.Label, ""), StringComparer.OrdinalIgnoreCase);
    }

    // The days, and what was changed for this person. Only a part that has not run can change.
    private static void Set(PersonPlans plans, List<PlanStage> stages, List<int>? days, List<StepChange>? changes, DateTime at)
    {
        for (var i = 0; i < stages.Count; i++)
        {
            var s = stages[i];
            if (s.State is PersonPlans.Scheduled)
            {
                s.Days = days is not null && i < days.Count ? Math.Clamp(days[i], 0, 365) : s.Days;
                s.At = plans.After(at, s.Days);
            }
            if (i > 0 && s.Days < stages[i - 1].Days)
            {
                throw new ToolProblem($"{s.Name} must run after {stages[i - 1].Name}.");
            }
        }
        foreach (var c in changes ?? [])
        {
            if (stages.ElementAtOrDefault(c.Stage) is not { } stage || stage.Steps.ElementAtOrDefault(c.Step) is not { } step)
            {
                throw new ToolProblem("The workflow was changed in the meantime. Open this again.", StatusCodes.Status409Conflict);
            }
            if (stage.State is not (PersonPlans.Scheduled or PersonPlans.Failed) || step.State is PersonPlans.Done or PersonPlans.Skipped)
            {
                continue;
            }
            // Without its first step there is no user for the rest to run on.
            step.Off = c.Off && step.Kind != "create";
            if (c.Value is { } value && PersonSteps.Settable.TryGetValue(step.Kind, out var key))
            {
                step.Values[key] = value.Length <= 4000 ? value.Trim() : throw new ToolProblem("A value can be up to 4,000 characters.");
            }
        }
    }

    // What has to be filled in before it can run.
    private static void Ready(List<PlanStage> stages)
    {
        var steps = stages.SelectMany(s => s.Steps).Where(s => !s.Off).ToList();
        if (steps.Count == 0)
        {
            throw new ToolProblem("Select at least one step.");
        }
        if (steps.Any(s => s.Kind == "move" && string.IsNullOrWhiteSpace(s.Values.GetValueOrDefault("ou"))))
        {
            throw new ToolProblem("Select the OU to move to.");
        }
        if (steps.Any(s => s.Kind == "archive" && !s.Values.GetValueOrDefault("to", "").StartsWith(@"\\", StringComparison.Ordinal)))
        {
            throw new ToolProblem(PersonSteps.BadShare);
        }
    }

    // How the newest run went, and when the next one is.
    private static object? LastOf(IEnumerable<PersonPlan> plans, Func<PlanStage, bool> which) => plans.SelectMany(p => p.Stages.Where(which).Select(s => (Plan: p, Stage: s))).Where(x => x.Stage.Ran is not null).OrderByDescending(x => x.Stage.Ran).Select(x => new
    {
        at = x.Stage.Ran, state = x.Stage.State, name = x.Plan.Name, problem = x.Stage.State == PersonPlans.Failed && x.Stage.Resolved is null ? x.Stage.Problem ?? x.Stage.Wrong?.Detail : null,
    }).FirstOrDefault();

    private static DateTime? NextOf(IEnumerable<PersonPlan> plans, Func<PlanStage, bool> which) => plans.SelectMany(p => p.Stages).Where(s => s.State == PersonPlans.Scheduled && which(s)).Select(s => (DateTime?) s.At).Min();
}
