namespace RabbidLab.Server;

/// <summary>every security setting we check, in the order the page gets them</summary>
public static class DcSettingList
{
    private const string DcPolicy = "Default Domain Controllers Policy";
    private const string MemberPolicy = "A GPO linked to the servers' and PCs' OUs";
    private const string Policies = "Computer Configuration › Policies › ";
    private const string Templates = Policies + "Administrative Templates › ";
    private const string SecuritySettings = Policies + "Windows Settings › Security Settings › ";
    private const string SecurityOptions = SecuritySettings + "Local Policies › Security Options";

    private static readonly string[] Everywhere = ["dc", "server", "pc"];
    private static readonly string[] DcsOnly = ["dc"];
    private static readonly string[] Members = ["server", "pc"];

    public static readonly IReadOnlyList<DcSetting> All =
    [
        new()
        {
            Key = "smb",
            Name = "SMB signing",
            Severity = "High",
            Recommended = "Required",
            ReadFrom = "SMB negotiate response",
            Path = SecurityOptions,
            Policy = "Microsoft network server: Digitally sign communications (always)",
            SetTo = "Enabled",
            About = "Without SMB signing, SMB traffic to the computer can be relayed or changed, including Group Policy files from SYSVOL on a domain controller.",
            Kinds = Everywhere,
        },
        new()
        {
            Key = "smb1",
            Name = "SMBv1 server",
            Severity = "High",
            Recommended = "Disabled",
            ReadFrom = "SMB1 negotiate request",
            Path = Templates + "MS Security Guide",
            Policy = "Configure SMB v1 server",
            SetTo = "Disabled",
            About = "SMBv1 has no pre-authentication integrity and was used by WannaCry and NotPetya.",
            Kinds = Everywhere,
        },
        new()
        {
            Key = "ldapsign",
            Name = "LDAP server signing",
            Severity = "High",
            Recommended = "Require signing",
            ReadFrom = @"Registry: NTDS\Parameters\LDAPServerIntegrity",
            Gpo = DcPolicy,
            Path = SecurityOptions,
            Policy = "Domain controller: LDAP server signing requirements",
            SetTo = "Require signing",
            About = "Unsigned LDAP binds can be relayed to the domain controller.",
            Kinds = DcsOnly,
        },
        new()
        {
            Key = "cbt",
            Name = "LDAP channel binding",
            Severity = "High",
            Recommended = "Always",
            ReadFrom = @"Registry: NTDS\Parameters\LdapEnforceChannelBinding",
            Gpo = DcPolicy,
            Path = SecurityOptions,
            Policy = "Domain controller: LDAP server channel binding token requirements",
            SetTo = "Always",
            About = "Channel binding ties LDAPS sign-ins to their TLS session, which blocks relay over LDAPS.",
            Kinds = DcsOnly,
        },
        new()
        {
            Key = "ntlm",
            Name = "LAN Manager authentication level",
            Severity = "High",
            Recommended = "Level 5",
            ReadFrom = @"Registry: Lsa\LmCompatibilityLevel",
            Path = SecurityOptions,
            Policy = "Network security: LAN Manager authentication level",
            SetTo = "Send NTLMv2 response only. Refuse LM & NTLM",
            About = "Levels below 5 accept LM and NTLMv1 responses, which can be cracked offline.",
            Kinds = Everywhere,
        },
        new()
        {
            Key = "spool",
            Name = "Print Spooler service",
            Severity = "High",
            Recommended = "Disabled",
            ReadFrom = @"Registry: Services\Spooler\Start, and the spoolss pipe",
            Gpo = DcPolicy,
            Path = SecuritySettings + "System Services",
            Policy = "Print Spooler",
            SetTo = "Disabled",
            About = "A running Print Spooler on a domain controller allows forced authentication (PrinterBug) and was the target of PrintNightmare.",
            Kinds = DcsOnly,
        },
        new()
        {
            Key = "tls",
            Name = "TLS 1.0 and TLS 1.1",
            Severity = "Medium",
            Recommended = "Disabled",
            ReadFrom = @"Registry: SCHANNEL\Protocols",
            Path = "Computer Configuration › Preferences › Windows Settings › Registry",
            Policy = @"SCHANNEL\Protocols\TLS 1.0\Server and TLS 1.1\Server: Enabled",
            SetTo = "0",
            About = "TLS 1.0 and TLS 1.1 are deprecated. Supported Windows versions use TLS 1.2 or later.",
            Kinds = Everywhere,
        },
        new()
        {
            Key = "kerb",
            Name = "Kerberos encryption types",
            Severity = "Medium",
            Recommended = "AES128, AES256",
            ReadFrom = @"Registry: Kerberos\Parameters\SupportedEncryptionTypes",
            Path = SecurityOptions,
            Policy = "Network security: Configure encryption types allowed for Kerberos",
            SetTo = "AES128_HMAC_SHA1, AES256_HMAC_SHA1, Future encryption types",
            About = "RC4 service tickets can be cracked offline (Kerberoasting), and DES is not secure.",
            Kinds = Everywhere,
        },
        new()
        {
            Key = "laps",
            Name = "Windows LAPS for DSRM",
            Severity = "Medium",
            Recommended = "Configured",
            ReadFrom = @"Registry: Policies\LAPS",
            Gpo = DcPolicy,
            Path = Templates + "System › LAPS",
            Policy = "Enable password backup for DSRM accounts",
            SetTo = "Enabled",
            About = "Windows LAPS changes the Directory Services Restore Mode password on each DC and keeps it in Active Directory.",
            Kinds = DcsOnly,
        },
        new()
        {
            Key = "lapsm",
            Name = "Windows LAPS",
            Severity = "Medium",
            Recommended = "Backs up to Active Directory",
            ReadFrom = @"Registry: Policies\LAPS",
            Gpo = MemberPolicy,
            Path = Templates + "System › LAPS",
            Policy = "Configure password backup directory",
            SetTo = "Active Directory",
            About = "Without LAPS, the local Administrator password is often the same on every computer, so one stolen password opens them all.",
            Kinds = Members,
        },
        new()
        {
            Key = "llmnr",
            Name = "LLMNR",
            Severity = "Low",
            Recommended = "Disabled",
            ReadFrom = @"Registry: DNSClient\EnableMulticast",
            Path = Templates + "Network › DNS Client",
            Policy = "Turn off multicast name resolution",
            SetTo = "Enabled",
            About = "LLMNR answers can be spoofed on the local network to capture NTLM hashes.",
            Kinds = Everywhere,
        },
    ];

    /// <summary>only the values that mean something on that kind of computer</summary>
    public static Dictionary<string, DcValue> OnlyFor(string kind, Dictionary<string, DcValue> values)
    {
        var keys = All.Where(setting => setting.Kinds.Contains(kind)).Select(setting => setting.Key).ToHashSet();
        return values.Where(value => keys.Contains(value.Key)).ToDictionary();
    }

    /// <summary>the same answer everywhere, for a computer we got nothing from</summary>
    public static Dictionary<string, DcValue> AllAs(DcValue value) => All.ToDictionary(setting => setting.Key, _ => value);
}
