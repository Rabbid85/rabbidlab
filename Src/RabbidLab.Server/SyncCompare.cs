using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>finds what changed and which DCs have it, from the version numbers every DC keeps per attribute</summary>
public static partial class SyncCompare
{
    public const string Origin = "origin";
    public const string Ok = "ok";
    public const string Pending = "pending";
    public const string Unknown = "unknown";

    // nobody does these on purpose
    private static readonly HashSet<string> Noise = new(AttributeNames.Noise, StringComparer.OrdinalIgnoreCase)
    {
        "whenChanged",
        "uSNChanged",
        "objectClass",
        "instanceType",
        "nTSecurityDescriptor",
        "objectCategory",
        "objectSid",
        "sAMAccountType",
        "objectGUID",
        "whenCreated",
        "uSNCreated",
        "isCriticalSystemObject",
        "msDS-RevealedUsers",
        "msDS-RevealedList",
        "replPropertyMetaData",
    };

    // AD says 1601 for never deleted
    private static readonly DateTime NeverDeleted = new(1602, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>one msDS-ReplAttributeMetaData value</summary>
    public static AttrMeta Attribute(string xml) => new(
        Tag(xml, "pszAttributeName") ?? "",
        ToNumber(Tag(xml, "dwVersion")),
        ToTime(Tag(xml, "ftimeLastOriginatingChange")),
        Tag(xml, "pszLastOriginatingDsaDN"));

    /// <summary>one msDS-ReplValueMetaData value, a removed member keeps its own</summary>
    public static ValueMeta Value(string xml) => new(
        Tag(xml, "pszAttributeName") ?? "",
        Tag(xml, "pszObjectDn") ?? "",
        ToNumber(Tag(xml, "dwVersion")),
        ToTime(Tag(xml, "ftimeLastOriginatingChange")),
        ToTime(Tag(xml, "ftimeDeleted")) > NeverDeleted,
        Tag(xml, "pszLastOriginatingDsaDN"));

    /// <summary>DC01 out of CN=NTDS Settings,CN=DC01,CN=Servers and so on</summary>
    public static string? Server(string? dsa) =>
        dsa is not null && NtdsSettings().Match(dsa) is { Success: true } match ? match.Groups[1].Value.ToUpperInvariant() : null;

    public static SyncSeen Seen(LdapRow row)
    {
        var attributes = new Dictionary<string, AttrMeta>(StringComparer.OrdinalIgnoreCase);
        foreach (var attribute in row.TextsInRanges("msDS-ReplAttributeMetaData").Select(Attribute).Where(meta => meta.Name.Length > 0))
        {
            attributes[attribute.Name] = attribute;
        }

        var values = new Dictionary<string, ValueMeta>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in row.TextsInRanges("msDS-ReplValueMetaData").Select(Value).Where(value => value.Name.Length > 0))
        {
            values[value.Key] = value;
        }

        return new SyncSeen(attributes, values, row);
    }

