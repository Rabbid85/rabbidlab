namespace RabbidLab.Server;

/// <summary>knows which changes a Security log already told us about</summary>
internal sealed class RecordedChanges
{
    // an event and the object's own metadata can be this far apart
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(2);

    private static readonly HashSet<string> RenamedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "name",
        "cn",
        "ou",
        "distinguishedName",
    };

    private readonly Dictionary<string, List<AuditEntry>> byObject = new(StringComparer.OrdinalIgnoreCase);

    public RecordedChanges(IEnumerable<AuditEntry> entries)
    {
        foreach (var entry in entries)
        {
            Add(entry.Dn, entry);
            if (entry.Guid is not null)
            {
                Add(entry.Guid, entry);
            }
        }
    }

    private void Add(string key, AuditEntry entry)
    {
        if (!byObject.TryGetValue(key, out var entries))
        {
            entries = [];
            byObject[key] = entries;
        }

        entries.Add(entry);
    }

    public bool HasObject(AdChange change) =>
        About(change, change.At).Any(entry => entry.Attribute == AuditEntries.Whole && entry.What == change.What);

    public bool HasAttribute(AdChange change, AdAttributeChange attribute) =>
        About(change, attribute.At).Any(entry =>
            entry.Attribute.Equals(attribute.Name, StringComparison.OrdinalIgnoreCase)
            || (entry.Attribute == AuditEntries.Moved && RenamedAttributes.Contains(attribute.Name)));

    private IEnumerable<AuditEntry> About(AdChange change, DateTime at)
    {
        var byGuid = change.Guid is null ? [] : byObject.GetValueOrDefault(change.Guid) ?? [];
        var byDn = byObject.GetValueOrDefault(change.Dn) ?? [];
        return byGuid.Concat(byDn).Where(entry => (entry.At - at).Duration() <= Slack);
    }
}
