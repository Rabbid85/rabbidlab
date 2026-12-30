namespace RabbidLab.Server;

public sealed partial class QueueView
{
    // a step in the side panel, Text and Limits only for what someone ran by hand
    private sealed record StepLine(string Name, string State)
    {
        public string? Note { get; init; }
        public int Done { get; init; }
        public int Of { get; init; }
        public string? Text { get; init; }
        public string? Limits { get; init; }
    }

    /// <summary>one line in full, null when it's gone or not theirs to see</summary>
    public object? Detail(string from, string id) => from switch
    {
        FromRun => RunDetail(id),
        FromDevices => DeviceDetail(id),
        FromJob => JobDetail(id),
        FromPerson => PersonDetail(id),
        _ => null,
    };

    private object? RunDetail(string id)
    {
        if (history.Find(id) is not { } run || !Shows(run))
        {
            return null;
        }

        var sent = SentTo(run).ToLookup(x => x.Device, x => x.Target);
        Dictionary<string, int> next = [];
        List<StepLine> steps = [];
        foreach (var step in run.Steps)
        {
            var line = new StepLine(step.Title, step.State) { Note = step.Note };
            if (step.Device is { } device && sent[device].ToList() is { Count: > 0 } targets)
            {
                // steps go out together, so count where this one starts
                var first = next.GetValueOrDefault(device);
                next[device] = first + step.Parts;
                line = line with
                {
                    Done = step.State == JobRunner.Running
                        ? targets.Count(target => !DeviceJobs.IsOpen(target.State))
                        : targets.Count(target => Passed(target, first, step.Parts)),
                    Of = targets.Count,
                };
            }

            steps.Add(line);
        }

        return new
        {
            row = RunRow(run, SameLine(run).Count),
            steps,
            computers = ComputerLines([.. sent.Select(device => device.Key)]),
            why = run.State == JobRunner.Failed ? run.Problem : null,
        };
    }

    private static bool Passed(JobTarget target, int first, int count) =>
        target.Steps.Count >= first + count && target.Steps.Skip(first).Take(count).All(Passed);

    private static bool Passed(StepOutcome step) => step is { Exit: 0, TimedOut: false };

    private object? DeviceDetail(string id)
    {
        if (!seesDevices || ByHand().Find(sent => sent.Id == id) is not { } job || DeviceRow(job) is not { } row)
        {
            return null;
        }

        return new
        {
            row,
            steps = job.Steps.Select((step, index) => new StepLine(step.Title, StepState(job, index))
            {
                Done = job.Targets.Count(target => target.Steps.Count > index && Passed(target.Steps[index])),
                Of = job.Targets.Count,
                Text = Images.Shown(step.Text),
                Limits = $"{(step.Language == "cmd" ? "Command Prompt" : "PowerShell")}, time limit {step.Minutes} min",
            }),
            computers = ComputerLines([job.Id]),
        };
    }

    private static string StepState(DeviceJob job, int index)
    {
        var outcomes = job.Targets.Where(target => target.Steps.Count > index).Select(target => target.Steps[index]).ToList();
        if (outcomes.Exists(outcome => !Passed(outcome)))
        {
            return Failed;
        }

        if (job.Targets.Exists(target => target.State == DeviceJobs.Running))
        {
            return Running;
        }

        if (job.Targets.Exists(target => target.State == DeviceJobs.Waiting))
        {
            return Queued;
        }

        return outcomes.Count > 0 ? Done : Skipped;
    }

    private object? JobDetail(string id)
    {
        if (!seesJobs || jobs.Find(id) is not { } job || NextRow(job) is not { } row)
        {
            return null;
        }

        return new
        {
            row,
            steps = job.Steps.Select(step => new StepLine(jobs.Title(step), "")),
            computers = Array.Empty<object>(),
        };
    }

    private object? PersonDetail(string id)
    {
        if (!seesPeople || id.Split('~') is not [var planId, var number])
        {
            return null;
        }

        var plans = Get<PersonPlans>();
        if (plans.Find(planId) is not { } plan || !people.Sees(plan))
        {
            return null;
        }

        if (plan.Stages.Find(stage => NumberOf(stage) == number) is not { } stage)
        {
            return null;
        }

        List<string> about = [];
        if (plan.Flow.Length > 0)
        {
            about.Add($"Part of {plan.FlowName}.");
        }

        if (stage.State == PersonPlans.Scheduled)
        {
            about.Add($"Scheduled by {PersonName.Shown(plan.By.Name)}. It runs with their permissions at that time.");
        }

        var values = Get<PersonPlanView>().Values(plan);
        var isNext = people.CanChange(plan) && plan.Next()?.N == stage.N;
        return new
        {
            row = PersonRow(plan, stage, isNext),
            steps = stage.Steps.Where(step => !step.Off).Select(step => StepOf(step, values)),
            computers = Array.Empty<object>(),
            about = string.Join(" ", about),
        };
    }

    // how it went once it ran, what it will do until then
    private static StepLine StepOf(PlanStep step, Dictionary<string, string> values)
    {
        if (step.State.Length == 0)
        {
            return new StepLine(PersonSteps.Sentence(step, values), "");
        }

        return new StepLine(PersonSteps.Of(step.Kind).Label, step.State) { Note = step.Detail };
    }

    // every computer once, as it was left, the failed ones on top
    private List<object> ComputerLines(List<string> sent)
    {
        if (!seesDevices)
        {
            return [];
        }

        var answers = sent.SelectMany(AnswersTo).Where(answer => !hidden.Contains(answer.Target.Client));
        return
        [
            .. answers.GroupBy(answer => answer.Target.Client)
                .Select(its => (Last: its.Last().Target, Steps: its.SelectMany(answer => answer.Steps).ToList()))
                .OrderBy(computer => Order(computer.Last.State))
                .ThenBy(computer => computer.Last.Computer, StringComparer.OrdinalIgnoreCase)
                .Select(computer => new
                {
                    client = computer.Last.Client,
                    name = computer.Last.Computer,
                    state = computer.Last.State,
                    problem = computer.Last.Problem,
                    finished = computer.Last.Finished,
                    steps = computer.Steps,
                }),
        ];
    }

    private static int Order(string state)
    {
        if (DeviceJobs.HasFailed(state))
        {
            return 0;
        }

        return DeviceJobs.IsOpen(state) ? 1 : 2;
    }

    private IEnumerable<(JobTarget Target, IEnumerable<object> Steps)> AnswersTo(string device)
    {
        if (devices.Read(all => all.FirstOrDefault(sent => sent.Id == device)) is not { } job)
        {
            return [];
        }

        return job.Targets.Select(target => (target, target.Steps.Select((step, index) => (object) new
        {
            device,
            i = index,
            title = job.Steps.ElementAtOrDefault(index)?.Title ?? $"Step {index + 1}",
            exit = step.Exit,
            seconds = step.Seconds,
            timedOut = step.TimedOut,
        })));
    }
}
