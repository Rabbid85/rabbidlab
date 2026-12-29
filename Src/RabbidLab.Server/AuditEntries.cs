namespace RabbidLab.Server;

/// <summary>one change as ad-audit.jsonl keeps it, Op is the same for everything one save did</summary>
public sealed record AuditEntry(
    string Id,
    DateTime At,
    string Dc,
    int Event,
    string Op,
    string What,
    string Dn,
    string? Guid,
    string Kind,
    string Attribute,
    List<string> Old,
    List<string> New,
    string? Account,
    string? ByName = null);

/// <summary>makes changes out of Security log events, AD logs the old and the new value apart</summary>
public static class AuditEntries
{
    /// <summary>stands in for the attribute when the whole object was made, deleted or restored</summary>
    public const string Whole = "(object)";

    /// <summary>same for a move or a rename</summary>
    public const string Moved = "(moved)";

    private const string ValueAdded = "%%14674";

    /// <summary>lists people add to and take from, so there's no old and new value</summary>
    public static readonly IReadOnlyDictionary<string, string> Lists = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["member"] = "Member",
        ["servicePrincipalName"] = "Service principal name",
        ["msDS-AllowedToDelegateTo"] = "Delegation target",
    };

    private sealed record Operation(string Id, string Kind, string? Guid, string? Account)
    {
        public AuditEntry ToEntry(SecurityEvent change, string what, string dn) =>
            new(
                $"{change.Dc}:{change.Record}:{change.At:yyyyMMddHHmmss}",
                change.At,
                change.Dc,
                change.Id,
                Id,
                what,
                dn,
                Guid,
                Kind,
                Whole,
                [],
                [],
                Account);
    }

    public static List<AuditEntry> From(IEnumerable<SecurityEvent> events)
    {
        var operations = events
            .Where(change => SecurityQueries.DirectoryChanges.Contains(change.Id))
            .OrderBy(change => change.Record)
            .GroupBy(change => (change.Operation, ObjectOf(change)));
        return [.. operations.SelectMany(operation => Read([.. operation]))];
    }

    private static string ObjectOf(SecurityEvent change) =>
        GuidOf(change) ?? change.Get("ObjectDN") ?? change.Get("NewObjectDN") ?? "";

    private static List<AuditEntry> Read(List<SecurityEvent> changes)
    {
        // GPOs, DNS records and AD's own things
        var first = changes[0];
        if (KindOf(first.Get("ObjectClass")) is not { } kind)
        {
            return [];
        }

        var id = first.Operation.Trim('{', '}').ToLowerInvariant();
        var operation = new Operation(id, kind, GuidOf(first), AccountOf(first));
        var objects = changes
            .Select(change => ReadObjectChange(change, operation))
            .OfType<AuditEntry>();
        var attributes = changes
            .Where(change => change.Id == SecurityQueries.AttributeChanged && change.Get("AttributeLDAPDisplayName") is not null)
            .GroupBy(change => change.Get("AttributeLDAPDisplayName")!, StringComparer.OrdinalIgnoreCase)
            .SelectMany(values => ReadAttributeChange(values.Key, [.. values], operation));
        return [.. objects, .. attributes];
    }

    private static AuditEntry? ReadObjectChange(SecurityEvent change, Operation operation)
    {
        var dn = change.Get("ObjectDN");
        var oldDn = change.Get("OldObjectDN") ?? "";
        var newDn = change.Get("NewObjectDN");
        switch (change.Id)
        {
            case SecurityQueries.ObjectMade when dn is not null && !IsGone(dn):
                return operation.ToEntry(change, "made", dn);

            case SecurityQueries.ObjectDeleted when dn is not null:
                return operation.ToEntry(change, "deleted", dn);

            case SecurityQueries.ObjectRestored when newDn is not null:
                return operation.ToEntry(change, "restored", newDn) with { Old = [oldDn], New = [newDn] };

            // a move into Deleted Objects is just the delete again
            case SecurityQueries.ObjectMoved when newDn is not null && !IsGone(newDn):
                return operation.ToEntry(change, "moved", newDn) with { Attribute = Moved, Old = [oldDn], New = [newDn] };

            default:
                return null;
        }
    }

    private static List<AuditEntry> ReadAttributeChange(string attribute, List<SecurityEvent> changes, Operation operation)
    {
        if (changes[0].Get("ObjectDN") is not { } dn || IsGone(dn) || IsNoise(attribute, operation.Kind))
        {
            return [];
        }

        var added = changes.Where(change => change.Get("OperationType")?.Contains(ValueAdded, StringComparison.Ordinal) == true).ToList();
        var removed = changes.Except(added).ToList();
        var oldValues = ValuesOf(attribute, removed);
        var newValues = ValuesOf(attribute, added);
        if (!Lists.ContainsKey(attribute))
        {
            var entry = operation.ToEntry(changes[0], "changed", dn);
            return [entry with { Attribute = attribute, Old = oldValues, New = newValues }];
        }

        var entries = new List<AuditEntry>();
        if (added.Count > 0)
        {
            entries.Add(operation.ToEntry(added[0], "changed", dn) with { Attribute = attribute, New = newValues });
        }

        if (removed.Count > 0)
        {
            entries.Add(operation.ToEntry(removed[0], "changed", dn) with { Attribute = attribute, Old = oldValues });
        }

        return entries;
    }

    // computers change their own password every 30 days
    private static bool IsNoise(string attribute, string kind) =>
        AttributeNames.Noise.Contains(attribute)
        || (kind == "computer" && AttributeNames.Passwords.Contains(attribute));

    // AD shouldn't log a secret, but this file would keep it for a year
    private static List<string> ValuesOf(string attribute, List<SecurityEvent> changes) =>
        [
            .. changes.Select(change => AttributeNames.Secrets.Contains(attribute)
                ? AuditWords.Hidden
                : change.Data.GetValueOrDefault("AttributeValue") ?? ""),
        ];

    private static string? KindOf(string? objectClass) => objectClass?.ToLowerInvariant() switch
    {
        "user" or "inetorgperson" => "user",
        "computer" or "msds-groupmanagedserviceaccount" or "msds-managedserviceaccount" => "computer",
        "group" => "group",
        "organizationalunit" => "ou",
        _ => null,
    };

    private static string? GuidOf(SecurityEvent change) =>
        Guid.TryParse(change.Get("ObjectGUID")?.Trim('%', '{', '}', ' '), out var guid) ? guid.ToString() : null;

    private static string? AccountOf(SecurityEvent change)
    {
        var user = change.Get("SubjectUserName");
        var domain = change.Get("SubjectDomainName");
        return user is null || domain is null ? user : $"{domain}\\{user}";
    }

    private static bool IsGone(string dn) =>
        dn.Contains("\\0ADEL:", StringComparison.OrdinalIgnoreCase) || DirectoryTools.IsInDnsPartition(dn);
}
