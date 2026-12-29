using System.Text;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    private const string ObjectGone = "The object no longer exists in Active Directory.";

    public async Task<AdObject> Attributes(string dn, CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var target = CheckDomain(dn, ad.BaseDn);
        CheckReach(target);
        return await ReadAttributes(ad, target);
    }

    // everything it could have, set or not
    private static async Task<AdObject> ReadAttributes(AdSession ad, string dn)
    {
        var all = await ad.Connection.ReadAll(dn, ad.Stop) ?? throw new ToolProblem(ObjectGone, StatusCodes.Status404NotFound);
        var values = new Dictionary<string, byte[][]>(all, StringComparer.OrdinalIgnoreCase);
        var row = await ad.Read(dn, "allowedAttributes", "allowedAttributesEffective");
        var allowed = row?.Texts("allowedAttributes").ToList() ?? [];
        var writable = new HashSet<string>(row?.Texts("allowedAttributesEffective") ?? [], StringComparer.OrdinalIgnoreCase);
        await AttributeSchema.Load(ad.Connection, values.Keys.Concat(allowed), ad.Stop);

        var locked = WhyLocked(ad, dn);
        var set = values.Select(pair => ToAttribute(pair.Key, pair.Value, WhyReadOnly(pair.Key, locked, writable)));
        var unset = allowed
            .Where(name => !values.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => ToUnsetAttribute(name, WhyReadOnly(name, locked, writable)));
        var kind = KindOf(values.TryGetValue("objectClass", out var classes) ? [.. classes.Select(Encoding.UTF8.GetString)] : []);
        return new AdObject(
            dn,
            Ldap.Name(dn),
            kind == "container" ? "other" : kind,
            [.. set.Concat(unset).OrderBy(attribute => attribute.Name, StringComparer.OrdinalIgnoreCase)]);
    }

    // the page greys out Edit and shows this
    private static string? WhyLocked(AdSession ad, string dn)
    {
        if (!Ldap.Under(dn, ad.Scope))
        {
            return "This object is outside the service account's scope.";
        }

        // being allowed to look here doesn't mean being allowed to edit here
        var caller = Caller.Current;
        var reach = caller?.Roles.Reach(caller.Who, Permissions.AdAttributes);
        return reach is null || reach.Any(ou => Ldap.Under(dn, ou)) ? null : "Your roles do not allow editing attributes here.";
    }

    // null when it can be edited
    private static string? WhyReadOnly(string name, string? locked, HashSet<string> writable)
    {
        if (AttributeNames.Secrets.Contains(name))
        {
            return "Active Directory never returns this attribute's value.";
        }

        if (locked is not null)
        {
            return locked;
        }

        if (AttributeSchema.IsNaming(name))
        {
            return "Rename or move the object to change this attribute.";
        }

        if (!AttributeSchema.CanEdit(name))
        {
            return "This attribute type cannot be edited as text.";
        }

        if (writable.Count == 0)
        {
            return "The service account does not have write permission on this object.";
        }

        return writable.Contains(name) ? null : "The service account does not have write permission on this attribute.";
    }

    private static AdAttribute ToAttribute(string name, byte[][] values, string? why)
    {
        var schema = AttributeSchema.Get(name);
        var type = schema?.TypeName ?? "";
        if (AttributeNames.Secrets.Contains(name))
        {
            return new AdAttribute(name, ["(hidden)"], true, type, Why: why);
        }

        return new AdAttribute(
            name,
            [.. values.Select(value => AttributeValues.Show(name, value))],
            Hidden: false,
            type,
            Set: true,
            Editable: why is null,
            Single: schema?.IsSingle == true,
            Raw: why is null ? [.. values.Select(Encoding.UTF8.GetString)] : null,
            Why: why);
    }

    private static AdAttribute ToUnsetAttribute(string name, string? why)
    {
        var schema = AttributeSchema.Get(name);
        return new AdAttribute(
            name,
            [],
            Hidden: AttributeNames.Secrets.Contains(name),
            schema?.TypeName ?? "",
            Set: false,
            Editable: why is null,
            Single: schema?.IsSingle == true,
            Why: why);
    }

    public async Task<AdObject> SetAttribute(
        string dn,
        string name,
        List<string?> values,
        CancellationToken stop)
    {
        using var ad = await OpenSession(stop);
        var target = CheckDomain(dn, ad.BaseDn);
        CheckScope(ad, target);
        await CheckRank(ad, target);
        if (!AttributeSchema.IsName(name))
        {
            throw new ToolProblem("That is not a valid attribute name.");
        }

        // renaming an account to one an admin role lists would hand it that role
        if (name.Equals("sAMAccountName", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var value in values.Where(value => !string.IsNullOrWhiteSpace(value)))
            {
                CheckNotInRole(value!.Trim(), isGroup: null);
            }
        }

        var schema = await FindEditable(ad, name);
        var row = await ReadForEdit(ad, target, name);
        var cleaned = AttributeValues.Clean(name, schema, values);
        var before = row.Texts(name).ToList();

        // AD calls it an error to clear something that's empty already
        if (cleaned.Count > 0 || before.Count > 0)
        {
            await WriteAttribute(ad, target, name, cleaned);
            if (!IsSame(name, before, cleaned))
            {
                Note(row, KindOf(row), SetStep(name, name, before, cleaned));
            }
        }

        return await ReadAttributes(ad, target);
    }

    private static async Task<AttributeSchema> FindEditable(AdSession ad, string name)
    {
        await AttributeSchema.Load(ad.Connection, [name], ad.Stop);
        var schema = AttributeSchema.Get(name) ?? throw new ToolProblem($"The schema has no attribute named {name}.");
        return AttributeSchema.CanEdit(name)
            ? schema
            : throw new ToolProblem($"{name} cannot be edited here. Binary, secret and naming attributes are read-only.");
    }

    private static async Task<LdapRow> ReadForEdit(AdSession ad, string dn, string name)
    {
        string[] attributes = ["allowedAttributesEffective", "objectClass", "objectGUID", "displayName", "cn", name];
        var row = await ad.Read(dn, [.. attributes.Distinct(StringComparer.OrdinalIgnoreCase)])
            ?? throw new ToolProblem(ObjectGone, StatusCodes.Status404NotFound);
        return row.Texts("allowedAttributesEffective").Contains(name, StringComparer.OrdinalIgnoreCase)
            ? row
            : throw new ToolProblem(CannotWrite(ad, dn, name));
    }

    private static async Task WriteAttribute(AdSession ad, string dn, string name, List<string> values)
    {
        var change = values.Count == 0
            ? new LdapMod(LdapChange.Delete, name)
            : new LdapMod(LdapChange.Replace, name, [.. values]);
        try
        {
            await ad.Connection.Modify(dn, [change], ad.Stop);
        }
        catch (LdapRefused e)
        {
            throw new ToolProblem(e.Code == LdapRefused.InsufficientRights
                ? CannotWrite(ad, dn, name)
                : $"Active Directory rejected the change: {e.Message}.");
        }
    }

    private static string CannotWrite(AdSession ad, string dn, string name) =>
        $"Access denied. {ad.Account} does not have permission to change {name} on {Ldap.Name(dn)}.";
}