    /// <summary>null when nothing worth showing changed. A null in byDc: that DC doesn't have it, a missing DC couldn't be read</summary>
    public static SyncChange? Compare(
        string id,
        IReadOnlyDictionary<string, SyncSeen?> byDc,
        IReadOnlyCollection<string> allDcs,
        DateTime since,
        string baseDn)
    {
        var held = byDc.Values.OfType<SyncSeen>().ToList();
        if (held.Count == 0)
        {
            return null;
        }

        var row = held.MaxBy(TotalVersions)!.Row;
        var kind = Kind(row.Texts("objectClass"));
        var created = DirectoryTools.ReadTime(row.Text("whenCreated"));
        var isNew = created >= since;
        var attributes = NewestOf(held.SelectMany(seen => seen.Attrs.Values), attribute => attribute.Name)
            .Where(attribute => attribute.At >= since && IsWorthShowing(attribute.Name, kind))
            .ToList();
        var values = NewestOf(held.SelectMany(seen => seen.Values.Values), value => value.Key)
            .Where(value => value.At >= since)
            .ToList();
        if (attributes.Count == 0 && values.Count == 0 && !isNew)
        {
            return null;
        }

        var (at, dsa) = attributes
            .Select(attribute => (attribute.At, attribute.Dsa))
            .Concat(values.Select(value => (value.At, value.Dsa)))
            .OrderByDescending(change => change.At)
            .FirstOrDefault((At: created ?? since, Dsa: null));
        var on = Server(dsa);
        var delta = new SyncDelta(kind, isNew, [.. attributes.Select(attribute => attribute.Name)], values, row, baseDn);
        var (what, details) = SyncWords.Describe(delta);
        return new SyncChange(
            Id: id,
            Kind: kind,
            Name: NameOf(row, kind),
            Sub: kind is "user" or "computer" ? row.Text("sAMAccountName")?.TrimEnd('$') : SyncWords.Kind(kind),
            What: what,
            Details: details,
            On: on,
            At: at,
            Places: allDcs.ToDictionary(dc => dc, dc => PlaceOn(dc, on, byDc, attributes, values), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>the 16 bytes of an objectGUID as text</summary>
    public static string Id(byte[] guid) => new Guid(guid).ToString();

    /// <summary>and as an LDAP filter wants them, \xx for each byte</summary>
    public static string Filter(string id) =>
        string.Concat(Guid.Parse(id).ToByteArray().Select(part => $@"\{part.ToString("x2", CultureInfo.InvariantCulture)}"));

    private static long TotalVersions(SyncSeen seen) =>
        seen.Attrs.Values.Sum(attribute => (long) attribute.Version) + seen.Values.Values.Sum(value => (long) value.Version);

    // a computer changes its own password every 30 days
    private static bool IsWorthShowing(string attribute, string kind) =>
        !Noise.Contains(attribute) && !(kind == "computer" && AttributeNames.Passwords.Contains(attribute));

    private static IEnumerable<T> NewestOf<T>(IEnumerable<T> all, Func<T, string> key) where T : ISyncVersion =>
        all.GroupBy(key, StringComparer.OrdinalIgnoreCase).Select(same => same.MaxBy(one => (one.Version, one.At))!);

    private static string PlaceOn(
        string dc,
        string? on,
        IReadOnlyDictionary<string, SyncSeen?> byDc,
        List<AttrMeta> attributes,
        List<ValueMeta> values)
    {
        if (!byDc.TryGetValue(dc, out var seen))
        {
            return Unknown;
        }

        var has = seen is not null
            && attributes.All(newest => seen.Attrs.TryGetValue(newest.Name, out var own) && own.Version >= newest.Version)
            && values.All(newest => seen.Values.TryGetValue(newest.Key, out var own) && own.Version >= newest.Version);
        if (!has)
        {
            return Pending;
        }

        return string.Equals(dc, on, StringComparison.OrdinalIgnoreCase) ? Origin : Ok;
    }

    private static string NameOf(LdapRow row, string kind)
    {
        var name = kind == "user" ? row.Text("displayName") ?? row.Text("cn") : row.Text("cn") ?? row.Text("name");
        return name ?? Ldap.Name(row.Dn);
    }

    // a computer is a user too in AD, so the order matters
    private static string Kind(IEnumerable<string> classes)
    {
        var own = classes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] kinds = ["computer", "group", "contact", "user"];
        return kinds.FirstOrDefault(own.Contains) ?? (own.Contains("organizationalUnit") ? "ou" : "other");
    }

    private static int ToNumber(string? text) => int.TryParse(text, out var number) ? number : 0;

    private static DateTime ToTime(string? text)
    {
        const DateTimeStyles utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, utc, out var time) ? time : DateTime.MinValue;
    }

    // thousands of these come back, a real xml parser takes forever
    private static string? Tag(string xml, string tag)
    {
        var start = xml.IndexOf($"<{tag}>", StringComparison.Ordinal);
        var end = start < 0 ? -1 : xml.IndexOf("</", start, StringComparison.Ordinal);
        return end < 0 ? null : WebUtility.HtmlDecode(xml[(start + tag.Length + 2)..end]);
    }

    [GeneratedRegex(@"^CN=NTDS Settings[^,]*,CN=([^,]+),", RegexOptions.IgnoreCase)]
    private static partial Regex NtdsSettings();
}
