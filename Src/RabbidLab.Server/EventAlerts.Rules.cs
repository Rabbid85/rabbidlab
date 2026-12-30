namespace RabbidLab.Server;

public sealed partial class EventAlerts
{
    private const int MostRules = 300;
    private const int MostConditions = 12;

    public List<EventRule> Rules()
    {
        lock (rules.Gate)
        {
            var file = rules.Read();
            Settle(file);
            return [.. file.Rules];
        }
    }

    public EventRule? Rule(string id) => Rules().FirstOrDefault(rule => rule.Id == id);

    /// <summary>no id adds one. Channels and workflows are the ids that exist right now</summary>
    public (EventRule? Rule, string? Problem) Save(
        string? id,
        EventRuleForm form,
        string by,
        IReadOnlyCollection<string> channels,
        IReadOnlyCollection<string> workflows)
    {
        EventRule? rule;
        lock (rules.Gate)
        {
            var file = rules.Read();
            Settle(file);

            var isNew = id is null;
            rule = isNew
                ? new EventRule { Id = Ids.New(), By = by, Made = Now }
                : file.Rules.FirstOrDefault(one => one.Id == id);
            if (rule is null)
            {
                return (null, "Alert not found. It may have been deleted.");
            }
            if (isNew && file.Rules.Count >= MostRules)
            {
                return (null, $"{Product.Title} supports up to {MostRules} alerts.");
            }

            var about = AlertEvents.Get(form.Event ?? rule.Event);
            if (about is null)
            {
                return (null, "Select what happens.");
            }
            if (Problem(form, about, workflows) is { } problem)
            {
                return (null, problem);
            }

            if (isNew)
            {
                rule.Severity = about.Severity;
                rule.From = form.From is "list" or "user" ? form.From : "new";
                if (about.User is not null && !string.IsNullOrEmpty(form.About))
                {
                    rule.About = form.About.Trim();
                    rule.AboutName = form.AboutName?.Trim();
                }
                file.Rules.Add(rule);
            }
            Apply(rule, form, about);
            if (form.To is not null)
            {
                rule.To = [.. form.To.Where(channels.Contains).Distinct()];
            }
            rules.Save(file);
        }

        ForgetCounts(rule.Id);
        Changed?.Invoke();
        return (rule, null);
    }

    public bool Delete(string id)
    {
        lock (rules.Gate)
        {
            var file = rules.Read();
            if (file.Rules.RemoveAll(rule => rule.Id == id) == 0)
            {
                return false;
            }
            rules.Save(file);
        }

        ForgetCounts(id);
        Changed?.Invoke();
        return true;
    }

    /// <summary>that notification got deleted, stop sending to it</summary>
    public void Forget(string channel)
    {
        lock (rules.Gate)
        {
            var file = rules.Read();
            if (file.Rules.Count(rule => rule.To.Remove(channel)) == 0)
            {
                return;
            }
            rules.Save(file);
        }
        Changed?.Invoke();
    }

    /// <summary>the alerts a watched program sets off. An empty name gives the ones for any program</summary>
    public List<EventRule> ProgramRules(string name)
    {
        var fact = new AlertFact(Watching.Event, "", "", Program: name);
        var matching = Rules()
            .Where(rule => rule.On && rule.Event == Watching.Event)
            .Where(rule => rule.Conditions.All(condition => condition.Field != "program" || RuleMatch.Test(condition, fact)));
        return NamedFirst([.. matching]);
    }

    public List<string> ProgramChannels(string name) => [.. ProgramRules(name).SelectMany(ChannelsFor).Distinct()];

    private List<EventRule> Waiting(AlertFact fact)
    {
        var matching = Rules().Where(rule => RuleMatch.Matches(rule, fact)).ToList();
        return fact.Event == Watching.Event ? NamedFirst(matching) : matching;
    }

    // an alert that names the program replaces the one for any program
    private static List<EventRule> NamedFirst(List<EventRule> matching)
    {
        var named = matching.Where(NamesProgram).ToList();
        return named.Count > 0 ? named : matching;
    }

    private static bool NamesProgram(EventRule rule) =>
        rule.Conditions.Any(condition => condition.Field == "program" && condition.Op is "is" or "oneof");

    private static void Apply(EventRule rule, EventRuleForm form, AlertEvent about)
    {
        // another event starts over with that event's own numbers
        if (rule.Event != about.Id)
        {
            rule.Event = about.Id;
            rule.Times = about.Times;
            rule.Minutes = about.Minutes;
            rule.Per = about.Per;
            rule.Distinct = about.Distinct;
            rule.Conditions = [];
        }

        rule.Name = form.Name?.Trim() ?? rule.Name;
        rule.Times = form.Times ?? rule.Times;
        rule.Minutes = form.Minutes ?? rule.Minutes;
        rule.Per = form.Per ?? rule.Per;
        rule.Distinct = form.Distinct ?? rule.Distinct;
        rule.After = form.After ?? rule.After;
        rule.Percent = form.Percent ?? rule.Percent;
        rule.Severity = form.Severity ?? rule.Severity;
        rule.Quiet = form.Quiet ?? rule.Quiet;
        rule.On = form.On ?? rule.On;
        rule.Computers = about.Fixed.Contains("computers") ? form.Computers ?? rule.Computers : "";

        if (form.Workflow is not null)
        {
            rule.Workflow = form.Workflow.Length == 0 ? null : form.Workflow;
        }
        if (form.Conditions is not null)
        {
            rule.Conditions = [.. form.Conditions.OfType<RuleCondition>().Select(condition => new RuleCondition
            {
                Field = condition.Field,
                Op = condition.Op,
                Value = condition.Value.Trim(),
            })];
        }
    }

