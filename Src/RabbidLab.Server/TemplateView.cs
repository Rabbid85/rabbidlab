using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>What a template's contents hold, thing by thing (kind:id): what each one needs, what it does in words, and how two versions of it differ.</summary>
public static partial class TemplateView
{
    /// <summary>Every kind, in the order they are imported: what others need comes first.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["alert", "script", "app", "swgroup", "policy", "group", "setup", "job", "flow", "pjob", "pflow", "role"];

    // Ids Rabbid Lab makes. The policies, jobs and workflows every install starts with have words for theirs.
    [GeneratedRegex("^[0-9a-f]{6,32}$")]
    private static partial Regex Made();

    public static bool IdFits(string kind, string id) => Made().IsMatch(id) || kind switch
    {
        "policy" => id is DeviceGroups.Servers or DeviceGroups.Workstations,
        "pjob" => id is "close-account" or "remove-access" or "delete-account" or "create-user",
        "pflow" => id is "onboard" or "offboard",
        _ => false,
    };

    public static string KindOf(string key) => key[..Math.Max(0, key.IndexOf(':'))];

    public static string IdOf(string key) => key[(key.IndexOf(':') + 1)..];

    private static bool Four(string group) => DeviceGroups.Rule(group) is not null;

    /// <summary>Everything in the contents, in the order it is imported.</summary>
    public static IEnumerable<(string Key, string Name, object Item)> Items(TemplateContents c) =>
    [
        .. c.AlertTypes.Select(x => ($"alert:{x.Id}", x.Name, (object) x)), .. c.Scripts.Select(x => ($"script:{x.Id}", x.Name, (object) x)),
        .. c.Packages.Select(x => ($"app:{x.Id}", x.Name, (object) x)), .. c.SoftwareGroups.Select(x => ($"swgroup:{x.Id}", x.Name, (object) x)),
        .. c.Policies.Select(x => ($"policy:{x.Id}", x.Name, (object) x)), .. c.Groups.OrderBy(g => g.Parent is not null).Select(x => ($"group:{x.Id}", x.Name, (object) x)),
        .. c.Setups.Select(x => ($"setup:{x.Id}", x.Name, (object) x)), .. c.Jobs.Select(x => ($"job:{x.Id}", x.Name, (object) x)),
        .. c.Workflows.Select(x => ($"flow:{x.Id}", x.Name, (object) x)), .. c.PersonJobs.Select(x => ($"pjob:{x.Id}", x.Name, (object) x)),
        .. c.PersonWorkflows.Select(x => ($"pflow:{x.Id}", x.Name, (object) x)), .. c.Roles.Select(x => ($"role:{x.Id}", x.Name, (object) x)),
    ];

    private static IEnumerable<JobPart> StepsOf(TemplateContents c, Setup s) => s.Blocks.Select(id => c.Blocks.FirstOrDefault(b => b.Id == id)).OfType<SetupBlock>().SelectMany(b => b.Steps);

    /// <summary>The keys of what a thing does not work without. What Rabbid Lab comes with is left out: it is at every company.</summary>
    public static IReadOnlyList<string> Needs(TemplateContents c, object item)
    {
        string? Script(string? id) => c.Scripts.Any(s => s.Id == id) ? $"script:{id}" : null;
        string? App(string? id) => c.Packages.Any(a => a.Id == id) ? $"app:{id}" : null;
        string? Group(string? id) => c.Groups.Any(g => g.Id == id) ? $"group:{id}" : null;
        string? Step(JobPart s) => s.Kind switch
        {
            Jobs.RunScript => Script(s.Pick),
            Jobs.Install => App(s.Pick),
            Jobs.InstallGroup => c.SoftwareGroups.Any(g => g.Id == s.Pick) ? $"swgroup:{s.Pick}" : null,
            Jobs.Reimage => c.Setups.Any(x => x.Id == s.Pick) ? $"setup:{s.Pick}" : null,
            _ => null,
        };
        IEnumerable<string?> its = item switch
        {
            Job j => [.. j.Steps.Select(Step), .. (j.Groups ?? []).Select(Group)],
            Workflow w => [.. w.Steps.Select(s => c.Jobs.Any(j => j.Id == s.Job) ? $"job:{s.Job}" : null), .. (w.Groups ?? []).Select(Group)],
            PersonFlow w => w.Jobs.Select(x => c.PersonJobs.Any(j => j.Id == x.Job) ? $"pjob:{x.Job}" : null),
            SoftwareGroup g => g.Apps.Select(App),
            Setup s => StepsOf(c, s).Select(Step),
            DeviceGroup g => [Group(g.Parent), c.GroupPolicies.GetValueOrDefault(g.Id) is { } p && c.Policies.Any(x => x.Id == p) ? $"policy:{p}" : null],
            _ => [],
        };
        return [.. its.OfType<string>().Distinct()];
    }

