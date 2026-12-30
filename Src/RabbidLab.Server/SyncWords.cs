namespace RabbidLab.Server;

/// <summary>what happened to one object, before it's put in words</summary>
internal sealed record SyncDelta(
    string Kind,
    bool IsNew,
    IReadOnlyList<string> Attributes,
    IReadOnlyList<ValueMeta> Members,
    LdapRow Row,
    string BaseDn);

/// <summary>says a change in a few words, and each part of it. Only new values, AD doesn't keep the old ones</summary>
internal static class SyncWords
{
    private const int LongestValue = 80;
    private const int MostValues = 3;
    private const int MostMembers = 5;
    private const int MostWords = 3;

    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["displayName"] = "Display name",
        ["givenName"] = "First name",
        ["sn"] = "Last name",
        ["title"] = "Title",
        ["department"] = "Department",
        ["company"] = "Company",
        ["manager"] = "Manager",
        ["telephoneNumber"] = "Phone",
        ["mobile"] = "Mobile",
        ["mail"] = "Email",
        ["physicalDeliveryOfficeName"] = "Office",
        ["description"] = "Description",
        ["userPrincipalName"] = "Sign-in name",
        ["sAMAccountName"] = "Username",
        ["accountExpires"] = "Account expires",
        ["member"] = "Members",
        ["info"] = "Notes",
        ["homeDirectory"] = "Home folder",
        ["profilePath"] = "Profile",
        ["scriptPath"] = "Logon script",
        ["logonHours"] = "Logon hours",
        ["userWorkstations"] = "Log on to",
        ["managedBy"] = "Managed by",
        ["groupType"] = "Group type",
        ["dNSHostName"] = "DNS name",
        ["operatingSystem"] = "Windows",
        ["servicePrincipalName"] = "Service names",
        ["gPLink"] = "Linked GPOs",
    };

    public static string Kind(string kind) => kind switch
    {
        "user" => "User",
        "group" => "Group",
        "computer" => "Computer",
        "contact" => "Contact",
        "ou" => "OU",
        _ => "Object",
    };

    public static (string What, List<string> Details) Describe(SyncDelta delta)
    {
        if (delta.IsNew)
        {
            return ($"New {Kind(delta.Kind).ToLowerInvariant()}", DescribeNew(delta));
        }

        var parts = new List<(string Word, string Detail)>();
        if (delta.Attributes.Any(AttributeNames.Passwords.Contains))
        {
            parts.Add(("Password changed", "Password: changed"));
        }

        parts.AddRange(delta.Attributes
            .Where(name => !AttributeNames.Passwords.Contains(name))
            .Select(name => DescribeAttribute(name, delta)));
        var words = parts.Select(part => part.Word).ToList();
        var details = parts.Select(part => part.Detail).ToList();
        if (delta.Members.Count > 0)
        {
            words.Add(MembersWord(delta.Members));
            details.AddRange(DescribeMembers(delta.Members));
        }

        return (Joined(words), details);
    }

    private static List<string> DescribeNew(SyncDelta delta)
    {
        string[] shown = ["title", "department", "mail"];
        return
        [
            $"Where: {Place(Ldap.Parent(delta.Row.Dn), delta.BaseDn)}",
            .. shown
                .Where(name => delta.Row.Text(name) is { Length: > 0 })
                .Select(name => $"{Labels[name]}: {delta.Row.Text(name)}"),
        ];
    }

    private static (string Word, string Detail) DescribeAttribute(string name, SyncDelta delta)
    {
        var row = delta.Row;
        switch (name.ToLowerInvariant())
        {
            case "useraccountcontrol":
                var isDisabled = ((row.Number("userAccountControl") ?? 0) & AccountFlags.Disabled) != 0;
                return isDisabled ? ("Disabled", "Account: disabled") : ("Enabled", "Account: enabled");
            case "lockouttime":
                var isLocked = (row.Number("lockoutTime") ?? 0) != 0;
                return isLocked ? ("Locked out", "Locked out: yes") : ("Unlocked", "Locked out: no");
            case "name":
                return ("Renamed or moved", $"Now: {Place(row.Dn, delta.BaseDn)}");
            default:
                var label = Labels.GetValueOrDefault(name, name);
                var value = string.Join(", ", row.Texts(name).Take(MostValues).Select(ShortName));
                return (label, value.Length > 0 ? $"{label}: {Cut(value)}" : $"{label}: cleared");
        }
    }

    private static string ShortName(string value) =>
        value.StartsWith("CN=", StringComparison.OrdinalIgnoreCase) ? Ldap.Name(value) : value;

    private static string MembersWord(IReadOnlyList<ValueMeta> members)
    {
        var removed = members.Count(member => member.Deleted);
        if (removed == 0)
        {
            return $"{Members(members.Count)} added";
        }

        return removed == members.Count ? $"{Members(removed)} removed" : "Members changed";
    }

    private static string Members(int count) => count == 1 ? "Member" : $"{count} members";

    private static IEnumerable<string> DescribeMembers(IReadOnlyList<ValueMeta> members)
    {
        var added = members.Where(member => !member.Deleted).Take(MostMembers).Select(member => $"Added {Ldap.Name(member.Value)}");
        var removed = members.Where(member => member.Deleted).Take(MostMembers).Select(member => $"Removed {Ldap.Name(member.Value)}");
        IEnumerable<string> total = members.Count > MostMembers * 2 ? [$"{members.Count} member changes in all"] : [];
        return [.. added, .. removed, .. total];
    }

    private static string Joined(List<string> words)
    {
        if (words.Count == 0)
        {
            return "Changed";
        }

        if (words.Count > MostWords)
        {
            return $"{words.Count} things changed";
        }

        return PlainText.Listed([.. words.SkipLast(1), words.Count > 1 ? words[^1].ToLowerInvariant() : words[^1]]);
    }

    private static string Place(string dn, string baseDn)
    {
        var path = Ldap.Path(dn, baseDn);
        return path.Length == 0 ? "the domain" : path.Replace(" / ", " › ", StringComparison.Ordinal);
    }

    private static string Cut(string text) => text.Length <= LongestValue ? text : $"{text[..(LongestValue - 1)]}…";
}
