using System.Globalization;

namespace RabbidLab.Server;

internal sealed record ChangeWords(string Label, List<string> Old, List<string> New);

/// <summary>what the audit calls things</summary>
public static class AuditWords
{
    public const string Hidden = "(hidden)";

    private const int LongestValue = 2000;

    private static readonly (int Bit, string Name)[] AccountFlagNames =
    [
        (AccountFlags.LockedOut, "locked out"),
        (AccountFlags.PasswordNotRequired, "password not required"),
        (AccountFlags.ReversiblePassword, "reversible password encryption"),
        (AccountFlags.DontExpire, "password never expires"),
        (AccountFlags.SmartcardRequired, "smart card required"),
        (AccountFlags.TrustedForDelegation, "trusted for delegation"),
        (AccountFlags.NotDelegated, "sensitive and cannot be delegated"),
        (AccountFlags.DesKeysOnly, "Kerberos DES encryption only"),
        (AccountFlags.NoPreauthNeeded, "Kerberos preauthentication not required"),
        (AccountFlags.TrustedToAuthenticate, "trusted to authenticate for delegation"),
    ];

    // same words as directory-users.js
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["displayName"] = "Display name",
        ["givenName"] = "First name",
        ["sn"] = "Last name",
        ["initials"] = "Initials",
        ["title"] = "Job title",
        ["department"] = "Department",
        ["company"] = "Company",
        ["manager"] = "Manager",
        ["telephoneNumber"] = "Phone",
        ["mobile"] = "Mobile",
        ["ipPhone"] = "IP phone",
        ["facsimileTelephoneNumber"] = "Fax",
        ["mail"] = "Email",
        ["proxyAddresses"] = "Email aliases",
        ["physicalDeliveryOfficeName"] = "Office",
        ["streetAddress"] = "Street",
        ["l"] = "City",
        ["st"] = "State or province",
        ["postalCode"] = "ZIP or postal code",
        ["co"] = "Country",
        ["c"] = "Country",
        ["countryCode"] = "Country",
        ["description"] = "Description",
        ["info"] = "Notes",
        ["userPrincipalName"] = "User principal name",
        ["sAMAccountName"] = "Pre-Windows 2000 logon name",
        ["userAccountControl"] = "Account",
        ["pwdLastSet"] = "Password last set",
        ["accountExpires"] = "Account expires",
        ["lockoutTime"] = "Locked out",
        ["employeeID"] = "Employee ID",
        ["employeeNumber"] = "Employee number",
        ["employeeType"] = "Employee type",
        ["homeDirectory"] = "Home folder",
        ["homeDrive"] = "Home drive",
        ["profilePath"] = "Profile path",
        ["scriptPath"] = "Logon script",
        ["wWWHomePage"] = "Web page",
        ["managedBy"] = "Managed by",
        ["groupType"] = "Group type",
        ["location"] = "Location",
        ["operatingSystem"] = "Operating system",
        ["operatingSystemVersion"] = "OS version",
        ["dNSHostName"] = "DNS host name",
        ["name"] = "Name",
        ["cn"] = "Name",
        ["ou"] = "Name",
        ["member"] = "Members",
        ["servicePrincipalName"] = "Service principal names",
        ["msDS-AllowedToDelegateTo"] = "Delegation targets",
        ["logonHours"] = "Logon hours",
        ["userWorkstations"] = "Log on to",
        ["nTSecurityDescriptor"] = "Permissions",
        ["gPLink"] = "Linked GPOs",
        ["gPOptions"] = "Block inheritance",
        ["isDeleted"] = "Deleted",
        ["primaryGroupID"] = "Primary group",
    };

    /// <summary>one value going in or out says so</summary>
    public static string Label(string attribute, List<string>? old, List<string>? now)
    {
        var hasOld = old is { Count: > 0 };
        var hasNew = now is { Count: > 0 };
        if (hasOld != hasNew && AuditEntries.Lists.TryGetValue(attribute, out var one))
        {
            return $"{one} {(hasNew ? "added" : "removed")}";
        }

        if (Labels.TryGetValue(attribute, out var label))
        {
            return label;
        }

        const string Custom = "extensionAttribute";
        var isCustom = attribute.StartsWith(Custom, StringComparison.OrdinalIgnoreCase);
        return isCustom && int.TryParse(attribute[Custom.Length..], out var number) ? $"Custom attribute {number}" : attribute;
    }

    internal static ChangeWords Describe(AuditEntry entry)
    {
        switch (entry.Attribute)
        {
            case AuditEntries.Whole:
                return DescribeObject(entry.What, PlaceOf(Ldap.Parent(entry.Dn)));

            case AuditEntries.Moved:
                return DescribeMove(entry.Old.FirstOrDefault() ?? "", entry.New.FirstOrDefault() ?? entry.Dn);

            default:
                List<string> old = [.. entry.Old.Select(value => Show(entry.Attribute, value))];
                List<string> now = [.. entry.New.Select(value => Show(entry.Attribute, value))];
                return new ChangeWords(Label(entry.Attribute, old, now), old, now);
        }
    }

    internal static ChangeWords DescribeObject(string what, string place) => what switch
    {
        "made" => new ChangeWords("Object", [], [$"Created in {place}"]),
        "deleted" => new ChangeWords("Object", [$"In {place}"], ["Deleted"]),
        _ => new ChangeWords("Object", ["Deleted"], [$"Restored to {place}"]),
    };

    private static ChangeWords DescribeMove(string from, string to)
    {
        var isMoved = !string.Equals(Ldap.Parent(from), Ldap.Parent(to), StringComparison.OrdinalIgnoreCase);
        if (!isMoved)
        {
            return new ChangeWords("Name", [Ldap.Name(from)], [Ldap.Name(to)]);
        }

        var isRenamed = !string.Equals(Ldap.Name(from), Ldap.Name(to), StringComparison.OrdinalIgnoreCase);
        return isRenamed
            ? new ChangeWords("Location", [PlaceOf(from)], [PlaceOf(to)])
            : new ChangeWords("Location", [PlaceOf(Ldap.Parent(from))], [PlaceOf(Ldap.Parent(to))]);
    }

    /// <summary>one value the way somebody would say it</summary>
    public static string Show(string attribute, string value)
    {
        if (AttributeNames.Secrets.Contains(attribute))
        {
            return Hidden;
        }

        var text = value.Trim();
        if (attribute.Equals("userAccountControl", StringComparison.OrdinalIgnoreCase) && int.TryParse(text, out var flags))
        {
            return ShowAccount(flags);
        }

        if (attribute.Equals("groupType", StringComparison.OrdinalIgnoreCase) && int.TryParse(text, out var type))
        {
            return ShowGroupType(type);
        }

        if (AttributeNames.FileTimes.Contains(attribute) && long.TryParse(text, out var fileTime))
        {
            return ShowFileTime(attribute, fileTime);
        }

        if (DirectoryTools.ReadTime(text) is { } time)
        {
            return ShowTime(time);
        }

        if (IsDn(text))
        {
            return Ldap.Name(text);
        }

        return text.Length > LongestValue ? text[..LongestValue] + "…" : text;
    }

    private static string ShowAccount(int flags)
    {
        var state = (flags & AccountFlags.Disabled) != 0 ? "Disabled" : "Enabled";
        var options = AccountFlagNames.Where(flag => (flags & flag.Bit) != 0).Select(flag => flag.Name);
        return string.Join(", ", options.Prepend(state));
    }

    private static string ShowGroupType(int type)
    {
        // the security bit is the sign bit
        var kind = type < 0 ? "Security" : "Distribution";
        var scope = (type & 0xF) switch
        {
            1 => "Builtin",
            2 => "Global",
            4 => "Domain local",
            8 => "Universal",
            _ => null,
        };
        return scope is null ? kind : $"{kind}, {scope}";
    }

    private static string ShowFileTime(string attribute, long fileTime)
    {
        if (fileTime == 0 && attribute.Equals("pwdLastSet", StringComparison.OrdinalIgnoreCase))
        {
            return "Must change password at next sign-in";
        }

        if (fileTime == 0 && attribute.Equals("lockoutTime", StringComparison.OrdinalIgnoreCase))
        {
            return "Not locked out";
        }

        if (fileTime is 0 or long.MaxValue)
        {
            return "Never";
        }

        var isDate = fileTime > 0 && fileTime < DateTime.MaxValue.ToFileTimeUtc();
        return isDate
            ? ShowTime(DateTime.FromFileTimeUtc(fileTime))
            : fileTime.ToString(CultureInfo.InvariantCulture);
    }

    private static string ShowTime(DateTime time) => $"{time:yyyy-MM-dd HH:mm} UTC";

    private static bool IsDn(string text) =>
        (text.StartsWith("CN=", StringComparison.OrdinalIgnoreCase) || text.StartsWith("OU=", StringComparison.OrdinalIgnoreCase))
        && text.Contains(",DC=", StringComparison.OrdinalIgnoreCase);

    /// <summary>Staff / Sales, or the domain's name at the top</summary>
    internal static string PlaceOf(string dn) => Ldap.Path(dn, BaseDnOf(dn)) is { Length: > 0 } path ? path : DomainOf(dn);

    /// <summary>the place it sits in, empty right under the domain</summary>
    internal static string WhereIs(string dn) => Ldap.Path(Ldap.Parent(dn), BaseDnOf(dn));

    internal static string DomainOf(string dn) => string.Join('.', DomainParts(dn).Select(part => part["DC=".Length..]));

    private static string BaseDnOf(string dn) => string.Join(',', DomainParts(dn));

    private static IEnumerable<string> DomainParts(string dn) =>
        Ldap.Split(dn).Where(part => part.StartsWith("DC=", StringComparison.OrdinalIgnoreCase));
}