    // --- In words ---

    private static string GroupName(TemplateContents c, string id) => c.Groups.FirstOrDefault(g => g.Id == id)?.Name
        ?? id switch { DeviceGroups.Servers => "Servers", DeviceGroups.Controllers => "Domain controllers", DeviceGroups.Workstations => "Workstations", DeviceGroups.Laptops => "Laptops", _ => "(deleted group)" };

    private static string? AppName(TemplateContents c, string? id) => c.Packages.FirstOrDefault(a => a.Id == id)?.Name ?? BuiltInApps.Find(id)?.Name;

    private static string Title(TemplateContents c, JobPart step)
    {
        if (step.Kind == Jobs.Scan)
        {
            return "Scan the network"; // the ranges stay behind
        }

        return Jobs.Title(step, new StepNames(
            id => c.Scripts.FirstOrDefault(script => script.Id == id) ?? BuiltInScripts.Find(id),
            id => AppName(c, id),
            id => c.SoftwareGroups.FirstOrDefault(group => group.Id == id),
            id => c.Setups.FirstOrDefault(setup => setup.Id == id)?.Name));
    }

    private static string When(Job j)
    {
        var days = new[] { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };
        var said = j.When switch
        {
            JobSchedule.Now => "Runs once, right away",
            JobSchedule.Once => $"Runs once, on {j.Date} at {j.At}",
            JobSchedule.Every5 => "Runs every 5 minutes",
            JobSchedule.Every15 => "Runs every 15 minutes",
            JobSchedule.Hourly => "Runs every hour",
            JobSchedule.Daily => $"Runs every day at {j.At}",
            JobSchedule.Weekdays => $"Runs Monday to Friday at {j.At}",
            JobSchedule.Weekly => $"Runs every {days[Math.Clamp(j.Day, 0, 6)]} at {j.At}",
            JobSchedule.Monthly => $"Runs every month on {(j.MonthDay == JobSchedule.LastDay ? "the last day" : j.MonthDay == JobSchedule.SecondTuesday ? "the second Tuesday" : $"day {j.MonthDay}")} at {j.At}",
            _ => "Runs when someone runs it or a workflow does",
        };
        return said + j.Ends switch { JobSchedule.OnDate => $", until {j.Until}", JobSchedule.AfterRuns => $", {j.Times} times", _ => "" };
    }

    private static string Where(TemplateContents c, IRunsOn on) => RunsOn.Everywhere(on) ? "On all computers" + RunsOn.Words(on)
        : on.Groups is { Count: > 0 } its ? $"On {PlainText.Listed([.. its.Select(g => GroupName(c, g))])}{RunsOn.Words(on)}" : "On computers added at each company";

    private static string Yes(bool on) => on ? "Yes" : "No";

