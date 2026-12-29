using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>what the AD schema says an attribute can hold</summary>
internal sealed partial record AttributeSchema(string Syntax, bool IsSingle)
{
    // renaming or moving is the only way to change these
    private static readonly HashSet<string> Naming = new(StringComparer.OrdinalIgnoreCase)
    {
        "objectClass",
        "objectCategory",
        "distinguishedName",
        "name",
        "cn",
        "ou",
    };

    // the schema is the same all over the forest and hardly ever changes
    private static readonly ConcurrentDictionary<string, AttributeSchema> Known = new(StringComparer.OrdinalIgnoreCase);

    public bool IsText => Syntax is "2.5.5.3" or "2.5.5.4" or "2.5.5.5" or "2.5.5.12";

    public bool IsNumericText => Syntax == "2.5.5.6";

    public bool IsBoolean => Syntax == "2.5.5.8";

    public bool IsInteger => Syntax == "2.5.5.9";

    public bool IsTime => Syntax == "2.5.5.11";

    public bool IsLargeInteger => Syntax == "2.5.5.16";

    private bool IsReference => Syntax is "2.5.5.1" or "2.5.5.2";

    /// <summary>something a person can type in a box</summary>
    private bool IsTypeable => IsText || IsNumericText || IsBoolean || IsInteger || IsTime || IsLargeInteger || IsReference;

    public string TypeName => Syntax switch
    {
        "2.5.5.1" => "Distinguished name",
        "2.5.5.2" => "Object identifier",
        "2.5.5.3" or "2.5.5.4" or "2.5.5.5" or "2.5.5.12" => "String",
        "2.5.5.6" => "Numeric string",
        "2.5.5.7" or "2.5.5.14" => "Distinguished name with data",
        "2.5.5.8" => "Boolean",
        "2.5.5.9" => "Integer",
        "2.5.5.10" => "Octet string",
        "2.5.5.11" => "Date and time",
        "2.5.5.13" => "Presentation address",
        "2.5.5.15" => "Security descriptor",
        "2.5.5.16" => "Large integer",
        "2.5.5.17" => "SID",
        _ => "",
    };

    /// <summary>null until Load has seen it, or when there's no such attribute</summary>
    public static AttributeSchema? Get(string name) => Known.GetValueOrDefault(name);

    public static bool IsName(string name) => NameShape().IsMatch(name);

    public static bool IsNaming(string name) => Naming.Contains(name);

    public static bool CanEdit(string name) =>
        Get(name) is { IsTypeable: true } && !IsNaming(name) && !AttributeNames.Secrets.Contains(name);

    /// <summary>only asks for the ones it hasn't seen</summary>
    public static async Task Load(ILdap ldap, IEnumerable<string> names, CancellationToken stop)
    {
        var missing = names
            .Where(name => IsName(name) && !Known.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var root = await ldap.Read("", ["schemaNamingContext"], stop);
        if (root?.Text("schemaNamingContext") is not { } schemaDn)
        {
            return;
        }

        foreach (var batch in missing.Chunk(80))
        {
            var anyName = string.Concat(batch.Select(name => $"(lDAPDisplayName={name})"));
            var rows = await ldap.Find(
                schemaDn,
                $"(&(objectClass=attributeSchema)(|{anyName}))",
                true,
                ["lDAPDisplayName", "attributeSyntax", "isSingleValued"],
                Ldap.PageSize,
                stop);
            foreach (var row in rows)
            {
                Remember(row);
            }
        }
    }

    private static void Remember(LdapRow row)
    {
        if (row.Text("lDAPDisplayName") is { } name && row.Text("attributeSyntax") is { } syntax)
        {
            var isSingle = string.Equals(row.Text("isSingleValued"), "TRUE", StringComparison.OrdinalIgnoreCase);
            Known[name] = new AttributeSchema(syntax, isSingle);
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9-]{0,127}$")]
    private static partial Regex NameShape();
}
