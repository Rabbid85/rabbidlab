using System.Globalization;
using System.Text;
using static RabbidLab.Server.AccountFlags;

namespace RabbidLab.Server;

public sealed partial class DirectoryTools
{
    private static readonly (int Bit, string Name)[] EncryptionTypes =
    [
        (0x10, "AES256"),
        (0x8, "AES128"),
        (0x4, "RC4"),
        (0x2, "DES-MD5"),
        (0x1, "DES-CRC"),
    ];

    /// <summary>S-1-5-21-... by hand, SecurityIdentifier only works on Windows</summary>
    internal static string? SidText(byte[]? bytes)
    {
        if (bytes is not { Length: >= 8 } || bytes.Length < 8 + (bytes[1] * 4))
        {
            return null;
        }

        long authority = 0;
        for (var i = 2; i < 8; i++)
        {
            authority = (authority << 8) | bytes[i];
        }

        var text = new StringBuilder($"S-{bytes[0]}-{authority}");
        for (var i = 0; i < bytes[1]; i++)
        {
            text.Append('-').Append(BitConverter.ToUInt32(bytes, 8 + (i * 4)));
        }

        return text.ToString();
    }

    private static AdUser ToUser(AdSession ad, LdapRow row)
    {
        var flags = AccountFlagsOf(row);
        var username = UsernameOf(row);
        var neverExpires = (flags & DontExpire) != 0;
        return new AdUser(
            Username: username,
            Name: row.Text("displayName"),
            Upn: row.Text("userPrincipalName"),
            Email: row.Text("mail"),
            Title: row.Text("title"),
            Description: row.Text("description"),
            Dn: row.Dn,
            Where: ad.PathOf(Ldap.Parent(row.Dn)),
            Enabled: (flags & Disabled) == 0,
            Locked: IsLocked(row),
            NeverExpires: neverExpires,
            MustChange: row.Number("pwdLastSet") == 0,
            Protected: row.Number("adminCount") == 1,
            Service: IsServiceAccount(ad, row),
            System: IsSystemAccount(row, username),
            LastSignIn: ReadFileTime(row.Number("lastLogonTimestamp")),
            PasswordSet: ReadFileTime(row.Number("pwdLastSet")),
            Created: ReadTime(row.Text("whenCreated")),
            Groups: GroupsOf(row),
            Department: row.Text("department"),
            Manager: NameOf(row.Text("manager")),
            PasswordExpires: neverExpires ? null : ReadFileTime(row.Number("msDS-UserPasswordExpiryTimeComputed")),
            AccountExpires: ReadFileTime(row.Number("accountExpires")),
            ManagerDn: row.Text("manager"),
            First: row.Text("givenName"),
            Last: row.Text("sn"),
            Office: row.Text("physicalDeliveryOfficeName"),
            Phone: row.Text("telephoneNumber"),
            Company: row.Text("company"),
            Sensitive: (flags & NotDelegated) != 0,
            Smartcard: (flags & SmartcardRequired) != 0,
            Reversible: (flags & ReversiblePassword) != 0,
            DesOnly: (flags & DesKeysOnly) != 0,
            NoPreauth: (flags & NoPreauthNeeded) != 0,
            More: ToUserMore(row, flags));
    }

    private static AdUserMore ToUserMore(LdapRow row, int flags) => new(
        Initials: row.Text("initials"),
        Mobile: row.Text("mobile"),
        IpPhone: row.Text("ipPhone"),
        Fax: row.Text("facsimileTelephoneNumber"),
        Street: row.Text("streetAddress"),
        City: row.Text("l"),
        State: row.Text("st"),
        PostalCode: row.Text("postalCode"),
        Country: row.Text("co"),
        EmployeeId: row.Text("employeeID"),
        EmployeeNumber: row.Text("employeeNumber"),
        EmployeeType: row.Text("employeeType"),
        HomeFolder: row.Text("homeDirectory"),
        HomeDrive: row.Text("homeDrive"),
        ProfilePath: row.Text("profilePath"),
        LogonScript: row.Text("scriptPath"),
        WebPage: row.Text("wWWHomePage"),
        Notes: row.Text("info"),
        Changed: ReadTime(row.Text("whenChanged")),
        BadPasswords: (int?) row.Number("badPwdCount"),
        LastBadPassword: ReadFileTime(row.Number("badPasswordTime")),
        Logons: (int?) row.Number("logonCount"),
        Sid: SidText(row.Bytes("objectSid")),
        NoPasswordNeeded: (flags & PasswordNotRequired) != 0,
        Delegation: (flags & TrustedForDelegation) != 0,
        Aliases: AliasesOf(row),
        Custom: CustomAttributesOf(row));

