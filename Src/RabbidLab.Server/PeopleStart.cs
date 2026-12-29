using System.Text.Json;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>Makes people.json the first time: the jobs and workflows Rabbid Lab starts with, and what was in people-workflows.json and offboarding.json before 1.1.588. Those two files are left as they are.</summary>
public static class PeopleStart
{
    public static void Make(IServiceProvider services)
    {
        var (folder, store, clock) = (services.GetRequiredService<DataFolder>(), services.GetRequiredService<PersonJobs>(), services.GetRequiredService<TimeProvider>());
        if (store.File.Exists)
        {
            return;
        }
        var flows = folder.Json<OldFlows>("people-workflows.json", JsonStyle.Indented).Read();
        var leaving = folder.Json<OldLeaving>("offboarding.json", JsonStyle.Indented).Read();
        var now = clock.GetUtcNow().UtcDateTime;
        var file = new PeopleFile { MoveTo = leaving.MoveTo, ArchiveTo = leaving.ArchiveTo };
        foreach (var f in flows.Flows.Where(f => f.Steps.Count > 0))
        {
            var steps = f.Steps.Where(s => PersonSteps.All.Any(k => k.Key == s.Kind)).ToList();
            file.Jobs.Add(new PersonJob { Id = $"{f.Id}-job", Name = f.Name, Fields = f.Fields, Steps = steps, By = f.By, Changed = f.Changed });
            file.Flows.Add(new PersonFlow { Id = f.Id, Name = f.Name, On = f.On, When = PersonSteps.Makes(steps) ? PersonJobs.First : PersonJobs.Hand, Jobs = [new PersonFlowJob { Job = $"{f.Id}-job" }], By = f.By, Changed = f.Changed });
            file.Plans.AddRange(f.Runs.Select(r => Ran(r, f, null)));
        }
        var told = file.Plans.Select(p => p.Id).ToHashSet();
        file.Plans.AddRange(flows.Planned.Where(p => p.Run is null || !told.Contains(p.Run.Id)).Select(p => Planned(p, flows.Flows.FirstOrDefault(f => f.Id == p.Flow))));
        file.Plans.AddRange(leaving.Plans.Select(Leaving));
        Starting(file, now);
        file.Plans = [.. file.Plans.OrderBy(p => p.Made)];
        lock (store.File.Gate)
        {
            store.File.Save(file);
        }
    }

    // --- What everyone starts with ---

    private const string Close = "close-account";
    private const string Remove = "remove-access";
    private const string Delete = "delete-account";

    private static PersonStep Step(string kind, params (string Key, string Value)[] values) => new() { Kind = kind, Values = values.ToDictionary(v => v.Key, v => v.Value) };

    private static void Starting(PeopleFile file, DateTime now)
    {
        void Job(string id, string name, string about, List<PersonField> fields, bool goon, params PersonStep[] steps) =>
            file.Jobs.Add(new PersonJob { Id = id, Name = name, About = about, Fields = fields, Goon = goon, Steps = [.. steps], Changed = now });
        Job(Close, "Close the account", "Blocks sign-in, hands over their direct reports and tells their manager.", [], true,
            Step("disable"), Step("password", ("change", "no")), Step("signout"), Step("hide"), Step("reports", ("to", "{Manager}")), Step("contact"), Step("note", ("text", "Offboarded {Last day} by {Started by}.")),
            Step("email", ("to", "{Manager}"), ("about", PersonSteps.Finished)));
        Job(Remove, "Remove access", "Takes the user out of their groups and moves the account and the home folder away.", [], true, Step("ungroup"), Step("move"), Step("computers"), Step("archive"));
        Job(Delete, "Delete the account", "Deletes the archived home folder and the account.", [], true, Step("purge"), Step("delete"));
        file.Flows.Add(new PersonFlow
        {
            Id = "offboard", Name = "Offboard a user", When = PersonJobs.Last, Changed = now,
            Jobs = [new PersonFlowJob { Job = Close }, new PersonFlowJob { Job = Remove, Days = 7 }, new PersonFlowJob { Job = Delete, Days = 90 }],
        });
        // Someone who has set up new users already keeps only their own way of doing it.
        if (file.Flows.Any(f => f.When == PersonJobs.First))
        {
            return;
        }
        static PersonField Ask(string label, bool required = false, string kind = "text") => new() { Label = label, Kind = kind, Required = required };
        Job("create-user", "Create a new user", "Makes the account and fills in who they are.", [Ask("First name", true), Ask("Last name", true), Ask("Job title"), Ask("Department"), Ask("Manager", kind: "user")], false,
            Step("create", ("name", "{First name} {Last name}"), ("logon", "{First name}.{Last name}")), Step("props", ("title", "{Job title}"), ("department", "{Department}")), Step("manager", ("manager", "{Manager}")));
        file.Flows.Add(new PersonFlow { Id = "onboard", Name = "Onboard a new user", When = PersonJobs.First, Jobs = [new PersonFlowJob { Job = "create-user" }], Changed = now });
    }

