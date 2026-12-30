namespace RabbidLab.Server;

/// <summary>what the things in a template do, in words, one line for each setting</summary>
public static partial class TemplateWords
{
    private static readonly string[] Days = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    private static readonly Dictionary<string, string> Starts = new()
    {
        [Workflows.Approved] = "When a new computer is approved",
        [Workflows.Online] = "When a computer comes back online",
        [Workflows.NeedsUpdates] = "When a computer is missing updates",
        [Workflows.NeedsRestart] = "When a computer needs a restart",
        [PersonJobs.First] = "When a new user starts",
        [PersonJobs.Last] = "When a user is offboarded",
        [PersonJobs.Hand] = "When someone runs it on a user",
    };

    private static readonly Dictionary<string, string> BuiltInGroups = new()
    {
        [DeviceGroups.Servers] = "Servers",
        [DeviceGroups.Controllers] = "Domain controllers",
        [DeviceGroups.Workstations] = "Workstations",
        [DeviceGroups.Laptops] = "Laptops",
    };

    /// <summary>when a workflow starts. below is the percentage for the one about free space</summary>
    public static string Start(string when, int below) => when == Workflows.LowDisk
        ? $"When free space on C: is below {below}%"
        : Starts.GetValueOrDefault(when, "");

    /// <summary>goes behind the name of a job that waits a few days</summary>
    public static string Later(int days) => days switch
    {
        0 => "",
        1 => " a day later",
        _ => $" {days} days later",
    };

    public static string PackageType(DeviceApp app) => app.Type switch
    {
        DeviceApps.Msi => "MSI",
        DeviceApps.Exe => "EXE",
        DeviceApps.Script => "PowerShell script",
        _ => $"winget package {app.Winget}",
    };

    public static string Language(DeviceScript script) => script.Language == DeviceScripts.Command ? "Command" : "PowerShell";

    /// <summary>when an alert type goes out, and how often again</summary>
    public static IReadOnlyList<string> AlertTimes(AlertType type) =>
    [
        type.After == 0 ? "Right away" : $"After {type.After} minutes",
        type.Again switch
        {
            0 => "Not sent again",
            60 => "Again every hour",
            >= 1440 => "Again every day",
            _ => $"Again every {type.Again / 60} hours",
        },
    ];

    /// <summary>everything a thing is set to</summary>
    public static IReadOnlyList<string> Lines(TemplateContents contents, object item)
    {
        IEnumerable<string?> lines = item switch
        {
            Job job => OfJob(contents, job),
            Workflow flow => OfWorkflow(contents, flow),
            PersonJob job => OfPersonJob(job),
            PersonFlow flow => OfPersonFlow(contents, flow),
            DeviceScript script => OfScript(script),
            DeviceApp app => OfPackage(contents, app),
            SoftwareGroup group => [group.About, .. group.Apps.Select(id => AppName(contents, id) ?? "(deleted app)")],
            Setup setup => OfSetup(contents, setup),
            DevicePolicy policy => OfPolicy(contents, policy),
            DeviceGroup group => [OfGroup(contents, group)],
            Role role => OfRole(contents, role),
            AlertType type => [.. AlertTimes(type), $"Says when it is over: {YesOrNo(type.Back)}"],
            _ => [],
        };
        return [.. lines.OfType<string>().Where(line => !string.IsNullOrWhiteSpace(line))];
    }

    private static string YesOrNo(bool isOn) => isOn ? "Yes" : "No";

    private static string AfterFailure(bool goesOn) => $"If a step fails: {(goesOn ? "run the rest" : "stop there")}";

    // nothing when it isn't set
    private static string? Set(string what, string? text) => string.IsNullOrWhiteSpace(text) ? null : $"{what}: {text}";

    private static string Level(IReadOnlyList<string> names, int level) => level >= 0 && level < names.Count ? names[level] : "Unknown";

    private static string GroupName(TemplateContents contents, string id) =>
        contents.Groups.Find(group => group.Id == id)?.Name ?? BuiltInGroups.GetValueOrDefault(id, "(deleted group)");

    private static string? AppName(TemplateContents contents, string? id) =>
        contents.Packages.Find(app => app.Id == id)?.Name ?? BuiltInApps.Find(id)?.Name;

    private static string StepTitle(TemplateContents contents, JobPart step)
    {
        if (step.Kind == Jobs.Scan)
        {
            // the ranges stay behind, so there's nothing more to say
            return "Scan the network";
        }

        return Jobs.Title(step, new StepNames(
            id => contents.Scripts.Find(script => script.Id == id) ?? BuiltInScripts.Find(id),
            id => AppName(contents, id),
            id => contents.SoftwareGroups.Find(group => group.Id == id),
            id => contents.Setups.Find(setup => setup.Id == id)?.Name));
    }

    private static string Schedule(Job job)
    {
        var ends = job.Ends switch
        {
            JobSchedule.OnDate => $", until {job.Until}",
            JobSchedule.AfterRuns => $", {job.Times} times",
            _ => "",
        };
        return ScheduleStart(job) + ends;
    }

    private static string ScheduleStart(Job job) => job.When switch
    {
        JobSchedule.Now => "Runs once, right away",
        JobSchedule.Once => $"Runs once, on {job.Date} at {job.At}",
        JobSchedule.Every5 => "Runs every 5 minutes",
        JobSchedule.Every15 => "Runs every 15 minutes",
        JobSchedule.Hourly => "Runs every hour",
        JobSchedule.Daily => $"Runs every day at {job.At}",
        JobSchedule.Weekdays => $"Runs Monday to Friday at {job.At}",
        JobSchedule.Weekly => $"Runs every {Days[Math.Clamp(job.Day, 0, 6)]} at {job.At}",
        JobSchedule.Monthly => $"Runs every month on {DayOfMonth(job.MonthDay)} at {job.At}",
        _ => "Runs when someone runs it or a workflow does",
    };

    private static string DayOfMonth(string? day) => day switch
    {
        JobSchedule.LastDay => "the last day",
        JobSchedule.SecondTuesday => "the second Tuesday",
        _ => $"day {day}",
    };

    private static string Computers(TemplateContents contents, IRunsOn target)
    {
        if (RunsOn.Everywhere(target))
        {
            return $"On all computers{RunsOn.Words(target)}";
        }

        return target.Groups is { Count: > 0 } groups
            ? $"On {PlainText.Listed([.. groups.Select(id => GroupName(contents, id))])}{RunsOn.Words(target)}"
            : "On computers added at each company";
    }
}
