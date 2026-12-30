namespace RabbidLab.Server;

public sealed partial class TemplateFiles
{
    /// <summary>these things the way a file has them: nobody's name on them and nothing of this company in them</summary>
    public TemplateContents ContentsOf(IReadOnlySet<string> keys, bool withInstallers)
    {
        var cleaner = new TemplateCleaner(groups, images);
        var contents = new TemplateContents
        {
            Version = Product.Version,
            Made = clock.GetUtcNow().UtcDateTime,
            Jobs = [.. jobs.All().Where(job => IsIn("job", job.Id)).Select(cleaner.Clean)],
            PersonJobs = [.. people.Jobs().Where(job => IsIn("pjob", job.Id)).Select(cleaner.Clean)],
            Workflows = [.. workflows.All().Where(flow => IsIn("flow", flow.Id)).Select(cleaner.Clean)],
            PersonWorkflows = people.Flows().FindAll(flow => IsIn("pflow", flow.Id)),
            Scripts = [.. OwnScripts().Where(script => IsIn("script", script.Id)).Select(Copy)],
            Packages = [.. OwnApps().Where(app => IsIn("app", app.Id)).Select(app => cleaner.Clean(app, withInstallers))],
            SoftwareGroups = [.. softwareGroups.All().Where(group => IsIn("swgroup", group.Id)).Select(Copy)],
            Setups = [.. setups.All().Where(setup => IsIn("setup", setup.Id)).Select(cleaner.Clean)],
            Groups = [.. OwnGroups().Where(group => IsIn("group", group.Id)).Select(Copy)],
            Policies = [.. policies.All().Where(policy => IsIn("policy", policy.Id))],
            Roles = [.. roles.Made().Where(role => IsIn("role", role.Id)).Select(cleaner.Clean)],
            AlertTypes = [.. alerts.Types().Where(type => IsIn("alert", type.Id)).Select(cleaner.Clean)],
        };
        contents.Blocks = [.. setups.Blocks().Where(block => contents.Setups.Exists(setup => setup.Blocks.Contains(block.Id))).Select(Copy)];
        contents.GroupPolicies = policies.Uses()
            .Where(use => HasGroup(use.Key) && IsIn("policy", use.Value))
            .ToDictionary(use => use.Key, use => use.Value);
        RemoveMakers(contents);
        RemoveStrangers();
        contents.Asks = cleaner.Questions();
        contents.Installers = cleaner.Installers;
        return contents;

        bool IsIn(string kind, string id) => keys.Contains($"{kind}:{id}");

        bool HasGroup(string id) => TemplateItems.IsBuiltInGroup(id) || IsIn("group", id);

        // what points at something that isn't in the file
        void RemoveStrangers()
        {
            foreach (var flow in contents.PersonWorkflows)
            {
                flow.Jobs = flow.Jobs.FindAll(planned => IsIn("pjob", planned.Job));
            }

            foreach (var group in contents.SoftwareGroups)
            {
                group.Apps = group.Apps.FindAll(id => apps.Find(id) is not null);
            }

            foreach (var policy in contents.Policies)
            {
                policy.NoWorkflows = policy.NoWorkflows.FindAll(id => IsIn("flow", id));
            }

            foreach (var role in contents.Roles)
            {
                role.Levels = Only(role.Levels, HasGroup);
                role.Policies = Only(role.Policies, id => IsIn("policy", id));
                role.ScriptOwn = Only(role.ScriptOwn, id => BuiltInScripts.Is(id) || IsIn("script", id));
            }
        }
    }

    private static Dictionary<string, int> Only(Dictionary<string, int> levels, Func<string, bool> isIn) =>
        levels.Where(level => isIn(level.Key)).ToDictionary(level => level.Key, level => level.Value);

    private static void RemoveMakers(TemplateContents contents)
    {
        contents.PersonWorkflows.ForEach(flow => flow.By = null);
        contents.Scripts.ForEach(script => script.By = null);
        contents.SoftwareGroups.ForEach(group => group.By = null);
        contents.Blocks.ForEach(block => block.By = null);
        contents.Groups.ForEach(group => group.By = null);
        contents.Policies.ForEach(policy => policy.By = null);
    }
}
