namespace RabbidLab.Server;

public sealed partial class TemplateSaver
{
    private string? SaveGroup(TemplateImportRun run, DeviceGroup group)
    {
        var (saved, problem) = groups.Save(groups.Find(group.Id)?.Id, group.Name, group.Parent, run.By, group.Id);
        if (saved is null)
        {
            return problem;
        }

        return run.File.GroupPolicies.TryGetValue(group.Id, out var policy) ? policies.Use(saved.Id, policy) : null;
    }

    private string? SavePolicy(TemplateImportRun run, DevicePolicy policy)
    {
        var isKnown = DevicePolicies.WatchModes.Contains(policy.Watch)
            && DevicePolicies.OfflineTimes.Contains(policy.Offline)
            && HelpRequests.PictureModes.Contains(policy.Pictures)
            && policy.Unlock is >= 0 and <= DevicePolicies.MostUnlock;
        if (!isKnown)
        {
            return "It has a setting this version does not have.";
        }

        var isNew = policies.Find(policy.Id) is null;
        if (isNew && policies.Create(policy.Name, policies.All()[0].Id, run.By, policy.Id).Problem is { } problem)
        {
            return problem;
        }

        var (_, wrong) = policies.Change(policy.Id, saved =>
        {
            // workflows only this company has stay as they are
            var ours = isNew ? [] : saved.NoWorkflows.FindAll(id => !run.File.Workflows.Exists(flow => flow.Id == id));
            saved.NoWorkflows = [.. ours, .. policy.NoWorkflows];
            saved.Name = policy.Name;
            saved.Watch = policy.Watch;
            saved.Offline = policy.Offline;
            saved.Help = policy.Help;
            saved.Pictures = policy.Pictures;
            saved.Unlock = policy.Unlock;
            return null;
        }, run.By);

        // groups that were made come later, they set their own
        var groupsHere = run.File.GroupPolicies.Where(use => use.Value == policy.Id && TemplateItems.IsBuiltInGroup(use.Key));
        foreach (var (group, _) in groupsHere)
        {
            wrong ??= policies.Use(group, policy.Id);
        }

        clients.UnlockAfterDays = policies.LongestLock();
        return wrong;
    }

    private string? SaveRole(TemplateImportRun run, string key, Role role)
    {
        var here = roles.Find(role.Id);
        List<string> places = [.. here?.Scope ?? []];
        if (places.Count == 0 && run.Asked("scope", key).Any())
        {
            places = [.. run.Answer("scope")];
            if (places.Count == 0)
            {
                return "It needs the OUs it works in. Without them it would work in every OU.";
            }
        }

        if (AddCategories(role.ScriptCategories.Keys) is { } wrong)
        {
            return wrong;
        }

        if (here is null && roles.Create(FormOf(role), run.Who, role.Id).Problem is { } problem)
        {
            return problem;
        }

        var refused = ChangeRole(run, role, here, places);
        if (refused is not null && here is null)
        {
            roles.Delete(role.Id, run.Who);
        }

        return refused;
    }

    // what was set for groups, policies and scripts that only this company has stays
    private string? ChangeRole(TemplateImportRun run, Role role, Role? here, List<string> places)
    {
        var allGroups = groups.All();
        var allPolicies = policies.All();
        var allScripts = scripts.All();
        var file = run.File;
        var levels = Merged(
            here?.Levels,
            role.Levels,
            id => TemplateItems.IsBuiltInGroup(id) || file.Groups.Exists(group => group.Id == id),
            id => allGroups.Any(group => group.Id == id));
        var policyLevels = Merged(
            here?.Policies,
            role.Policies,
            id => file.Policies.Exists(policy => policy.Id == id),
            id => allPolicies.Any(policy => policy.Id == id));
        var scriptLevels = Merged(
            here?.ScriptOwn,
            role.ScriptOwn,
            id => BuiltInScripts.Is(id) || file.Scripts.Exists(script => script.Id == id),
            id => allScripts.Any(script => script.Id == id));
        var form = FormOf(role) with
        {
            Permissions = role.Permissions,
            Scope = places,
            Levels = levels,
            NewGroups = role.NewGroups,
            Policies = policyLevels,
            NewPolicies = role.NewPolicies,
            ScriptCategories = role.ScriptCategories,
            ScriptDefault = role.ScriptDefault,
            ScriptOwn = scriptLevels,
        };
        return roles.Change(role.Id, form, new LevelTargets(allGroups, allPolicies, scripts.Categories(), allScripts), run.Who);
    }

    private static RoleForm FormOf(Role role) => new()
    {
        Name = role.Name,
        About = role.About,
        Color = role.Color,
        Tier = role.Tier,
    };

    private static Dictionary<string, int> Merged(
        Dictionary<string, int>? here,
        Dictionary<string, int> next,
        Func<string, bool> isInFile,
        Func<string, bool> exists)
    {
        var levels = (here ?? []).Where(level => !isInFile(level.Key) && exists(level.Key)).ToDictionary();
        foreach (var (id, level) in next.Where(level => exists(level.Key)))
        {
            levels[id] = level;
        }

        return levels;
    }
}
