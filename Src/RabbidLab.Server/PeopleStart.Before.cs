using RabbidLab.Shared;

namespace RabbidLab.Server;

// before 1.1.588 this was in people-workflows.json and offboarding.json, those two stay where they are
public static partial class PeopleStart
{
    private static readonly string[] CloseSteps = ["disable", "password", "signout", "hide", "manager", "contact", "note", "email"];
    private static readonly string[] RemoveSteps = ["groups", "move", "computers", "archive"];
    private static readonly string[] DeleteSteps = ["purge", "delete"];

    // an old offboarding always had these three parts
    private static readonly (string Job, string Name, string[] Steps)[] OldParts =
    [
        (Close, CloseName, CloseSteps),
        (Remove, RemoveName, RemoveSteps),
        (Delete, DeleteName, DeleteSteps),
    ];

    private static PeopleFile FromBefore(DataFolder folder)
    {
        var old = folder.Json<OldFlows>("people-workflows.json", JsonStyle.Indented).Read();
        var leaving = folder.Json<OldLeaving>("offboarding.json", JsonStyle.Indented).Read();
        var file = new PeopleFile { MoveTo = leaving.MoveTo, ArchiveTo = leaving.ArchiveTo };

        foreach (var flow in old.Flows.Where(flow => flow.Steps.Count > 0))
        {
            var steps = flow.Steps.FindAll(step => PersonSteps.Exists(step.Kind));
            file.Jobs.Add(new PersonJob
            {
                Id = JobIdOf(flow.Id),
                Name = flow.Name,
                Fields = flow.Fields,
                Steps = steps,
                By = flow.By,
                Changed = flow.Changed,
            });
            file.Flows.Add(new PersonFlow
            {
                Id = flow.Id,
                Name = flow.Name,
                On = flow.On,
                When = WhenOf(steps),
                Jobs = [new PersonFlowJob { Job = JobIdOf(flow.Id) }],
                By = flow.By,
                Changed = flow.Changed,
            });
            file.Plans.AddRange(flow.Runs.Select(run => PlanOf(run, flow, null)));
        }

        // a planned one that ran is in the runs too
        var added = file.Plans.Select(plan => plan.Id).ToHashSet();
        foreach (var planned in old.Planned.Where(planned => planned.Run is null || !added.Contains(planned.Run.Id)))
        {
            file.Plans.Add(PlanOf(planned, old.Flows.Find(flow => flow.Id == planned.Flow)));
        }
        file.Plans.AddRange(leaving.Plans.Select(PlanOf));
        return file;
    }

    private static string JobIdOf(string flowId) => $"{flowId}-job";

    private static string WhenOf(List<PersonStep>? steps) =>
        steps is not null && PersonSteps.Makes(steps) ? PersonJobs.First : PersonJobs.Hand;

    private static PersonPlan PlanOf(OldPlanned planned, OldFlow? flow)
    {
        if (planned.Run is { } run)
        {
            return PlanOf(run, flow, planned);
        }

        var isGone = flow is not { On: true } && planned.State != PersonPlans.Cancelled;
        return new PersonPlan
        {
            Id = planned.Id,
            Flow = planned.Flow,
            FlowName = planned.FlowName,
            When = WhenOf(flow?.Steps),
            User = planned.User,
            Name = planned.Name,
            Values = planned.Values,
            Day = planned.When,
            By = planned.By,
            Made = planned.Made,
            Stages =
            [
                new PlanStage
                {
                    N = 1,
                    At = planned.When,
                    Job = JobIdOf(planned.Flow),
                    Name = planned.FlowName,
                    State = isGone ? PersonPlans.Failed : planned.State,
                    Problem = isGone ? $"The workflow {planned.FlowName} was deleted or disabled." : null,
                    Steps = [.. (flow?.Steps ?? []).Select(step => new PlanStep { Kind = step.Kind, Values = new(step.Values) })],
                },
            ],
        };
    }

