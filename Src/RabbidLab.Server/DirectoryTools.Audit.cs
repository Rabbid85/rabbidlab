using System.Globalization;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    private const string AuditKinds =
        "(|(&(objectCategory=person)(objectClass=user))(objectCategory=group)"
        + "(objectCategory=computer)(objectClass=organizationalUnit))";

    private const int DeletedListed = 500;

    // the ones worth showing a value for, nothing big and nothing secret
    private static readonly HashSet<string> AuditedValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "displayName",
        "givenName",
        "sn",
        "initials",
        "title",
        "department",
        "company",
        "manager",
        "telephoneNumber",
        "mobile",
        "ipPhone",
        "facsimileTelephoneNumber",
        "mail",
        "proxyAddresses",
        "physicalDeliveryOfficeName",
        "streetAddress",
        "l",
        "st",
        "postalCode",
        "co",
        "description",
        "info",
        "userPrincipalName",
        "sAMAccountName",
        "userAccountControl",
        "pwdLastSet",
        "accountExpires",
        "lockoutTime",
        "employeeID",
        "employeeNumber",
        "employeeType",
        "homeDirectory",
        "homeDrive",
        "profilePath",
        "scriptPath",
        "wWWHomePage",
        "managedBy",
        "groupType",
        "location",
        "operatingSystem",
        "operatingSystemVersion",
        "dNSHostName",
        "name",
        "extensionAttribute1",
        "extensionAttribute2",
        "extensionAttribute3",
        "extensionAttribute4",
        "extensionAttribute5",
        "extensionAttribute6",
        "extensionAttribute7",
        "extensionAttribute8",
        "extensionAttribute9",
        "extensionAttribute10",
        "extensionAttribute11",
        "extensionAttribute12",
        "extensionAttribute13",
        "extensionAttribute14",
        "extensionAttribute15",
    };

    private static readonly string[] AuditAttributes =
    [
        "objectClass",
        "objectGUID",
        "cn",
        "ou",
        "whenChanged",
        "whenCreated",
        "msDS-ReplAttributeMetaData",
        "msDS-ReplValueMetaData",
        .. AuditedValues,
    ];

    public async Task<(List<AdChange> Changes, bool More)> Changes(int days, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var since = DaysAgo(days);
        var rows = await ad.FindAll($"(&(whenChanged>={ToStamp(since)}){AuditKinds})", AuditAttributes);
        var changes = rows
            .Where(row => !IsInDnsPartition(row.Dn))
            .Select(row => ToChange(row, since, ad.BaseDn))
            .OfType<AdChange>();
        var (deleted, moreDeleted) = await FindDeletions(ad, since);
        return ([.. changes.Concat(deleted).OrderByDescending(change => change.At)], rows.Count >= Limit || moreDeleted);
    }

    private static DateTime DaysAgo(int days) => DateTime.UtcNow.AddDays(-Math.Clamp(days, 1, 366));

    /// <summary>a time the way an LDAP filter wants it</summary>
    internal static string ToStamp(DateTime time) => time.ToString("yyyyMMddHHmmss.0Z", CultureInfo.InvariantCulture);

    private static async Task<(List<AdChange> Deleted, bool More)> FindDeletions(AdSession ad, DateTime since)
    {
        try
        {
            var rows = await ad.Connection.FindDeleted(
                ad.BaseDn,
                $"(&(isDeleted=TRUE)(whenChanged>={ToStamp(since)}){DeletedKinds})",
                true,
                ["objectClass", "objectGUID", "msDS-LastKnownRDN", "lastKnownParent", "whenChanged"],
                DeletedListed,
                ad.Stop);
            var deleted = rows.Where(row => !IsDeletedObjects(row.Dn) && !IsInDnsPartition(row.Dn)).Select(row => ToDeletion(ad, row));
            return ([.. deleted], rows.Count >= DeletedListed);
        }
        catch (LdapRefused)
        {
            // only domain admins may look in there by default, so do without
            return ([], false);
        }
    }

    private static AdChange ToDeletion(AdSession ad, LdapRow row) =>
        new(
            row.Dn,
            row.Text("msDS-LastKnownRDN") ?? NameOfDeleted(row.Dn),
            KindOf(row),
            row.Text("lastKnownParent") is { } parent ? ad.PathOf(parent) : "",
            ReadTime(row.Text("whenChanged")) ?? DateTime.UtcNow,
            "deleted",
            [],
            GuidOf(row));

    public async Task<AdChange?> ChangesOf(string dn, int days, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var target = CheckDomain(dn, ad.BaseDn);
        CheckReach(target);
        var row = await ad.Read(target, AuditAttributes);
        return row is null ? null : ToChange(row, DaysAgo(days), ad.BaseDn);
    }

    // null when all it did was sign in
    private static AdChange? ToChange(LdapRow row, DateTime since, string baseDn)
    {
        var kind = KindOf(row);
        var changed = ReadTime(row.Text("whenChanged")) ?? DateTime.UtcNow;
        var created = ReadTime(row.Text("whenCreated"));
        var isNew = created >= since;
        var all = row
            .TextsInRanges("msDS-ReplAttributeMetaData")
            .Select(SyncCompare.Attribute)
            .Where(change => change.Name.Length > 0 && change.At >= since)
            .ToList();
        var worthShowing = DropNoise(all, kind);
        var members = row
            .TextsInRanges("msDS-ReplValueMetaData")
            .Select(SyncCompare.Value)
            .Where(change => change.At >= since && IsMember(change.Name))
            .ToList();
        if (all.Count > 0 && worthShowing.Count == 0 && members.Count == 0 && !isNew)
        {
            return null;
        }

        var what = WhatHappened(isNew, worthShowing);
        var attributes = what == "changed" ? ToAttributeChanges(row, worthShowing, members) : [];

        // some old groups change without saying who came or went
        if (what == "changed" && attributes.Count == 0 && kind == "group")
        {
            attributes.Add(new AdAttributeChange("member", changed, null, null));
        }

        return new AdChange(
            row.Dn,
            NameOfChanged(row, kind),
            kind,
            Ldap.Path(Ldap.Parent(row.Dn), baseDn),
            created is { } at && isNew ? at : changed,
            what,
            attributes,
            GuidOf(row));
    }

    private static bool IsMember(string attribute) => attribute.Equals("member", StringComparison.OrdinalIgnoreCase);

    private static List<AttrMeta> DropNoise(List<AttrMeta> changes, string kind)
    {
        // computers change their own password every 30 days, nobody cares
        var isComputer = kind == "computer";
        return
        [
            .. changes
                .Where(change => !AttributeNames.Noise.Contains(change.Name) && !IsMember(change.Name))
                .Where(change => !isComputer || !AttributeNames.Passwords.Contains(change.Name))
                .Select(change => AttributeNames.Passwords.Contains(change.Name) ? change with { Name = "pwdLastSet" } : change)
                .GroupBy(change => change.Name, StringComparer.OrdinalIgnoreCase)
                .Select(same => same.MaxBy(change => change.At)!),
        ];
    }

    private static string WhatHappened(bool isNew, List<AttrMeta> changes)
    {
        if (isNew)
        {
            return "made";
        }

        // isDeleted only gets touched on something alive when it came out of the bin
        var isRestored = changes.Any(change => change.Name.Equals("isDeleted", StringComparison.OrdinalIgnoreCase));
        return isRestored ? "restored" : "changed";
    }

    private static List<AdAttributeChange> ToAttributeChanges(LdapRow row, List<AttrMeta> changes, List<ValueMeta> members)
    {
        var attributes = changes.Select(change => new AdAttributeChange(
            change.Name,
            change.At,
            SyncCompare.Server(change.Dsa),
            AuditedValues.Contains(change.Name) ? [.. row.Texts(change.Name)] : null));

        // ten people added in one go is one change
        var membership = members
            .GroupBy(change => (change.At, change.Deleted, change.Dsa))
            .Select(together => new AdAttributeChange(
                "member",
                together.Key.At,
                SyncCompare.Server(together.Key.Dsa),
                [.. together.Select(change => change.Value)],
                together.Key.Deleted));
        return [.. attributes, .. membership];
    }

    private static string NameOfChanged(LdapRow row, string kind)
    {
        var name = kind == "user"
            ? row.Text("displayName") ?? row.Text("cn")
            : row.Text("cn") ?? row.Text("ou");
        return name ?? Ldap.Name(row.Dn);
    }

    private static string? GuidOf(LdapRow row) => row.Bytes("objectGUID") is { Length: 16 } guid ? SyncCompare.Id(guid) : null;

    /// <summary>DNS records live in the domain too and turn up in searches</summary>
    internal static bool IsInDnsPartition(string dn) =>
        dn.Contains(",DC=DomainDnsZones,", StringComparison.OrdinalIgnoreCase)
        || dn.Contains(",DC=ForestDnsZones,", StringComparison.OrdinalIgnoreCase);
}
