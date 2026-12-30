using System.Text.RegularExpressions;
using RabbidLab.Server;

namespace RabbidLab.Tests;

/// <summary>a fake domain where writes change what is read, with a recycle bin</summary>
public sealed partial class LiveLdap(FakeLdap ad) : ILdap
{
    private const string Bin = "CN=Deleted Objects,DC=contoso,DC=com";

    public string BaseDn => ad.BaseDn;

    public bool Encrypted => ad.Encrypted;

    public async Task<ILdap?> Open(string domain, string host, string username, string password, CancellationToken stop) =>
        await ad.Open(domain, host, username, password, stop) is null ? null : this;

    [GeneratedRegex(@"\(objectGUID=((?:\\[0-9a-fA-F]{2}){16})\)")]
    private static partial Regex GuidShape();

    private static byte[]? GuidIn(string filter)
    {
        if (GuidShape().Match(filter) is not { Success: true } match)
        {
            return null;
        }

        var bytes = match.Groups[1].Value.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return [.. bytes.Select(hex => Convert.ToByte(hex, 16))];
    }

    private static List<LdapRow> WithGuid(List<FakeLdap.Item> rows, byte[] guid) =>
        [.. rows.Where(row => GuidOf(row) is { } bytes && bytes.SequenceEqual(guid)).Take(1).Select(Copy)];

    private static byte[]? GuidOf(FakeLdap.Item row) => row.Values.GetValueOrDefault("objectGUID")?.FirstOrDefault() as byte[];

    // a row read before a change keeps its values, so every result is a copy
    public async Task<List<LdapRow>> Find(
        string root,
        string filter,
        bool subtree,
        string[] attributes,
        int limit,
        CancellationToken stop) =>
        GuidIn(filter) is { } guid
            ? WithGuid(ad.Rows, guid)
            : Copies(await ad.Find(root, filter, subtree, attributes, limit, stop), ad.Rows);

    public async Task<List<LdapRow>> FindDeleted(
        string root,
        string filter,
        bool subtree,
        string[] attributes,
        int limit,
        CancellationToken stop) =>
        GuidIn(filter) is { } guid
            ? WithGuid(ad.Deleted, guid)
            : Copies(await ad.FindDeleted(root, filter, subtree, attributes, limit, stop), ad.Deleted);

    private static List<LdapRow> Copies(List<LdapRow> found, List<FakeLdap.Item> rows) =>
        [.. found.Select(row => Copy(rows.First(item => Same(item.Dn, row.Dn))))];

    private static LdapRow Copy(FakeLdap.Item item) => new(item.Dn, new(item.Values, StringComparer.OrdinalIgnoreCase));

    public Task<List<LdapRow>> FindChildren(string dn, string[] attributes, int limit, CancellationToken stop) =>
        ad.FindChildren(dn, attributes, limit, stop);

    public Task Add(string dn, IReadOnlyDictionary<string, object[]> attributes, CancellationToken stop) => ad.Add(dn, attributes, stop);

    public async Task Modify(string dn, IReadOnlyList<LdapMod> changes, CancellationToken stop)
    {
        await ad.Modify(dn, changes, stop);
        if (Row(dn) is not { } row)
        {
            return;
        }

        foreach (var change in changes)
        {
            SetValues(row, change.Attribute, ValuesAfter(change, row.Values.GetValueOrDefault(change.Attribute) ?? []));
            if (Same(change.Attribute, "member"))
            {
                ChangeMemberOf(dn, change);
            }
        }
    }

    private FakeLdap.Item? Row(string dn) => ad.Rows.FirstOrDefault(row => Same(row.Dn, dn));

    private static object[] ValuesAfter(LdapMod change, object[] before) => change.Change switch
    {
        LdapChange.Replace => change.Values,
        LdapChange.Add => [.. before, .. change.Values],
        _ when change.Values.Length == 0 => [],
        _ => [.. before.Where(value => !change.Values.Any(gone => IsSameValue(gone, value)))],
    };

    private static bool IsSameValue(object one, object other) =>
        one is string text && other is string otherText ? Same(text, otherText) : Equals(one, other);

    private static void SetValues(FakeLdap.Item row, string attribute, object[] values)
    {
        if (values.Length == 0)
        {
            row.Values.Remove(attribute);
        }
        else
        {
            row.Values[attribute] = values;
        }
    }

    private void ChangeMemberOf(string group, LdapMod change)
    {
        foreach (var member in change.Values.OfType<string>().Select(Row).OfType<FakeLdap.Item>())
        {
            var groups = (member.Values.GetValueOrDefault("memberOf") ?? []).OfType<string>().Where(dn => !Same(dn, group)).ToList();
            if (change.Change == LdapChange.Add)
            {
                groups.Add(group);
            }

            member.Values["memberOf"] = [.. groups];
        }
    }

    public async Task Delete(string dn, CancellationToken stop)
    {
        var row = Row(dn);
        await ad.Delete(dn, stop);
        if (row is null || GuidOf(row) is not { } guid)
        {
            return;
        }

        var values = new Dictionary<string, object[]>(row.Values, StringComparer.OrdinalIgnoreCase)
        {
            ["isDeleted"] = ["TRUE"],
            ["msDS-LastKnownRDN"] = [Ldap.Name(dn)],
            ["lastKnownParent"] = [Ldap.Parent(dn)],
        };
        ad.Deleted.Add(new FakeLdap.Item($@"CN={Ldap.Name(dn)}\0ADEL:{new Guid(guid)},{Bin}", values));
    }

    public Task WriteDacl(string dn, byte[] descriptor, CancellationToken stop) => ad.WriteDacl(dn, descriptor, stop);

    public async Task Rename(string dn, string rdn, string parent, CancellationToken stop)
    {
        await ad.Rename(dn, rdn, parent, stop);
        var to = $"{rdn},{parent}";
        foreach (var row in ad.Rows)
        {
            foreach (var attribute in new[] { "member", "memberOf" }.Where(row.Values.ContainsKey))
            {
                row.Values[attribute] = [.. row.Values[attribute].Select(value => value is string old && Same(old, dn) ? to : value)];
            }
        }
    }

    public async Task Restore(string dn, string newDn, CancellationToken stop)
    {
        await ad.Restore(dn, newDn, stop);
        if (ad.Deleted.FirstOrDefault(item => Same(item.Dn, dn)) is { } row)
        {
            ad.Deleted.Remove(row);
            var values = new Dictionary<string, object[]>(row.Values, StringComparer.OrdinalIgnoreCase);
            foreach (var attribute in new[] { "isDeleted", "msDS-LastKnownRDN", "lastKnownParent" })
            {
                values.Remove(attribute);
            }

            ad.Rows.Add(new FakeLdap.Item(newDn, values));
        }
    }

    public Task<Dictionary<string, byte[][]>?> ReadAll(string dn, CancellationToken stop) => ad.ReadAll(dn, stop);

    public Task<string?> WhoAmI(CancellationToken stop) => ad.WhoAmI(stop);

    public void Dispose()
    {
        // the one connection is handed out again
    }

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