    // --- Workflow runs, and the ones saved for a date ---

    private static PersonPlan Ran(OldRun r, OldFlow? flow, OldPlanned? p)
    {
        var early = r.Steps.FirstOrDefault(s => s.Kind.Length == 0); // it stopped before its first step
        var plan = new PersonPlan
        {
            Id = r.Id, Flow = flow?.Id ?? p?.Flow ?? "", FlowName = flow?.Name ?? p?.FlowName ?? "", When = flow is not null && PersonSteps.Makes(flow.Steps) ? PersonJobs.First : PersonJobs.Hand, User = r.User, Name = r.UserName ?? p?.Name ?? r.User ?? "A new user",
            Values = p?.Values ?? [], Day = p?.When ?? r.At, By = p?.By ?? new PlanWho { Name = r.By }, Made = p?.Made ?? r.At,
        };
        plan.Stages.Add(new PlanStage
        {
            N = 1, At = plan.Day, Job = $"{plan.Flow}-job", Name = plan.FlowName, State = r.State == PersonPlans.Done ? PersonPlans.Done : PersonPlans.Failed, Ran = r.At, RanBy = r.By, Resolved = r.Resolved, Created = r.Created, Changes = r.Changes, Problem = early?.Detail,
            Steps = [.. r.Steps.Where(s => PersonSteps.All.Any(k => k.Key == s.Kind)).Select((s, i) => new PlanStep
            {
                Kind = s.Kind, Values = flow?.Steps.ElementAtOrDefault(i) is { } was && was.Kind == s.Kind ? new(was.Values) : [], State = s.State == PersonPlans.Skipped ? "" : s.State, Detail = s.State == PersonPlans.Skipped ? "" : s.Detail,
            })],
        });
        return plan;
    }

    private static PersonPlan Planned(OldPlanned p, OldFlow? flow)
    {
        if (p.Run is { } run)
        {
            return Ran(run, flow, p);
        }
        var gone = flow is not { On: true } && p.State != PersonPlans.Cancelled;
        return new PersonPlan
        {
            Id = p.Id, Flow = p.Flow, FlowName = p.FlowName, When = flow is not null && PersonSteps.Makes(flow.Steps) ? PersonJobs.First : PersonJobs.Hand, User = p.User, Name = p.Name, Values = p.Values, Day = p.When, By = p.By, Made = p.Made,
            Stages = [new PlanStage
            {
                N = 1, At = p.When, Job = $"{p.Flow}-job", Name = p.FlowName, State = gone ? PersonPlans.Failed : p.State, Problem = gone ? $"The workflow {p.FlowName} was deleted or disabled." : null,
                Steps = [.. (flow?.Steps ?? []).Select(s => new PlanStep { Kind = s.Kind, Values = new(s.Values) })],
            }],
        };
    }

    // --- Offboardings: their three stages are the jobs of Offboard a user ---

    private static readonly (string Job, string Name, string[] Keys)[] Stages =
    [
        (Close, "Close the account", ["disable", "password", "signout", "hide", "manager", "contact", "note", "email"]), (Remove, "Remove access", ["groups", "move", "computers", "archive"]), (Delete, "Delete the account", ["purge", "delete"]),
    ];

    private static PersonPlan Leaving(OldLeaver p) => new()
    {
        Id = PersonJobs.NewId(), Flow = "offboard", FlowName = "Offboard a user", When = PersonJobs.Last, User = p.Username, Name = p.Name, Dn = p.Dn, Sid = p.Sid, Day = p.LastDay, By = p.By, Made = p.Saved, Archived = p.Archived,
        Stages = [.. p.Stages.Select(s => new PlanStage
        {
            N = s.N, Days = s.N == 1 ? 0 : s.N == 2 ? p.Days2 : p.Days3, At = s.At, Job = Stages[s.N - 1].Job, Name = Stages[s.N - 1].Name, Goon = true, State = s.State, Ran = s.Ran, RanBy = s.RanBy, Reminded = s.Reminded,
            Steps = [.. Stages[s.N - 1].Keys.Select(key => LeavingStep(key, p, s))],
        })],
    };

