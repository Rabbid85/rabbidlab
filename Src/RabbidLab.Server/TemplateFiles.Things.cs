namespace RabbidLab.Server;

public sealed partial class TemplateFiles
{
    // what comes with every install is at the next company already

    private IEnumerable<DeviceScript> OwnScripts() => scripts.All().Where(script => !script.BuiltIn);

    private IEnumerable<DeviceApp> OwnApps() => apps.All().Where(app => !app.BuiltIn);

    private IEnumerable<DeviceGroup> OwnGroups() => groups.All().Where(group => !TemplateItems.IsBuiltInGroup(group.Id));

    /// <summary>everything made here that a template can hold</summary>
    public IReadOnlyList<TemplateThing> Things()
    {
        var all = Everything();
        var cleaner = new TemplateCleaner(groups, images);
        List<TemplateThing> things = [];
        foreach (var job in all.Jobs)
        {
            cleaner.Clean(job);
            Add($"job:{job.Id}", job.Name, job, job.By, job.Changed, job.Steps.Select(jobs.Title));
        }

        foreach (var job in all.PersonJobs)
        {
            cleaner.Clean(job);
            Add($"pjob:{job.Id}", job.Name, job, job.By, job.Changed, job.Steps.Select(step => PersonSteps.Sentence(step)));
        }

        foreach (var flow in all.Workflows)
        {
            cleaner.Clean(flow);
            Add($"flow:{flow.Id}", flow.Name, flow, flow.By, flow.Changed, LinesOf(flow));
        }

        foreach (var flow in all.PersonWorkflows)
        {
            Add($"pflow:{flow.Id}", flow.Name, flow, flow.By, flow.Changed, LinesOf(flow, all.PersonJobs));
        }

        foreach (var script in all.Scripts)
        {
            Add($"script:{script.Id}", script.Name, script, script.By, script.Changed, [TemplateWords.Language(script), script.About]);
        }

        foreach (var app in all.Packages)
        {
            cleaner.Clean(app, withInstallers: false);
            Add($"app:{app.Id}", app.Name, app, app.By, app.Changed, [TemplateWords.PackageType(app), app.About]);
        }

        foreach (var group in all.SoftwareGroups)
        {
            Add($"swgroup:{group.Id}", group.Name, group, group.By, group.Changed, group.Apps.Select(id => apps.Find(id)?.Name));
        }

        foreach (var setup in all.Setups)
        {
            cleaner.Clean(setup);
            Add($"setup:{setup.Id}", setup.Name, setup, setup.By, setup.Changed, setups.Steps(setup).Select(jobs.Title));
        }

        foreach (var policy in all.Policies)
        {
            Add($"policy:{policy.Id}", policy.Name, policy, policy.By, policy.Changed, LinesOf(policy));
        }

        foreach (var group in all.Groups)
        {
            Add($"group:{group.Id}", group.Name, group, group.By, group.Made, LinesOf(group, all));
        }

        foreach (var role in all.Roles)
        {
            cleaner.Clean(role);
            Add($"role:{role.Id}", role.Name, role, null, null, LinesOf(role));
        }

        foreach (var type in all.AlertTypes)
        {
            cleaner.Clean(type);
            Add($"alert:{type.Id}", type.Name, type, null, null, TemplateWords.AlertTimes(type));
        }

        return things;

        void Add(string key, string name, object item, string? by, DateTime? changed, IEnumerable<string?> lines) => things.Add(new TemplateThing(
            key,
            TemplateItems.ShownKind(key),
            name,
            [.. lines.OfType<string>()],
            TemplateItems.Needs(all, item),
            cleaner.QuestionsFor(key),
            by,
            changed));
    }

    // nothing taken out, only to see what needs what
    private TemplateContents Everything() => new()
    {
        Jobs = [.. jobs.All()],
        PersonJobs = people.Jobs(),
        Workflows = [.. workflows.All()],
        PersonWorkflows = people.Flows(),
        Scripts = [.. OwnScripts()],
        Packages = [.. OwnApps()],
        SoftwareGroups = [.. softwareGroups.All()],
        Blocks = [.. setups.Blocks()],
        Setups = [.. setups.All()],
        Policies = [.. policies.All()],
        Groups = [.. OwnGroups()],
        GroupPolicies = new(policies.Uses()),
        Roles = [.. roles.Made()],
        AlertTypes = alerts.Types(),
    };

    private IEnumerable<string> LinesOf(Workflow flow) =>
        [TemplateWords.Start(flow.When, flow.Below), .. workflows.JobNames(flow.Steps).Select(name => $"Runs {name}")];

    private static IEnumerable<string> LinesOf(PersonFlow flow, List<PersonJob> all)
    {
        yield return TemplateWords.Start(flow.When, 0);
        foreach (var planned in flow.Jobs)
        {
            if (all.Find(job => job.Id == planned.Job) is { } job)
            {
                yield return $"Runs {job.Name}{TemplateWords.Later(planned.Days)}";
            }
        }
    }

    private static IEnumerable<string> LinesOf(DevicePolicy policy) =>
    [
        policy.Offline == 0
            ? "No alert when a computer stops checking in"
            : $"Alert when a computer has not checked in for {policy.Offline} minutes",
        policy.Watch switch
        {
            DevicePolicies.WatchEnd => "Watched programs are blocked",
            DevicePolicies.WatchReport => "Watched programs are reported",
            _ => "Watched programs are not looked for",
        },
        policy.Help ? "Shows Ask IT for help" : "Does not show Ask IT for help",
    ];

    private IEnumerable<string?> LinesOf(DeviceGroup group, TemplateContents all)
    {
        var parent = groups.Find(group.Parent);
        var used = all.GroupPolicies.GetValueOrDefault(group.Id);
        var policy = all.Policies.Find(other => other.Id == used);
        return
        [
            parent is null ? "Not inside another group" : $"Inside {parent.Name}",
            policy is null ? null : $"Uses the device policy {policy.Name}",
        ];
    }

    private static IEnumerable<string?> LinesOf(Role role)
    {
        var parts = Permissions.Parts.Where(part => part.Actions.Any(action => role.Permissions.Contains(action.Key)));
        return [PlainText.Trimmed(role.About), .. parts.Select(part => part.Name)];
    }
}