    /// <summary>All a thing is set to, one line for each.</summary>
    public static IReadOnlyList<string> Lines(TemplateContents c, object item)
    {
        IEnumerable<string?> its = item switch
        {
            Job j => [j.About, .. j.Steps.Select(s => Title(c, s)), When(j), Jobs.UsesComputers(j) ? Where(c, j) : null, $"If a step fails: {(j.Fails == Jobs.GoOn ? "run the rest" : "stop there")}",
                $"Computers that are offline: {(j.Offline == Jobs.Skip ? "skip them" : "run when they are back online")}", $"If the last run is still going: {(j.Busy == Jobs.Queue ? "run after it" : "skip this one")}",
                $"Retries: {j.Retry}", $"Alert when it fails: {Yes(j.Alert)}"],
            Workflow w => [w.About, TemplateFiles.StartOf(w.When, w.Below), .. w.Steps.Select(s => $"Runs {c.Jobs.FirstOrDefault(j => j.Id == s.Job)?.Name ?? "(deleted job)"}"), Where(c, w)],
            PersonJob j => [j.About, .. j.Fields.Select(f => $"Asks for {f.Label}{(f.Required ? "" : ", optional")}"), .. j.Steps.Select(s => PersonSteps.Sentence(s)), $"If a step fails: {(j.Goon ? "run the rest" : "stop there")}"],
            PersonFlow w => [w.About, TemplateFiles.StartOf(w.When, 0), .. w.Jobs.Select(x => $"Runs {c.PersonJobs.FirstOrDefault(j => j.Id == x.Job)?.Name ?? "(deleted job)"}{TemplateFiles.Later(x.Days)}")],
            DeviceScript s => [s.About, s.Language == DeviceScripts.Command ? "Command" : "PowerShell", $"Stopped after {s.Minutes} minutes", $"In {string.Join(", ", s.Categories)}", s.Own ? "Has access levels of its own" : null],
            DeviceApp a => [a.About, TemplateFiles.TypeOf(a), Said("Publisher", a.Publisher), Said("Version", a.Version), $"Category: {a.Category}", .. c.Installers.Where(i => i.Package == a.Id && i.For != "detect").Select(i => $"Installs with {i.Name}"),
                Said("Install switches", a.Switches), Said("Command line", a.Command), Said("Uninstall command", a.Uninstall), a.Detect is { } d ? $"Detected by: {d.Value}{(d.Version is null ? "" : $", {d.Version} or later")}" : null,
                a.TimeLimit is { } most ? $"Stopped after {most} minutes" : null, a.Codes is { } codes ? $"Success codes: {string.Join(", ", codes)}" : null, Said("Restart", a.Restart), Said("Shown under Installed apps as", a.Shows),
                .. (a.Steps ?? []).Select(s => $"{(s.When == "before" ? "Before" : "After")} the install: {s.Text}")],
            SoftwareGroup g => [g.About, .. g.Apps.Select(id => AppName(c, id) ?? "(deleted app)")],
            Setup s => [s.About, .. s.Blocks.Select(id => c.Blocks.FirstOrDefault(b => b.Id == id)).OfType<SetupBlock>().SelectMany(b => b.Steps.Select(x => $"{b.Name}: {Title(c, x)}"))],
            DevicePolicy p => [$"Watched programs: {DevicePolicies.WatchWords(p.Watch)}", $"Alert when a computer stops checking in: {DevicePolicies.OfflineWords(p.Offline)}", $"Shows Ask IT for help: {Yes(p.Help)}",
                $"Pictures with a help request: {DevicePolicies.PictureWords(p.Pictures)}", $"Uninstall lock: {DevicePolicies.UnlockWords(p.Unlock)}", .. p.NoWorkflows.Select(id => $"Does not run {c.Workflows.FirstOrDefault(w => w.Id == id)?.Name}"),
                .. c.GroupPolicies.Where(g => g.Value == p.Id && Four(g.Key)).Select(g => $"Used by {GroupName(c, g.Key)}").Order()],
            DeviceGroup g => [c.Policies.FirstOrDefault(p => p.Id == c.GroupPolicies.GetValueOrDefault(g.Id)) is { } p ? $"Uses the device policy {p.Name}" : "Has no device policy of its own"],
            Role r => [r.About.Length > 0 ? r.About : null, $"Tier {r.Tier}", .. Permissions.Shown().SelectMany(p => p.Actions.Where(a => r.Permissions.Contains(a.Key)).Select(a => $"{p.Name}: {a.Name}")),
                .. r.Levels.Select(l => $"{GroupName(c, l.Key)}: {Level(DeviceGroups.LevelNames, l.Value)}").Order(), $"New groups: {Level(DeviceGroups.LevelNames, r.NewGroups)}",
                .. r.Policies.Select(l => $"{c.Policies.FirstOrDefault(p => p.Id == l.Key)?.Name}: {Level(DevicePolicies.LevelNames, l.Value)}").Order(), $"New device policies: {Level(DevicePolicies.LevelNames, r.NewPolicies)}",
                .. r.ScriptCategories.Select(l => $"Scripts in {l.Key}: {Level(ScriptAccess.LevelNames, l.Value)}").Order(), $"Other scripts: {Level(ScriptAccess.LevelNames, r.ScriptDefault)}"],
            AlertType t => [.. TemplateFiles.TimesOf(t), $"Says when it is over: {Yes(t.Back)}"],
            _ => [],
        };
        return [.. its.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!)];
        static string? Said(string what, string? text) => string.IsNullOrWhiteSpace(text) ? null : $"{what}: {text}";
        static string Level(IReadOnlyList<string> names, int level) => level >= 0 && level < names.Count ? names[level] : "Unknown";
    }

    // --- Two versions of one thing ---

    private static readonly string[] Aside = ["id", "by", "changed", "made", "on", "runs", "lastSlot", "skips", "group", "lastRun", "lastJobRun", "draft", "unpublished", "days", "time", "tier", "parent", "members", "mfa", "scope", "to", "image", "path", "files"];

    private static readonly Dictionary<string, string> Said = new()
    {
        ["name"] = "name", ["about"] = "description", ["steps"] = "steps", ["blocks"] = "steps", ["jobs"] = "jobs", ["groups"] = "computers", ["clients"] = "computers", ["if"] = "computers", ["ifText"] = "computers",
        ["when"] = "schedule", ["at"] = "schedule", ["date"] = "schedule", ["day"] = "schedule", ["monthDay"] = "schedule", ["ends"] = "schedule", ["until"] = "schedule", ["times"] = "schedule", ["below"] = "schedule",
        ["text"] = "script text", ["fields"] = "fields it asks for", ["apps"] = "packages", ["installers"] = "installer files", ["switches"] = "switches", ["command"] = "command line", ["uninstall"] = "uninstall command",
        ["detect"] = "detection", ["version"] = "version", ["categories"] = "categories", ["permissions"] = "permissions", ["levels"] = "access to device groups", ["newGroups"] = "access to device groups",
        ["policies"] = "access to device policies", ["newPolicies"] = "access to device policies", ["scriptCategories"] = "access to scripts", ["scriptDefault"] = "access to scripts", ["scriptOwn"] = "access to scripts",
        ["noWorkflows"] = "workflows", ["usedBy"] = "device groups that use it", ["policy"] = "device policy", ["color"] = "color",
    };

    // The thing as JSON without what is no part of it: ids, dates, whether it is on, and what each company fills in. file: what the import knows of, so a group only this company has makes no difference.
    private static JsonObject Plain(TemplateContents c, object item, TemplateContents file)
    {
        var o = JsonSerializer.SerializeToNode(item, item.GetType(), TemplateFiles.Json)!.AsObject();
        // A role's tier counts; the one a workflow had before groups does not.
        foreach (var name in Aside.Where(n => !(item is Role && n == "tier")))
        {
            o.Remove(name);
        }
        void Only(string name, Func<string, bool> known)
        {
            foreach (var id in o[name]!.AsObject().Select(p => p.Key).Where(id => !known(id)).ToList())
            {
                o[name]!.AsObject().Remove(id);
            }
        }
        switch (item)
        {
            case Setup s:
                o["blocks"] = JsonSerializer.SerializeToNode(s.Blocks.Select(id => c.Blocks.FirstOrDefault(b => b.Id == id)).OfType<SetupBlock>().Select(b => new { b.Name, b.Steps }), TemplateFiles.Json);
                break;
            case DeviceApp a:
                o["installers"] = JsonSerializer.SerializeToNode(c.Installers.Where(i => i.Package == a.Id).Select(i => $"{i.For} {i.Name}").Order(), TemplateFiles.Json);
                break;
            case DeviceGroup g:
                o["policy"] = c.GroupPolicies.GetValueOrDefault(g.Id);
                break;
            case DevicePolicy p:
                o["noWorkflows"] = JsonSerializer.SerializeToNode(p.NoWorkflows.Where(id => file.Workflows.Any(w => w.Id == id)).Order(), TemplateFiles.Json);
                o["usedBy"] = JsonSerializer.SerializeToNode(c.GroupPolicies.Where(g => g.Value == p.Id && Four(g.Key)).Select(g => g.Key).Order(), TemplateFiles.Json);
                break;
            case Role:
                Only("levels", id => Four(id) || file.Groups.Any(g => g.Id == id));
                Only("policies", id => file.Policies.Any(p => p.Id == id));
                Only("scriptOwn", id => BuiltInScripts.Is(id) || file.Scripts.Any(s => s.Id == id));
                break;
        }
        return o;
    }

    /// <summary>What is different between the version here and the one in the file, in a sentence; null when they are the same.</summary>
    public static string? Difference(TemplateContents here, object now, TemplateContents file, object next)
    {
        var (a, b) = (Plain(here, now, file), Plain(file, next, file));
        List<string> parts = [.. a.Select(p => p.Key).Union(b.Select(p => p.Key)).Where(k => !JsonNode.DeepEquals(a[k], b[k])).Select(k => Said.GetValueOrDefault(k, "settings")).Distinct()];
        if (parts.Count == 0)
        {
            return null;
        }
        var (was, will) = (Lines(here, now), Lines(file, next));
        List<string> added = [.. will.Except(was)], gone = [.. was.Except(will)];
        if (parts.Count == 1 && parts[0] is "steps" or "jobs" or "packages" or "permissions")
        {
            if (added.Count > 0 && gone.Count == 0)
            {
                return added.Count == 1 ? $"{added[0]} is new." : $"{added[0]} and {added.Count - 1} more are new.";
            }
            if (gone.Count > 0 && added.Count == 0)
            {
                return gone.Count == 1 ? $"{gone[0]} is not in the file." : $"{gone[0]} and {gone.Count - 1} more are not in the file.";
            }
        }
        return $"The {PlainText.Listed(parts)} {(parts.Count > 1 || parts[0].EndsWith('s') ? "are" : "is")} different.";
    }

    /// <summary>The same contents with these ids in place of others, wherever they are named. ids: from the id in the file to the one here.</summary>
    public static TemplateContents With(TemplateContents c, IReadOnlyDictionary<string, string> ids)
    {
        if (ids.All(i => i.Key == i.Value))
        {
            return TemplateFiles.Copy(c);
        }
        return Swap(JsonSerializer.SerializeToNode(c, TemplateFiles.Json))!.Deserialize<TemplateContents>(TemplateFiles.Json)!;

        string Id(string text) => ids.TryGetValue(text, out var to) ? to : text.IndexOf(':') is > 0 and < 10 && ids.TryGetValue(IdOf(text), out var its) ? $"{KindOf(text)}:{its}" : text;
        JsonNode? Swap(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    return new JsonObject(o.Select(p => KeyValuePair.Create(Id(p.Key), Swap(p.Value))));
                case JsonArray a:
                    return new JsonArray([.. a.Select(Swap)]);
                case JsonValue v when v.TryGetValue<string>(out var text):
                    return JsonValue.Create(Id(text));
                default:
                    return node?.DeepClone();
            }
        }
    }
}