    private static PersonPlan PlanOf(OldRun run, OldFlow? flow, OldPlanned? planned)
    {
        var plan = new PersonPlan
        {
            Id = run.Id,
            Flow = flow?.Id ?? planned?.Flow ?? "",
            FlowName = flow?.Name ?? planned?.FlowName ?? "",
            When = WhenOf(flow?.Steps),
            User = run.User,
            Name = run.UserName ?? planned?.Name ?? run.User ?? "A new user",
            Values = planned?.Values ?? [],
            Day = planned?.When ?? run.At,
            By = planned?.By ?? new PlanWho { Name = run.By },
            Made = planned?.Made ?? run.At,
        };
        plan.Stages.Add(new PlanStage
        {
            N = 1,
            At = plan.Day,
            Job = JobIdOf(plan.Flow),
            Name = plan.FlowName,
            State = run.State == PersonPlans.Done ? PersonPlans.Done : PersonPlans.Failed,
            Ran = run.At,
            RanBy = run.By,
            Resolved = run.Resolved,
            Created = run.Created,
            Changes = run.Changes,

            // no kind means it stopped before the first step
            Problem = run.Steps.Find(step => step.Kind.Length == 0)?.Detail,
            Steps = [.. run.Steps.Where(step => PersonSteps.Exists(step.Kind)).Select((step, index) => StepOf(step, index, flow))],
        });
        return plan;
    }

    // back then skipped meant it never got to it
    private static PlanStep StepOf(OldResult result, int index, OldFlow? flow)
    {
        var isSkipped = result.State == PersonPlans.Skipped;
        var step = flow?.Steps.ElementAtOrDefault(index);
        return new PlanStep
        {
            Kind = result.Kind,
            Values = step is not null && step.Kind == result.Kind ? new(step.Values) : [],
            State = isSkipped ? "" : result.State,
            Detail = isSkipped ? "" : result.Detail,
        };
    }

    private static PersonPlan PlanOf(OldLeaver leaver) => new()
    {
        Id = Ids.New(),
        Flow = Offboard,
        FlowName = OffboardName,
        When = PersonJobs.Last,
        User = leaver.Username,
        Name = leaver.Name,
        Dn = leaver.Dn,
        Sid = leaver.Sid,
        Day = leaver.LastDay,
        By = leaver.By,
        Made = leaver.Saved,
        Archived = leaver.Archived,
        Stages = [.. leaver.Stages.Select(stage => StageOf(leaver, stage))],
    };

    private static PlanStage StageOf(OldLeaver leaver, OldStage stage)
    {
        var part = OldParts[stage.N - 1];
        int[] days = [0, leaver.Days2, leaver.Days3];
        return new PlanStage
        {
            N = stage.N,
            Days = days[stage.N - 1],
            At = stage.At,
            Job = part.Job,
            Name = part.Name,
            Goon = true,
            State = stage.State,
            Ran = stage.Ran,
            RanBy = stage.RanBy,
            Reminded = stage.Reminded,
            Steps = [.. part.Steps.Select(key => StepOf(key, leaver.Options, stage))],
        };
    }

    private static PlanStep StepOf(string key, OldOptions options, OldStage stage)
    {
        var step = key switch
        {
            "password" => Step("password", ("change", "no")),
            "manager" => Step("reports", ("to", options.ReportsTo ?? "")),
            "note" => Step("note", ("text", Words.Blank(options.NoteText) ?? OffboardNote)),
            "email" => Step("email", ("to", "{Manager}"), ("about", PersonSteps.Finished)),
            "groups" => Step("ungroup", ("keep", string.Join('\n', options.Keep))),
            "move" => Step("move", ("ou", options.MoveTo ?? "")),
            "archive" => Step("archive", ("to", options.ArchiveTo ?? "")),
            _ => Step(key),
        };
        var result = stage.Results.Find(result => result.Key == key);
        return new PlanStep
        {
            Kind = step.Kind,
            Values = step.Values,
            Off = !stage.Steps.Contains(key),
            State = result?.State ?? "",
            Detail = result?.Detail ?? "",
        };
    }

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

    // a workflow step has a kind, an offboarding step a key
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
