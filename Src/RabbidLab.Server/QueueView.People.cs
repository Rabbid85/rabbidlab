using System.Globalization;

namespace RabbidLab.Server;

public sealed partial class QueueView
{
    private List<PersonPlan> Plans()
    {
        var reach = Get<Roles>().Reach(Who.Of(context.User), Permissions.AdView);
        return [.. Get<PersonPlans>().All().Where(plan => PeopleApi.Covers(reach, plan.Dn))];
    }

    // one line for each job of a person
    private IEnumerable<QueueRow> PersonRows() =>
        Plans().SelectMany(plan =>
        {
            var next = PeopleApi.MayChange(context, plan) ? plan.Next() : null;
            return plan.Stages.Select(stage => PersonRow(plan, stage, next?.N == stage.N));
        });

    private static string IdOf(PersonPlan plan, PlanStage stage) => $"{FromPerson}:{plan.Id}~{NumberOf(stage)}";

    private static string NumberOf(PlanStage stage) => stage.N.ToString(CultureInfo.InvariantCulture);

    // the jobs of a person go in order, so only the next one gets buttons
    private static QueueRow PersonRow(PersonPlan plan, PlanStage stage, bool isNext)
    {
        var row = new QueueRow
        {
            Id = IdOf(plan, stage),
            State = Scheduled,
            Name = stage.Name,
            Kind = KindOf(plan, stage),
            On = plan.Name,
            By = stage.RanBy ?? plan.By.Name,
            At = stage.Ran ?? stage.At,
            Person = true,
            User = plan.User,
            Job = stage.Job,
            Workflow = plan.Flow.Length > 0 ? plan.Flow : null,
        };

        switch (stage.State)
        {
            case PersonPlans.Scheduled:
                return row with { Detail = DayWords(plan, stage), Can = isNext ? ["now", "cancel"] : [] };
            case PersonPlans.Running:
                return row with { State = Running };
            case PersonPlans.Cancelled:
                return row with { State = Stopped, Detail = "cancelled" };
            case PersonPlans.Failed when stage.Resolved is not null:
                return row with { State = Done, Detail = $"marked as resolved by {stage.Resolved}" };
            case PersonPlans.Failed:
                return FailedPersonRow(row, plan, stage, isNext);
            default:
                return row with { State = Done };
        }
    }

    private static QueueRow FailedPersonRow(QueueRow row, PersonPlan plan, PlanStage stage, bool isNext)
    {
        var failedStep = stage.Problem is null ? stage.Wrong : null;
        var why = stage.Problem ?? failedStep?.Detail;
        var moreToCome = plan.Stages.Exists(later => later.N > stage.N && later.State == PersonPlans.Scheduled);
        return row with
        {
            State = Failed,
            Detail = failedStep is null ? "" : $"at {PersonSteps.Of(failedStep.Kind).Label}",
            Errors = string.IsNullOrEmpty(why) ? [] : [new QueueError(null, why)],
            Can = isNext ? Only("retry", "resolve", moreToCome ? "cancel" : null) : [],
        };
    }

    private static string KindOf(PersonPlan plan, PlanStage stage)
    {
        if (PersonSteps.Makes(stage.Steps))
        {
            return "create";
        }

        if (stage.Steps.Exists(step => step is { Kind: "delete", Off: false }))
        {
            return "delete";
        }

        return plan.Leaving ? "offboard" : "person";
    }

    private static string DayWords(PersonPlan plan, PlanStage stage)
    {
        if (stage.Days == 0)
        {
            return plan.Leaving ? "on the last day" : "once, on this date";
        }

        var days = Reports.Count(stage.Days, "day", "days");
        return plan.When switch
        {
            PersonJobs.Last => $"{days} after the last day",
            PersonJobs.First => $"{days} after the start date",
            _ => $"{days} later",
        };
    }
}
