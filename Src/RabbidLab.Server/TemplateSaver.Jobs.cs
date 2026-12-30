namespace RabbidLab.Server;

public sealed partial class TemplateSaver
{
    private const string NoComputers = "Add its computers before you enable it.";
    private const string InOtherWorkflow =
        "A job that reimages computers can only be in a workflow that starts when a computer is approved.";

    // jobs and workflows always arrive disabled

    private (string? Problem, string? Note) SaveJob(TemplateImportRun run, string key, Job job)
    {
        var here = jobs.Find(job.Id);
        KeepComputers(run, key, job, here);
        for (var number = 0; number < job.Steps.Count; number++)
        {
            if (job.Steps[number] is { Kind: Jobs.Scan, Scan: { Targets.Count: 0 } scan })
            {
                var had = answers.Ranges(job, number);
                scan.Targets = had.Count > 0 ? had : [.. run.Answer("ranges").Select(range => new ScanTarget { Cidr = range, Name = range })];
            }
        }

        if (here is not null && Jobs.Reimages(job.Steps))
        {
            var other = workflows.Including(here.Id).FirstOrDefault(flow => flow.When != Workflows.Approved);
            if (other is not null)
            {
                return ($"The workflow {other.Name} runs this job. {InOtherWorkflow}", null);
            }
        }

        var isOver = IsOver(job);
        var (saved, problem) = jobs.Save(FormOf(job, here?.Id, isOver), run.By, job.Id);
        if (saved is null)
        {
            return (problem, null);
        }

        if (isOver)
        {
            return (null, "Its last day has passed. Set when it runs.");
        }

        var hasNoComputers = saved.When != JobSchedule.Manual && Jobs.UsesComputers(saved) && Jobs.Nowhere(saved);
        return (null, hasNoComputers ? NoComputers : null);
    }

    private static JobForm FormOf(Job job, string? id, bool isOver) => new()
    {
        Id = id,
        Name = job.Name,
        About = job.About,
        On = false,
        Steps = job.Steps,
        All = RunsOn.Everywhere(job),
        Groups = job.Groups,
        Clients = job.Clients,
        If = job.If,
        IfText = job.IfText,
        When = isOver ? JobSchedule.Manual : job.When,
        At = job.At,
        Date = job.Date,
        Day = job.Day,
        MonthDay = job.MonthDay,
        Ends = job.Ends,
        Until = job.Until,
        Times = job.Times,
        Busy = job.Busy,
        Retry = job.Retry,
        Offline = job.Offline,
        Fails = job.Fails,
        Alert = job.Alert,
    };

    // a schedule that ended before today can't be saved again
    private bool IsOver(Job job)
    {
        var now = clock.GetLocalNow().DateTime;
        if (job.When == JobSchedule.Once)
        {
            return JobSchedule.Day(job.Date) is { } day && day + (JobSchedule.Time(job.At) ?? TimeSpan.Zero) <= now;
        }

        var hasLastDay = JobSchedule.Repeats(job.When) && job.Ends == JobSchedule.OnDate;
        return hasLastDay && JobSchedule.Day(job.Until) is { } until && until < now.Date;
    }

    private (string? Problem, string? Note) SaveWorkflow(TemplateImportRun run, string key, Workflow flow)
    {
        var here = workflows.Find(flow.Id);
        KeepComputers(run, key, flow, here);
        var form = new WorkflowForm
        {
            Id = here?.Id,
            Name = flow.Name,
            About = flow.About,
            On = false,
            When = flow.When,
            Below = flow.Below,
            Jobs = [.. flow.Steps.Select(step => step.Job).OfType<string>()],
            All = RunsOn.Everywhere(flow),
            Groups = flow.Groups,
            Clients = flow.Clients,
            If = flow.If,
            IfText = flow.IfText,
            Publish = true,
        };
        var (saved, problem) = workflows.Save(form, run.By, flow.Id);
        return (problem, saved is not null && Jobs.Nowhere(saved) ? NoComputers : null);
    }

    // the file has no computers in it, so the ones it runs on here stay
    private static void KeepComputers(TemplateImportRun run, string key, IRunsOn next, IRunsOn? here)
    {
        if (here is not null && Jobs.Nowhere(next) && run.Asked("computers", key).Any())
        {
            next.Groups = here.Groups;
            next.Clients = here.Clients;
            next.If = here.If;
            next.IfText = here.IfText;
        }
        else if (next.Clients is not null)
        {
            next.Clients = here?.Clients ?? [];
        }
    }

    private string? SavePersonJob(TemplateImportRun run, string key, PersonJob job)
    {
        foreach (var question in run.File.Asks)
        {
            foreach (var place in question.For.Where(place => place.Of == key && place is { Step: not null, Value: not null }))
            {
                FillIn(run, job.Steps[place.Step!.Value], question.Key, place);
            }
        }

        foreach (var place in run.Asked("choices", key))
        {
            var had = answers.Choices(job.Id, place.Name);
            var field = job.Fields.First(field => field.Label == place.Name);
            field.Choices.AddRange(had.Count > 0 ? had : run.Answer("choices"));
        }

        var form = new PersonJobForm(people.Job(job.Id)?.Id, job.Name, job.About, job.Fields, job.Steps, job.Goon);
        return people.SaveJob(form, run.By, job.Id).Problem;
    }

    // the fields that were left in the file, then what it had here or the answer
    private void FillIn(TemplateImportRun run, PersonStep step, string question, TemplatePlace place)
    {
        var value = place.Value!;
        var had = answers.ForStep(run.Compared, place);
        List<string> lines = [.. PersonSteps.Lines(step.Values.GetValueOrDefault(value)), .. had.Count > 0 ? had : run.Answer(question)];
        if (lines.Count > 0)
        {
            step.Values[value] = TemplateQuestions.TakesMany(value) ? string.Join('\n', lines) : lines[0];
        }
    }

    private string? SavePersonWorkflow(TemplateImportRun run, PersonFlow flow)
    {
        var form = new PersonFlowForm(people.Flow(flow.Id)?.Id, flow.Name, flow.About, false, flow.When, flow.Jobs);
        return people.SaveFlow(form, run.By, flow.Id).Problem;
    }
}