    private static AdGroup ToGroup(AdSession ad, LdapRow row)
    {
        var type = row.Number("groupType") ?? 0;
        var (members, more) = row.Many("member");
        return new AdGroup(
            Dn: row.Dn,
            Name: CommonName(row),
            Description: row.Text("description"),
            Where: ad.PathOf(Ldap.Parent(row.Dn)),
            Scope: GroupScopeOf(type),
            Security: type < 0,
            Members: members,
            MoreMembers: more,
            Protected: row.Number("adminCount") == 1,
            System: row.Text("isCriticalSystemObject") == "TRUE" || (type & 1) != 0,
            Groups: GroupsOf(row),
            Email: row.Text("mail"),
            Notes: row.Text("info"),
            Username: row.Text("sAMAccountName"),
            ManagedBy: NameOf(row.Text("managedBy")),
            Created: ReadTime(row.Text("whenCreated")),
            Changed: ReadTime(row.Text("whenChanged")),
            Sid: SidText(row.Bytes("objectSid")));
    }

    private static AdComputer ToComputer(AdSession ad, LdapRow row)
    {
        var flags = AccountFlagsOf(row, "computer");
        return new AdComputer(
            Name: CommonName(row),
            Dn: row.Dn,
            Where: ad.PathOf(Ldap.Parent(row.Dn)),
            Host: row.Text("dNSHostName"),
            Os: row.Text("operatingSystem"),
            OsVersion: row.Text("operatingSystemVersion"),
            Description: row.Text("description"),
            Enabled: (flags & Disabled) == 0,
            Controller: (flags & DomainController) != 0,
            LastSignIn: ReadFileTime(row.Number("lastLogonTimestamp")),
            Created: ReadTime(row.Text("whenCreated")),
            Groups: GroupsOf(row),
            Location: row.Text("location"),
            Username: row.Text("sAMAccountName"),
            ServicePack: row.Text("operatingSystemServicePack"),
            Changed: ReadTime(row.Text("whenChanged")),
            PasswordSet: ReadFileTime(row.Number("pwdLastSet")),
            ManagedBy: NameOf(row.Text("managedBy")),
            Spns: row.Texts("servicePrincipalName").Count(),
            Sid: SidText(row.Bytes("objectSid")),
            LapsExpires: ReadFileTime(row.Number("msLAPS-PasswordExpirationTime") ?? row.Number("ms-Mcs-AdmPwdExpirationTime")),
            Delegation: (flags & TrustedForDelegation) != 0,
            Encryption: DescribeEncryption(row.Number("msDS-SupportedEncryptionTypes")));
    }

    internal static AdMember ToMember(LdapRow row, string baseDn)
    {
        var kind = KindOf(row) is var known and ("computer" or "group" or "user") ? known : "other";
        var username = row.Text("sAMAccountName");
        var name = kind == "user" ? row.Text("displayName") ?? row.Text("cn") : row.Text("cn");
        return new AdMember(
            row.Dn,
            name ?? Ldap.Name(row.Dn),
            kind,
            kind == "computer" ? username?.TrimEnd('$') : username,
            Ldap.Path(Ldap.Parent(row.Dn), baseDn));
    }

    // people first
    private static List<AdMember> ToMembers(IEnumerable<LdapRow> rows, string baseDn) =>
    [
        .. rows
            .Select(row => ToMember(row, baseDn))
            .OrderBy(member => member.Kind != "user")
            .ThenBy(member => member.Name, StringComparer.OrdinalIgnoreCase),
    ];

    private static AdGroupRef ToGroupRef(string dn) => new(dn, Ldap.Name(dn));

    private static List<AdGroupRef> GroupsOf(LdapRow row) =>
        [.. row.Texts("memberOf").Select(ToGroupRef).OrderBy(group => group.Name, StringComparer.OrdinalIgnoreCase)];

    private static string? NameOf(string? dn) => dn is null ? null : Ldap.Name(dn);

