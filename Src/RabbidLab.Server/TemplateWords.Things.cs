namespace RabbidLab.Server;

public static partial class TemplateWords
{
    private static IEnumerable<string?> OfJob(TemplateContents contents, Job job) =>
    [
        job.About,
        .. job.Steps.Select(step => StepTitle(contents, step)),
        Schedule(job),
        Jobs.UsesComputers(job) ? Computers(contents, job) : null,
        AfterFailure(job.Fails == Jobs.GoOn),
        $"Computers that are offline: {(job.Offline == Jobs.Skip ? "skip them" : "run when they are back online")}",
        $"If the last run is still going: {(job.Busy == Jobs.Queue ? "run after it" : "skip this one")}",
        $"Retries: {job.Retry}",
        $"Alert when it fails: {YesOrNo(job.Alert)}",
    ];

    private static IEnumerable<string?> OfWorkflow(TemplateContents contents, Workflow flow) =>
    [
        flow.About,
        Start(flow.When, flow.Below),
        .. flow.Steps.Select(step => $"Runs {contents.Jobs.Find(job => job.Id == step.Job)?.Name ?? "(deleted job)"}"),
        Computers(contents, flow),
    ];

    private static IEnumerable<string?> OfPersonJob(PersonJob job) =>
    [
        job.About,
        .. job.Fields.Select(field => $"Asks for {field.Label}{(field.Required ? "" : ", optional")}"),
        .. job.Steps.Select(step => PersonSteps.Sentence(step)),
        AfterFailure(job.Goon),
    ];

    private static IEnumerable<string?> OfPersonFlow(TemplateContents contents, PersonFlow flow) =>
    [
        flow.About,
        Start(flow.When, 0),
        .. flow.Jobs.Select(planned =>
        {
            var name = contents.PersonJobs.Find(job => job.Id == planned.Job)?.Name ?? "(deleted job)";
            return $"Runs {name}{Later(planned.Days)}";
        }),
    ];

    private static IEnumerable<string?> OfScript(DeviceScript script) =>
    [
        script.About,
        Language(script),
        $"Stopped after {script.Minutes} minutes",
        $"In {string.Join(", ", script.Categories)}",
        script.Own ? "Has access levels of its own" : null,
    ];

    private static IEnumerable<string?> OfPackage(TemplateContents contents, DeviceApp app)
    {
        var installers = contents.Installers.Where(installer => installer.Package == app.Id && installer.For != "detect");
        return
        [
            app.About,
            PackageType(app),
            Set("Publisher", app.Publisher),
            Set("Version", app.Version),
            $"Category: {app.Category}",
            .. installers.Select(installer => $"Installs with {installer.Name}"),
            Set("Install switches", app.Switches),
            Set("Command line", app.Command),
            Set("Uninstall command", app.Uninstall),
            Set("Detected by", Detection(app)),
            app.TimeLimit is { } limit ? $"Stopped after {limit} minutes" : null,
            app.Codes is null ? null : $"Success codes: {string.Join(", ", app.Codes)}",
            Set("Restart", app.Restart),
            Set("Shown under Installed apps as", app.Shows),
            .. (app.Steps ?? []).Select(step => $"{(step.When == "before" ? "Before" : "After")} the install: {step.Text}"),
        ];
    }

    private static string? Detection(DeviceApp app)
    {
        if (app.Detect is not { } detect)
        {
            return null;
        }

        return detect.Version is null ? detect.Value : $"{detect.Value}, {detect.Version} or later";
    }

    private static IEnumerable<string?> OfSetup(TemplateContents contents, Setup setup)
    {
        yield return setup.About;
        foreach (var block in TemplateItems.BlocksOf(contents, setup))
        {
            foreach (var step in block.Steps)
            {
                yield return $"{block.Name}: {StepTitle(contents, step)}";
            }
        }
    }

    private static IEnumerable<string?> OfPolicy(TemplateContents contents, DevicePolicy policy)
    {
        var groups = contents.GroupPolicies.Where(use => use.Value == policy.Id && TemplateItems.IsBuiltInGroup(use.Key));
        return
        [
            $"Watched programs: {DevicePolicies.WatchWords(policy.Watch)}",
            $"Alert when a computer stops checking in: {DevicePolicies.OfflineWords(policy.Offline)}",
            $"Shows Ask IT for help: {YesOrNo(policy.Help)}",
            $"Pictures with a help request: {DevicePolicies.PictureWords(policy.Pictures)}",
            $"Uninstall lock: {DevicePolicies.UnlockWords(policy.Unlock)}",
            .. policy.NoWorkflows.Select(id => $"Does not run {contents.Workflows.Find(flow => flow.Id == id)?.Name}"),
            .. groups.Select(use => $"Used by {GroupName(contents, use.Key)}").Order(),
        ];
    }

    private static string OfGroup(TemplateContents contents, DeviceGroup group)
    {
        var used = contents.GroupPolicies.GetValueOrDefault(group.Id);
        return contents.Policies.Find(policy => policy.Id == used) is { } its
            ? $"Uses the device policy {its.Name}"
            : "Has no device policy of its own";
    }

    private static IEnumerable<string?> OfRole(TemplateContents contents, Role role)
    {
        var allowed = Permissions.Shown().SelectMany(part => part.Actions
            .Where(action => role.Permissions.Contains(action.Key))
            .Select(action => $"{part.Name}: {action.Name}"));
        var groups = role.Levels.Select(level => $"{GroupName(contents, level.Key)}: {Level(DeviceGroups.LevelNames, level.Value)}");
        var policies = role.Policies.Select(level =>
        {
            var name = contents.Policies.Find(policy => policy.Id == level.Key)?.Name;
            return $"{name}: {Level(DevicePolicies.LevelNames, level.Value)}";
        });
        var scripts = role.ScriptCategories.Select(level => $"Scripts in {level.Key}: {Level(ScriptAccess.LevelNames, level.Value)}");
        return
        [
            role.About,
            $"Tier {role.Tier}",
            .. allowed,
            .. groups.Order(),
            $"New groups: {Level(DeviceGroups.LevelNames, role.NewGroups)}",
            .. policies.Order(),
            $"New device policies: {Level(DevicePolicies.LevelNames, role.NewPolicies)}",
            .. scripts.Order(),
            $"Other scripts: {Level(ScriptAccess.LevelNames, role.ScriptDefault)}",
        ];
    }
}
