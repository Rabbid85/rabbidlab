namespace RabbidLab.Server;

/// <summary>one line of the audit. Event is null when no log had it, then nobody knows the old value. Change is its id for Undo</summary>
public sealed record AuditRow
{
    public required string Id { get; init; }
    public required DateTime At { get; init; }
    public string? By { get; init; }
    public string? Account { get; init; }
    public bool App { get; init; }
    public required string Dn { get; init; }
    public required string Name { get; init; }
    public required string Kind { get; init; }
    public required string Where { get; init; }
    public string? Guid { get; init; }
    public required string Attribute { get; init; }
    public required string Label { get; init; }
    public List<string>? Old { get; init; }
    public List<string>? New { get; init; }
    public string? Dc { get; init; }
    public required string Op { get; init; }
    public required string What { get; init; }
    public int? Event { get; init; }
    public string? Change { get; init; }
}

/// <summary>State is recording, silent, waiting, denied, unreachable, error or unsupported</summary>
public sealed record AuditDc(string Name, string State, string? Problem);

/// <summary>puts the logs, AD's own metadata and our activity log together</summary>
public static class AuditView
{
    // anything older than this at the last read should have been in the log
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    /// <summary>newest first, metadata only fills in what no log had</summary>
    public static List<AuditRow> Rows(
        IReadOnlyList<AuditEntry> entries,
        IReadOnlyList<AdChange> changes,
        IReadOnlyList<ActivityEntry> activity,
        string? serviceAccount)
    {
        var own = new OwnChanges(activity);
        var recorded = new RecordedChanges(entries);
        var rows = FromLogs(entries, own, serviceAccount);
        foreach (var change in changes)
        {
            rows.AddRange(FromMetadata(change, recorded, own));
        }

        return [.. rows.OrderByDescending(row => row.At).ThenBy(row => row.Id, StringComparer.Ordinal)];
    }

    private static List<AuditRow> FromLogs(IReadOnlyList<AuditEntry> entries, OwnChanges own, string? serviceAccount)
    {
        var rows = new List<AuditRow>();
        var byOperation = new Dictionary<string, ActivityEntry?>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var name = Ldap.Name(entry.Dn);
            var account = entry.Account is null ? null : Ldap.Account(entry.Account);
            if (!byOperation.TryGetValue(entry.Op, out var ours))
            {
                var isOurs = account is not null && account.Equals(serviceAccount, StringComparison.OrdinalIgnoreCase);
                ours = isOurs ? own.Find(entry.At, name) : null;
                byOperation[entry.Op] = ours;
            }

            var words = AuditWords.Describe(entry);
            rows.Add(new AuditRow
            {
                Id = entry.Id,
                At = entry.At,
                By = ours?.By ?? entry.ByName ?? account,
                Account = entry.Account,
                App = ours is not null,
                Dn = entry.Dn,
                Name = name,
                Kind = entry.Kind,
                Where = AuditWords.WhereIs(entry.Dn),
                Guid = entry.Guid,
                Attribute = entry.Attribute,
                Label = words.Label,
                Old = words.Old,
                New = words.New,
                Dc = entry.Dc,
                Op = entry.Op,
                What = entry.What,
                Event = entry.Event,
                Change = ours?.Change,
            });
        }

        return rows;
    }

    private static IEnumerable<AuditRow> FromMetadata(AdChange change, RecordedChanges recorded, OwnChanges own)
    {
        if (change.What == "changed")
        {
            return change.Attributes
                .Where(attribute => !recorded.HasAttribute(change, attribute))
                .Select(attribute => ToRow(change, attribute, own));
        }

        return recorded.HasObject(change) ? [] : [ToRow(change, own)];
    }

    private static AuditRow ToRow(AdChange change, OwnChanges own)
    {
        var key = KeyOf(change);
        var ours = own.Find(change.At, change.Name);
        var words = AuditWords.DescribeObject(change.What, change.Where.Length > 0 ? change.Where : AuditWords.DomainOf(change.Dn));
        return new AuditRow
        {
            Id = $"meta:{key}:{change.What}:{change.At.Ticks}",
            At = change.At,
            By = ours?.By,
            App = ours is not null,
            Dn = change.Dn,
            Name = change.Name,
            Kind = change.Kind,
            Where = change.Where,
            Guid = change.Guid,
            Attribute = AuditEntries.Whole,
            Label = words.Label,
            Old = words.Old,
            New = words.New,
            Op = $"meta:{key}:{change.At:yyyyMMddHHmmss}",
            What = change.What,
            Change = ours?.Change,
        };
    }

    private static AuditRow ToRow(AdChange change, AdAttributeChange attribute, OwnChanges own)
    {
        var key = KeyOf(change);
        var ours = own.Find(attribute.At, change.Name);
        List<string>? old = null;
        List<string>? now = attribute.Now is null ? null : [.. attribute.Now.Select(value => AuditWords.Show(attribute.Name, value))];

        // the metadata says who came and who went, but never what a value was before
        if (now is not null && AuditEntries.Lists.ContainsKey(attribute.Name))
        {
            old = attribute.Removed ? now : [];
            now = attribute.Removed ? [] : now;
        }

        return new AuditRow
        {
            Id = $"meta:{key}:{attribute.Name}:{attribute.At.Ticks}{(attribute.Removed ? ":out" : "")}",
            At = attribute.At,
            By = ours?.By,
            App = ours is not null,
            Dn = change.Dn,
            Name = change.Name,
            Kind = change.Kind,
            Where = change.Where,
            Guid = change.Guid,
            Attribute = attribute.Name,
            Label = AuditWords.Label(attribute.Name, old, now),
            Old = old,
            New = now,
            Dc = attribute.Dc,
            Op = $"meta:{key}:{attribute.At:yyyyMMddHHmmss}",
            What = "changed",
            Change = ours?.Change,
        };
    }

    private static string KeyOf(AdChange change) => change.Guid ?? change.Dn.ToLowerInvariant();

    public static List<AuditDc> Dcs(IReadOnlyList<(string Name, AuditDcState State)> dcs, IReadOnlyList<AuditRow> rows) =>
        [.. dcs.Select(dc => ToDc(dc.Name, dc.State, rows))];

    private static AuditDc ToDc(string name, AuditDcState state, IReadOnlyList<AuditRow> rows)
    {
        if (state.State != AuditDcState.Read)
        {
            return new AuditDc(name, state.State, state.Problem);
        }

        // we can read its log, but auditing is off on it
        var isSilent = rows.Any(row =>
            row.Event is null
            && string.Equals(row.Dc, name, StringComparison.OrdinalIgnoreCase)
            && row.At >= state.FirstRead
            && row.At <= state.LastRead - Margin);
        return new AuditDc(name, isSilent ? "silent" : "recording", null);
    }
}
