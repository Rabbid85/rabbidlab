using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>a thing in a template. Value is the job, script or whatever it is</summary>
public sealed record TemplateItem(string Key, string Name, object Value);

/// <summary>finds things in the contents of a template. a key is the kind and the id, like job:5ab3</summary>
public static partial class TemplateItems
{
    public static string KindOf(string key) => key[..Math.Max(0, key.IndexOf(':'))];

    public static string IdOf(string key) => key[(key.IndexOf(':') + 1)..];

    /// <summary>the page has one kind for all jobs and one for all workflows</summary>
    public static string ShownKind(string key) => KindOf(key) switch
    {
        "pjob" => "job",
        "pflow" => "flow",
        var kind => kind,
    };

    /// <summary>is this an id we could have made. a few things every install starts with have a word instead</summary>
    public static bool IsId(string kind, string id) => MadeId().IsMatch(id) || kind switch
    {
        "policy" => id is DeviceGroups.Servers or DeviceGroups.Workstations,
        "pjob" => id is "close-account" or "remove-access" or "delete-account" or "create-user",
        "pflow" => id is "onboard" or "offboard",
        _ => false,
    };

    /// <summary>servers, workstations and the others every install has</summary>
    public static bool IsBuiltInGroup(string id) => DeviceGroups.Rule(id) is not null;

    /// <summary>everything in it, what others need comes first because that's the order of an import</summary>
    public static List<TemplateItem> In(TemplateContents contents) =>
    [
        .. contents.AlertTypes.Select(type => new TemplateItem($"alert:{type.Id}", type.Name, type)),
        .. contents.Scripts.Select(script => new TemplateItem($"script:{script.Id}", script.Name, script)),
        .. contents.Packages.Select(app => new TemplateItem($"app:{app.Id}", app.Name, app)),
        .. contents.SoftwareGroups.Select(group => new TemplateItem($"swgroup:{group.Id}", group.Name, group)),
        .. contents.Policies.Select(policy => new TemplateItem($"policy:{policy.Id}", policy.Name, policy)),
        .. contents.Groups.OrderBy(group => group.Parent is not null).Select(group => new TemplateItem($"group:{group.Id}", group.Name, group)),
        .. contents.Setups.Select(setup => new TemplateItem($"setup:{setup.Id}", setup.Name, setup)),
        .. contents.Jobs.Select(job => new TemplateItem($"job:{job.Id}", job.Name, job)),
        .. contents.Workflows.Select(flow => new TemplateItem($"flow:{flow.Id}", flow.Name, flow)),
        .. contents.PersonJobs.Select(job => new TemplateItem($"pjob:{job.Id}", job.Name, job)),
        .. contents.PersonWorkflows.Select(flow => new TemplateItem($"pflow:{flow.Id}", flow.Name, flow)),
        .. contents.Roles.Select(role => new TemplateItem($"role:{role.Id}", role.Name, role)),
    ];

    /// <summary>the blocks of steps a setup is made of</summary>
    public static IEnumerable<SetupBlock> BlocksOf(TemplateContents contents, Setup setup) =>
        setup.Blocks.Select(id => contents.Blocks.Find(block => block.Id == id)).OfType<SetupBlock>();

    /// <summary>the keys of what a thing doesn't work without. what comes with every install isn't in there</summary>
    public static List<string> Needs(TemplateContents contents, object item)
    {
        IEnumerable<string?> keys = item switch
        {
            Job job => [.. job.Steps.Select(NeedOfStep), .. (job.Groups ?? []).Select(Group)],
            Workflow flow => [.. flow.Steps.Select(step => Known("job", step.Job, contents.Jobs, job => job.Id)), .. (flow.Groups ?? []).Select(Group)],
            PersonFlow flow => flow.Jobs.Select(planned => Known("pjob", planned.Job, contents.PersonJobs, job => job.Id)),
            SoftwareGroup group => group.Apps.Select(App),
            Setup setup => BlocksOf(contents, setup).SelectMany(block => block.Steps).Select(NeedOfStep),
            DeviceGroup group => [Group(group.Parent), Policy(contents.GroupPolicies.GetValueOrDefault(group.Id))],
            _ => [],
        };
        return [.. keys.OfType<string>().Distinct()];

        string? App(string? id) => Known("app", id, contents.Packages, app => app.Id);
        string? Group(string? id) => Known("group", id, contents.Groups, group => group.Id);
        string? Policy(string? id) => Known("policy", id, contents.Policies, policy => policy.Id);
        string? NeedOfStep(JobPart step) => step.Kind switch
        {
            Jobs.RunScript => Known("script", step.Pick, contents.Scripts, script => script.Id),
            Jobs.Install => App(step.Pick),
            Jobs.InstallGroup => Known("swgroup", step.Pick, contents.SoftwareGroups, group => group.Id),
            Jobs.Reimage => Known("setup", step.Pick, contents.Setups, setup => setup.Id),
            _ => null,
        };
    }

    /// <summary>a copy with other ids, everywhere they are named. ids goes from the one in the file to the one here</summary>
    public static TemplateContents WithIds(TemplateContents contents, IReadOnlyDictionary<string, string> ids)
    {
        if (ids.All(id => id.Key == id.Value))
        {
            return TemplateFiles.Copy(contents);
        }

        var swapped = Swap(JsonSerializer.SerializeToNode(contents, TemplateFiles.Json), ids);
        return swapped.Deserialize<TemplateContents>(TemplateFiles.Json)!;
    }

    private static JsonNode? Swap(JsonNode? node, IReadOnlyDictionary<string, string> ids) => node switch
    {
        JsonObject values => new JsonObject(values.Select(value => KeyValuePair.Create(SwapId(value.Key, ids), Swap(value.Value, ids)))),
        JsonArray list => new JsonArray([.. list.Select(item => Swap(item, ids))]),
        JsonValue value when value.TryGetValue<string>(out var text) => JsonValue.Create(SwapId(text, ids)),
        _ => node?.DeepClone(),
    };

    // a bare id, or one inside a key
    private static string SwapId(string text, IReadOnlyDictionary<string, string> ids)
    {
        const int LongestKind = 9;
        if (ids.TryGetValue(text, out var other))
        {
            return other;
        }

        var isKey = text.IndexOf(':') is > 0 and <= LongestKind;
        return isKey && ids.TryGetValue(IdOf(text), out var inKey) ? $"{KindOf(text)}:{inKey}" : text;
    }

    private static string? Known<T>(string kind, string? id, List<T> list, Func<T, string> idOf) =>
        list.Exists(item => idOf(item) == id) ? $"{kind}:{id}" : null;

    [GeneratedRegex("^[0-9a-f]{6,32}$")]
    private static partial Regex MadeId();
}
