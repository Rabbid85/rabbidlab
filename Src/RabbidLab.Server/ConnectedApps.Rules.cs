namespace RabbidLab.Server;

public sealed record AccessRuleForm(string? Id, string? Ad, string? AdName, List<AccessTarget>? To, string? Mode);

public sealed partial class ConnectedApps
{
    private const string RuleGone = "This access rule no longer exists.";

    /// <summary>what a rule would change, before it's saved</summary>
    public async Task<List<PlanItem>> Preview(AccessRuleForm form, CancellationToken stop)
    {
        var saved = Read();
        var rule = ToRule(saved, form, "preview");
        PutRule(saved, form, rule);
        var plan = Look(saved, await People(stop)).Plan;
        return plan.FindAll(item => item.Rule == rule.Id);
    }

    /// <summary>an AD group has one rule, so a second one for the same group replaces the first</summary>
    public AccessRule SaveRule(AccessRuleForm form, string by) => Change(saved =>
    {
        var rule = ToRule(saved, form, by);
        PutRule(saved, form, rule);
        foreach (var app in saved.Apps)
        {
            var names = rule.To
                .Where(target => target.App == app.Id)
                .Select(target => app.Groups.Find(group => group.Id == target.Group)!.Name)
                .ToList();
            if (names.Count > 0)
            {
                Note(app, by, $"Access rule: members of {rule.AdName} get {string.Join(", ", names)}");
            }
        }

        return JsonStyle.Copy(rule);
    });

    /// <summary>gives back what was deleted, null when it was gone already</summary>
    public AccessRule? DeleteRule(string id) => Change(saved =>
    {
        var rule = saved.Rules.Find(other => other.Id == id);
        saved.Rules.RemoveAll(other => other.Id == id);
        return rule;
    });

    /// <summary>something given by hand may stay, so it stops showing as a difference</summary>
    public void Keep(string ruleId, string app, string group, string account) => Change(saved =>
    {
        var rule = saved.Rules.Find(other => other.Id == ruleId) ?? throw new AppProblem(RuleGone);
        var key = AccessPlan.KeepKey(app, group, account);
        if (!rule.Keep.Contains(key))
        {
            rule.Keep.Add(key);
        }

        return rule;
    });

    private AccessRule ToRule(ConnectedAppsFile saved, AccessRuleForm form, string by)
    {
        var ad = PlainText.Trimmed(form.Ad) ?? throw new AppProblem("Select the Active Directory group.");
        var targets = (form.To ?? [])
            .Where(target => saved.Apps.Exists(app => app.Id == target.App && app.Groups.Exists(group => group.Id == target.Group)))
            .DistinctBy(target => (target.App, target.Group))
            .ToList();
        if (targets.Count == 0)
        {
            throw new AppProblem("Select at least one group or role to give.");
        }

        return new AccessRule
        {
            Id = string.IsNullOrEmpty(form.Id) ? Ids.New() : form.Id,
            Ad = ad,
            AdName = PlainText.Trimmed(form.AdName) ?? Ldap.Name(ad),
            To = targets,
            Mode = form.Mode == AccessRule.AfterApproval ? AccessRule.AfterApproval : AccessRule.Automatic,
            By = by,
            Made = Now,
        };
    }

    // in place of the one it edits, and what may stay there still may
    private static void PutRule(ConnectedAppsFile saved, AccessRuleForm form, AccessRule rule)
    {
        var replaced = saved.Rules.FindAll(other => other.Id == form.Id || string.Equals(other.Ad, rule.Ad, StringComparison.OrdinalIgnoreCase));
        if (replaced.Count == 0)
        {
            saved.Rules.Add(rule);
            return;
        }

        var old = replaced.Find(other => other.Id == form.Id) ?? replaced[0];
        rule.Id = old.Id;
        rule.Keep = [.. replaced.SelectMany(other => other.Keep).Distinct()];
        saved.Rules[saved.Rules.IndexOf(old)] = rule;
        saved.Rules.RemoveAll(other => other != rule && replaced.Contains(other));
    }
}
