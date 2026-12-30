namespace RabbidLab.Server;

/// <summary>where to look up the names in a step's title</summary>
public sealed record StepNames(
    Func<string?, DeviceScript?> Script,
    Func<string?, string?> App,
    Func<string?, SoftwareGroup?> SoftwareGroup,
    Func<string?, string?> Setup);

public sealed partial class Jobs
{
    private readonly StepNames names = new(
        scripts.Find,
        id => apps.Find(id)?.Name,
        softwareGroups.Find,
        id => setups.Find(id)?.Name);

    public static bool RunsOnComputers(string kind) => kind is not (Scan or Wake);

    /// <summary>false for a job that only scans the network</summary>
    public static bool UsesComputers(Job job) => UsesComputers(job.Steps);

    public static bool UsesComputers(List<JobPart> steps) => steps.Exists(step => step.Kind != Scan);

    public static bool Reimages(IEnumerable<JobPart> steps) => steps.Any(step => step.Kind == Reimage);

    /// <summary>the step with only what its kind uses</summary>
    public JobPart Kept(JobPart step)
    {
        if (step.Kind == Scan)
        {
            return new JobPart { Kind = Scan, Scan = ScanSteps.Kept(step.Scan!) };
        }

        var pick = KeptPick(step);
        return new JobPart
        {
            Kind = step.Kind,
            Pick = pick,
            Set = step.Kind switch
            {
                RunScript => ScriptOptions.Kept(scripts.Find(pick), step.Set),
                Reimage => ReimageStep.Kept(step.Set),
                _ => null,
            },
        };
    }

    private static string? KeptPick(JobPart step)
    {
        var pick = step.Pick?.Trim();
        switch (step.Kind)
        {
            case Restart:
                return pick == Always ? Always : IfPending;
            case BitLocker:
                return KeyInAd;
            case PowerPlan:
                return Plans.Contains(pick) ? pick : Plans[0];
            case RemoveApps:
                return AppSets.Contains(pick) ? pick : AppSets[0];
            case Updates or Shutdown or GpUpdate or Wake:
                return null;
            default:
                return string.IsNullOrEmpty(pick) ? null : pick;
        }
    }

    public string Title(JobPart step) => Title(step, names);

    /// <summary>the step in words</summary>
    public static string Title(JobPart step, StepNames names)
    {
        switch (step.Kind)
        {
            case RunScript:
                return names.Script(step.Pick) is { } script ? ScriptOptions.Title(script, step.Set) : "(deleted script)";
            case Install:
                return $"Install {names.App(step.Pick) ?? "(deleted app)"}";
            case InstallGroup:
                return names.SoftwareGroup(step.Pick) is { } group
                    ? $"Install {group.Name} ({(group.Apps.Count == 1 ? "1 package" : $"{group.Apps.Count} packages")})"
                    : "Install (deleted software group)";
            case Message:
                return "Send a message";
            case Restart:
                return step.Pick == Always ? "Restart" : "Restart if a restart is pending";
            case Updates:
                return "Install Windows updates";
            case Shutdown:
                return "Shut down";
            case GpUpdate:
                return "Refresh Group Policy";
            case Scan:
                return $"Scan {ScanSteps.Label(step.Scan?.Targets ?? [])}";
            case BitLocker:
                return "Turn on BitLocker";
            case PowerPlan:
                return step.Pick == "high"
                    ? "Set the power plan to High performance"
                    : "Set the power plan to Balanced, never sleep on power";
            case RemoveApps:
                return step.Pick == "all"
                    ? "Remove built-in apps, all but the Store and system apps"
                    : "Remove built-in games and consumer apps";
            case Reimage:
                return $"Reimage with {names.Setup(step.Pick) ?? "(deleted setup)"}";
            case Wake:
                return "Wake computers up";
            default:
                return "(deleted step)";
        }
    }
}