    private static PlanStep LeavingStep(string key, OldLeaver p, OldStage stage)
    {
        var o = p.Options;
        var step = key switch
        {
            "password" => Step("password", ("change", "no")),
            "manager" => Step("reports", ("to", o.ReportsTo ?? "")),
            "note" => Step("note", ("text", Words.Blank(o.NoteText) ?? "Offboarded {Last day} by {Started by}.")),
            "email" => Step("email", ("to", "{Manager}"), ("about", PersonSteps.Finished)),
            "groups" => Step("ungroup", ("keep", string.Join('\n', o.Keep))),
            "move" => Step("move", ("ou", o.MoveTo ?? "")),
            "archive" => Step("archive", ("to", o.ArchiveTo ?? "")),
            _ => Step(key),
        };
        var ran = stage.Results.FirstOrDefault(r => r.Key == key);
        return new PlanStep { Kind = step.Kind, Values = step.Values, Off = !stage.Steps.Contains(key), State = ran?.State ?? "", Detail = ran?.Detail ?? "" };
    }

    // --- The files as they were ---

    public sealed class OldFlows
    {
        public List<OldFlow> Flows { get; set; } = [];
        public List<OldPlanned> Planned { get; set; } = [];
    }

    public sealed class OldFlow
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public bool On { get; set; } = true;
        public List<PersonField> Fields { get; set; } = [];
        public List<PersonStep> Steps { get; set; } = [];
        public string? By { get; set; }
        public DateTime Changed { get; set; }
        public List<OldRun> Runs { get; set; } = [];
    }

    public sealed class OldRun
    {
        public string Id { get; set; } = "";
        public DateTime At { get; set; }
        public string By { get; set; } = "";
        public string? User { get; set; }
        public string? UserName { get; set; }
        public string State { get; set; } = "";
        public bool Created { get; set; }
        public List<OldResult> Steps { get; set; } = [];
        public List<string> Changes { get; set; } = [];
        public string? Resolved { get; set; }
    }

    // A workflow step's result has a kind, an offboarding step's a key.
    public sealed class OldResult
    {
        public string Kind { get; set; } = "";
        public string Key { get; set; } = "";
        public string State { get; set; } = "";
        public string Detail { get; set; } = "";
    }

    public sealed class OldPlanned
    {
        public string Id { get; set; } = "";
        public string Flow { get; set; } = "";
        public string FlowName { get; set; } = "";
        public string? User { get; set; }
        public string Name { get; set; } = "";
        public Dictionary<string, string> Values { get; set; } = [];
        public DateTime When { get; set; }
        public PlanWho By { get; set; } = new();
        public DateTime Made { get; set; }
        public string State { get; set; } = "";
        public OldRun? Run { get; set; }
    }

    public sealed class OldLeaving
    {
        public List<OldLeaver> Plans { get; set; } = [];
        public string? MoveTo { get; set; }
        public string? ArchiveTo { get; set; }
    }

    public sealed class OldLeaver
    {
        public string Username { get; set; } = "";
        public string Name { get; set; } = "";
        public string Dn { get; set; } = "";
        public string? Sid { get; set; }
        public DateTime LastDay { get; set; }
        public int Days2 { get; set; }
        public int Days3 { get; set; }
        public OldOptions Options { get; set; } = new();
        public PlanWho By { get; set; } = new();
        public DateTime Saved { get; set; }
        public string? Archived { get; set; }
        public List<OldStage> Stages { get; set; } = [];
    }

    public sealed class OldOptions
    {
        public string? ReportsTo { get; set; }
        public string? NoteText { get; set; }
        public List<string> Keep { get; set; } = [];
        public string? MoveTo { get; set; }
        public string? ArchiveTo { get; set; }
    }

    public sealed class OldStage
    {
        public int N { get; set; }
        public DateTime At { get; set; }
        public string State { get; set; } = "";
        public DateTime? Ran { get; set; }
        public string? RanBy { get; set; }
        public bool Reminded { get; set; }
        public List<string> Steps { get; set; } = [];
        public List<OldResult> Results { get; set; } = [];
    }
}
