namespace RabbidLab.Server;

/// <summary>a plan the way the pages show it</summary>
public sealed class PersonPlanView(PlanTimes times)
{
    /// <summary>everything that can be in braces for this person</summary>
    public Dictionary<string, string> Values(PersonPlan plan)
    {
        var day = times.DayAndYear(plan.Day);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Start date"] = day,
            ["Last day"] = day,
            ["Started by"] = plan.By.Name,
            ["Name"] = plan.Name,
            ["Logon name"] = plan.User ?? "",
        };

        // a field of the job wins over ours with the same name
        foreach (var (field, value) in plan.Values)
        {
            values[field] = value;
        }
        return values;
    }

    /// <summary>Remove access on Nov 29, Close the account failed, Complete</summary>
    public string Status(PersonPlan plan)
    {
        if (plan.Next() is not { } next)
        {
            return plan.Stages.Exists(stage => stage.State == PersonPlans.Cancelled) ? "Cancelled" : "Complete";
        }

        return next.State switch
        {
            PersonPlans.Failed => $"{next.Name} failed",
            PersonPlans.Running => $"{next.Name} running",
            _ => $"{next.Name} on {times.Day(next.At)}",
        };
    }

    /// <summary>for the Offboarding column</summary>
    public object Brief(PersonPlan plan) => new
    {
        username = plan.User,
        status = Status(plan),
        state = StateOf(plan),
        next = plan.Next()?.At,
    };

    public object Full(PersonPlan plan, bool canChange)
    {
        var values = Values(plan);
        return new
        {
            id = plan.Id,
            flow = plan.Flow,
            flowName = plan.FlowName,
            when = plan.When,
            username = plan.User,
            name = plan.Name,
            day = plan.Day,
            dayLocal = times.ForBox(plan.Day),
            values = plan.Values,
            by = plan.By.Name,
            made = plan.Made,
            status = Status(plan),
            state = StateOf(plan),
            canChange,
            stages = plan.Stages.Select(stage => Stage(stage, values)),
        };
    }

    private static string StateOf(PersonPlan plan) => plan.Next()?.State ?? PersonPlans.Done;

    private object Stage(PlanStage stage, Dictionary<string, string> values) => new
    {
        n = stage.N,
        name = stage.Name,
        days = stage.Days,
        at = stage.At,
        shown = times.Long(stage.At),
        state = stage.State,
        ran = stage.Ran,
        ranShown = stage.Ran is { } ran ? times.Long(ran) : null,
        ranBy = stage.RanBy,
        problem = stage.Problem,
        resolved = stage.Resolved,
        created = stage.Created,
        changes = stage.Changes,
        steps = stage.Steps.Select(step => new
        {
            kind = step.Kind,
            label = PersonSteps.Of(step.Kind).Label,
            line = PersonSteps.Sentence(step, values),
            values = step.Values,
            off = step.Off,
            state = step.State,
            detail = step.Detail,
        }),
    };
}