    private static string? Problem(EventRuleForm form, AlertEvent about, IReadOnlyCollection<string> workflows)
    {
        if (about.NotYet is not null)
        {
            return $"{about.Name} can't be alerted on yet. {about.NotYet}";
        }
        if (form.Times is < 1 or > 1000 || form.Minutes is < 1 or > 1440)
        {
            return "Enter how many times, from 1 to 1,000, within 1 to 1,440 minutes.";
        }

        var isListed = IsOneOf(AlertEvents.Afters, form.After)
            && IsOneOf(AlertEvents.Percents, form.Percent)
            && (form.Computers is null || AlertEvents.Computers.Contains(form.Computers))
            && (form.Severity is null || AlertEvents.Severities.Contains(form.Severity))
            && (form.Per is null || AlertEvents.Pers.Contains(form.Per))
            && (form.Distinct is null || AlertEvents.Distincts.Contains(form.Distinct));
        if (!isListed)
        {
            return "Select one of the listed choices.";
        }

        if (form.Name?.Length > 60 || form.About?.Length > 64 || form.AboutName?.Length > 128)
        {
            return "Names can be up to 60 characters.";
        }
        if (ConditionProblem([.. (form.Conditions ?? []).OfType<RuleCondition>()], about) is { } problem)
        {
            return problem;
        }
        return string.IsNullOrEmpty(form.Workflow) || workflows.Contains(form.Workflow)
            ? null
            : "That workflow can't run here. Select one that runs on a user and is enabled.";
    }

    private static bool IsOneOf(int[] choices, int? value) => value is null || choices.Contains(value.Value);

    private static string? ConditionProblem(List<RuleCondition> conditions, AlertEvent about)
    {
        if (conditions.Count > MostConditions)
        {
            return $"An alert can have up to {MostConditions} conditions.";
        }

        foreach (var condition in conditions)
        {
            if (!about.Fields.Contains(condition.Field))
            {
                return $"{about.Name} has no {condition.Field} to test.";
            }
            if (!AlertEvents.Ops.Contains(condition.Op) || condition.Value is null || condition.Value.Length > 300)
            {
                return "Select how to compare, and enter up to 300 characters.";
            }
            if (string.IsNullOrWhiteSpace(condition.Value))
            {
                return "Enter a value for each condition, or remove it.";
            }
            if (condition.Op == "between" && RuleMatch.Hours(condition.Value) is null)
            {
                return "Enter hours as a range, such as 9-17.";
            }
        }
        return null;
    }

    private void ForgetCounts(string id)
    {
        var start = $"{id}|";
        lock (countGate)
        {
            foreach (var key in counts.Keys.Where(key => key.StartsWith(start, StringComparison.Ordinal)).ToList())
            {
                counts.Remove(key);
            }
        }
    }

    // each of these runs once: a new server gets its first alerts, an old file catches up
    private void Settle(EventRulesFile file)
    {
        if (file is { Channelled: true, Seeded: true, ServiceAccount: true, Programs: true })
        {
            return;
        }

        if (!file.Channelled)
        {
            MoveTypesToChannels(file);
        }

        var to = alerts.StartType().To;
        if (!file.Seeded)
        {
            file.Rules.InsertRange(0, AlertPresets.All(to, Now));
        }
        else
        {
            if (!file.ServiceAccount && !file.Rules.Any(rule => rule.Event == "rl.svc"))
            {
                file.Rules.Add(AlertPresets.Get(AlertPresets.ServiceAccount, to, Now));
            }
            if (!file.Programs && !file.Rules.Any(rule => rule.Event == Watching.Event))
            {
                file.Rules.Add(AlertPresets.Get(AlertPresets.Program, to, Now));
            }
        }

        file.Channelled = true;
        file.Seeded = true;
        file.ServiceAccount = true;
        file.Programs = true;
        rules.Save(file);
    }

    // before 1.1.480 an alert went through alert types
    private void MoveTypesToChannels(EventRulesFile file)
    {
        var types = alerts.Types();
        foreach (var rule in file.Rules.Where(rule => rule.Types is not null))
        {
            rule.To = [.. types.Where(type => rule.Types!.Contains(type.Id)).SelectMany(type => type.To).Distinct()];
            rule.Types = null;
        }
    }
}