    private static string CommonName(LdapRow row) => row.Text("cn") ?? Ldap.Name(row.Dn);

    private static string UsernameOf(LdapRow row) => row.Text("sAMAccountName") ?? Ldap.Name(row.Dn);

    private static bool IsServiceAccount(AdSession ad, LdapRow row) =>
        string.Equals(UsernameOf(row), ad.Account, StringComparison.OrdinalIgnoreCase);

    // krbtgt, Guest, and the mailboxes Exchange makes for itself
    private static bool IsSystemAccount(LdapRow row, string username) =>
        row.Text("isCriticalSystemObject") == "TRUE"
        || username.StartsWith('$')
        || username.StartsWith("SM_", StringComparison.OrdinalIgnoreCase)
        || username.StartsWith("HealthMailbox", StringComparison.OrdinalIgnoreCase);

    // lockoutTime stays set after a lockout ran out, so ask the computed one first
    private static bool IsLocked(LdapRow row) =>
        row.Number("msDS-User-Account-Control-Computed") is { } computed
            ? (computed & LockedOut) != 0
            : (row.Number("lockoutTime") ?? 0) > 0;

    private static bool IsDisabled(LdapRow row) => ((row.Number("userAccountControl") ?? 0) & Disabled) != 0;

    private static bool IsDomainController(LdapRow row) => ((row.Number("userAccountControl") ?? 0) & DomainController) != 0;

    private static int AccountFlagsOf(LdapRow row, string kind = "user") =>
        (int) (row.Number("userAccountControl") ?? (kind == "computer" ? Workstation : NormalAccount));

    private static string GroupScopeOf(long type)
    {
        if ((type & 8) != 0)
        {
            return "Universal";
        }

        return (type & 4) != 0 ? "Domain local" : "Global";
    }

    // the main address is SMTP: in capitals, the others are smtp:
    private static List<string> AliasesOf(LdapRow row) =>
    [
        .. row.Texts("proxyAddresses")
            .Where(address => address.StartsWith("smtp:", StringComparison.Ordinal))
            .Select(address => address[5..])
            .Order(StringComparer.OrdinalIgnoreCase),
    ];

    private static Dictionary<string, string> CustomAttributesOf(LdapRow row)
    {
        var custom = new Dictionary<string, string>();
        for (var number = 1; number <= 15; number++)
        {
            if (row.Text($"extensionAttribute{number}") is { Length: > 0 } value)
            {
                custom[ToText(number)] = value;
            }
        }

        return custom;
    }

    private static string? DescribeEncryption(long? bits)
    {
        if (bits is null)
        {
            return null;
        }

        var names = EncryptionTypes.Where(type => (bits & type.Bit) != 0).Select(type => type.Name).ToList();
        return names.Count > 0 ? string.Join(", ", names) : "None";
    }

    // the last part of the SID, primaryGroupID has the same number
    private static long? Rid(LdapRow row) =>
        row.Bytes("objectSid") is { Length: >= 12 } sid ? BitConverter.ToUInt32(sid, sid.Length - 4) : null;

    private static string KindOf(LdapRow row) => KindOf([.. row.Texts("objectClass")]);

    // a computer is a user too in AD, so the order matters
    private static string KindOf(List<string> classes)
    {
        bool Is(string name) => classes.Contains(name, StringComparer.OrdinalIgnoreCase);

        if (Is("computer"))
        {
            return "computer";
        }

        if (Is("group"))
        {
            return "group";
        }

        if (Is("user"))
        {
            return "user";
        }

        if (Is("organizationalUnit"))
        {
            return "ou";
        }

        return Is("container") || Is("builtinDomain") || Is("lostAndFound") || Is("domainDNS") ? "container" : "other";
    }

    // 0 and the biggest number both mean never
    internal static DateTime? ReadFileTime(long? value) =>
        value is > 0 and < long.MaxValue ? DateTime.FromFileTimeUtc(value.Value) : null;

    internal static DateTime? ReadTime(string? value)
    {
        const DateTimeStyles Utc = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal;
        return DateTime.TryParseExact(value, "yyyyMMddHHmmss.0Z", CultureInfo.InvariantCulture, Utc, out var time) ? time : null;
    }

    private static string ToText(long number) => number.ToString(CultureInfo.InvariantCulture);
}
