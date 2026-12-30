using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Server;

/// <summary>what is different between a thing here and the same thing in a file</summary>
public static class TemplateDifference
{
    // each company has its own of these
    private static readonly string[] NotCompared =
    [
        "id", "by", "changed", "made", "on", "runs", "lastSlot", "skips", "group", "lastRun", "lastJobRun", "draft", "unpublished",
        "days", "time", "tier", "parent", "members", "mfa", "scope", "to", "image", "path", "files",
    ];

    // what a setting is called, by its name in the file
    private static readonly Dictionary<string, string> Names = new()
    {
        ["name"] = "name",
        ["about"] = "description",
        ["steps"] = "steps",
        ["blocks"] = "steps",
        ["jobs"] = "jobs",
        ["groups"] = "computers",
        ["clients"] = "computers",
        ["if"] = "computers",
        ["ifText"] = "computers",
        ["when"] = "schedule",
        ["at"] = "schedule",
        ["date"] = "schedule",
        ["day"] = "schedule",
        ["monthDay"] = "schedule",
        ["ends"] = "schedule",
        ["until"] = "schedule",
        ["times"] = "schedule",
        ["below"] = "schedule",
        ["text"] = "script text",
        ["fields"] = "fields it asks for",
        ["apps"] = "packages",
        ["installers"] = "installer files",
        ["switches"] = "switches",
        ["command"] = "command line",
        ["uninstall"] = "uninstall command",
        ["detect"] = "detection",
        ["version"] = "version",
        ["categories"] = "categories",
        ["permissions"] = "permissions",
        ["levels"] = "access to device groups",
        ["newGroups"] = "access to device groups",
        ["policies"] = "access to device policies",
        ["newPolicies"] = "access to device policies",
        ["scriptCategories"] = "access to scripts",
        ["scriptDefault"] = "access to scripts",
        ["scriptOwn"] = "access to scripts",
        ["noWorkflows"] = "workflows",
        ["usedBy"] = "device groups that use it",
        ["policy"] = "device policy",
        ["color"] = "color",
    };

    /// <summary>in one sentence, null when they are the same</summary>
    public static string? Between(TemplateContents here, object current, TemplateContents file, object next)
    {
        var parts = ChangedParts(Comparable(here, current, file), Comparable(file, next, file));
        if (parts.Count == 0)
        {
            return null;
        }

        var before = TemplateWords.Lines(here, current);
        var after = TemplateWords.Lines(file, next);
        List<string> added = [.. after.Except(before)];
        List<string> gone = [.. before.Except(after)];
        if (parts is ["steps" or "jobs" or "packages" or "permissions"])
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

        var isMany = parts.Count > 1 || parts[0].EndsWith('s');
        return $"The {PlainText.Listed(parts)} {(isMany ? "are" : "is")} different.";
    }

    private static List<string> ChangedParts(JsonObject current, JsonObject next)
    {
        var names = current.Select(part => part.Key).Union(next.Select(part => part.Key));
        return
        [
            .. names
                .Where(name => !JsonNode.DeepEquals(current[name], next[name]))
                .Select(name => Names.GetValueOrDefault(name, "settings"))
                .Distinct(),
        ];
    }

    // file is what the import knows of, so a group that only this company has makes no difference
    private static JsonObject Comparable(TemplateContents contents, object item, TemplateContents file)
    {
        var plain = JsonSerializer.SerializeToNode(item, item.GetType(), TemplateFiles.Json)!.AsObject();
        foreach (var name in NotCompared)
        {
            // the tier of a role counts, the one on a workflow is left over from before there were groups
            if (name != "tier" || item is not Role)
            {
                plain.Remove(name);
            }
        }

        switch (item)
        {
            case Setup setup:
                plain["blocks"] = ToNode(TemplateItems.BlocksOf(contents, setup).Select(block => new { block.Name, block.Steps }));
                break;
            case DeviceApp app:
                var installers = contents.Installers.Where(installer => installer.Package == app.Id);
                plain["installers"] = ToNode(installers.Select(installer => $"{installer.For} {installer.Name}").Order());
                break;
            case DeviceGroup group:
                plain["policy"] = contents.GroupPolicies.GetValueOrDefault(group.Id);
                break;
            case DevicePolicy policy:
                var groups = contents.GroupPolicies.Where(use => use.Value == policy.Id && TemplateItems.IsBuiltInGroup(use.Key));
                plain["noWorkflows"] = ToNode(policy.NoWorkflows.Where(id => file.Workflows.Exists(flow => flow.Id == id)).Order());
                plain["usedBy"] = ToNode(groups.Select(use => use.Key).Order());
                break;
            case Role:
                KeepOnly(plain["levels"]!, id => TemplateItems.IsBuiltInGroup(id) || file.Groups.Exists(group => group.Id == id));
                KeepOnly(plain["policies"]!, id => file.Policies.Exists(policy => policy.Id == id));
                KeepOnly(plain["scriptOwn"]!, id => BuiltInScripts.Is(id) || file.Scripts.Exists(script => script.Id == id));
                break;
        }

        return plain;
    }

    private static JsonNode? ToNode<T>(IEnumerable<T> items) => JsonSerializer.SerializeToNode(items, TemplateFiles.Json);

    private static void KeepOnly(JsonNode levels, Func<string, bool> isKnown)
    {
        var byId = levels.AsObject();
        foreach (var id in byId.Select(level => level.Key).Where(id => !isKnown(id)).ToList())
        {
            byId.Remove(id);
        }
    }
}
