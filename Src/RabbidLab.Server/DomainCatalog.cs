using System.Globalization;

namespace RabbidLab.Server;

/// <summary>where every domain check goes on the page, whose it is and what can be changed here</summary>
internal static class DomainCatalog
{
    private const string Passwords = "Passwords and lockout";
    private const string Privileged = "Privileged accounts";
    private const string Kerberos = "Kerberos and delegation";
    private const string Stale = "Stale objects";
    private const string Forest = "Domain and forest";
    private const string Controllers = "Domain controllers";
    private const string Certificates = "Certificates (AD CS)";
    private const string FunctionalLevelHow = "Raise it in Active Directory Domains and Trusts. Functional levels cannot be lowered, so this setting is not changed here.";

    // the page lists them in this order
    private static readonly CatalogEntry[] Entries =
    [
        new("length", Passwords, "Microsoft password guidance"),
        new("complex", Passwords, "Default Domain Policy"),
        new("reversible", Passwords, "PingCastle"),
        new("history", Passwords, "CIS benchmark"),
        new("maxage", Passwords, "Microsoft password guidance"),
        new("minage", Passwords, "CIS benchmark"),
        new("lockout", Passwords, "CIS benchmark"),
        new("duration", Passwords, "CIS benchmark"),
        new("pso", Passwords, "Microsoft"),
        new("notreq", Passwords, "PingCastle S-PwdNotRequired"),
        new("neverexp", Passwords, "PingCastle S-PwdNeverExpires, Defender for Identity"),
        new("revaccounts", Passwords, "PingCastle S-Reversible"),

        new("admins", Privileged, "PingCastle P-AdminNum"),
        new("builtin", Privileged, "PingCastle P-AdminLogin"),
        new("kerbadmin", Privileged, "PingCastle P-Kerberoasting, Defender for Identity"),
        new("sensitive", Privileged, "PingCastle P-Delegated, Defender for Identity"),
        new("protected", Privileged, "PingCastle P-ProtectedUsers"),
        new("schema", Privileged, "PingCastle P-SchemaAdmin"),
        new("operators", Privileged, "PingCastle P-OperatorsEmpty"),
        new("dnsadmins", Privileged, "PingCastle P-DNSAdmin"),
        new("adminold", Privileged, "PingCastle P-AdminPwdTooOld"),
        new("admininactive", Privileged, "PingCastle P-Inactive"),

        new("krbtgt", Kerberos, "PingCastle A-Krbtgt, Defender for Identity"),
        new("unconstrained", Kerberos, "PingCastle P-UnconstrainedDelegation, Purple Knight"),
        new("nopreauth", Kerberos, "PingCastle S-NoPreAuth, Defender for Identity"),
        new("spnusers", Kerberos, "Defender for Identity, Purple Knight"),
        new("des", Kerberos, "PingCastle S-DesEnabled"),

        new("inactiveusers", Stale, "PingCastle S-Inactive, Defender for Identity"),
        new("inactivepcs", Stale, "PingCastle S-C-Inactive"),
        new("oldos", Stale, "PingCastle S-OS"),
        new("sidhistory", Stale, "PingCastle S-SIDHistory"),

        new("quota", Forest, "PingCastle S-ADRegistration"),
        new("dfl", Forest, "PingCastle S-FunctionalLevel"),
        new("ffl", Forest, "PingCastle S-FunctionalLevel"),
        new("guest", Forest, "Defender for Identity"),
        new("recycle", Forest, "PingCastle P-RecycleBin"),
        new("tombstone", Forest, "Microsoft"),
        new("laps", Forest, "PingCastle A-LAPS-Not-Installed, Defender for Identity"),
        new("lapscover", Forest, "PingCastle A-LAPS-Not-Installed"),
        new("backup", Forest, "PingCastle A-BackupMetadata"),

        new("dcs", Controllers, "PingCastle A-NotEnoughDC"),
        new("dcos", Controllers, "PingCastle S-DC"),
        new("sysvol", Controllers, "PingCastle A-NTFRSOnSysvol"),
        new("subnets", Controllers, "PingCastle S-DC-SubnetMissing"),

        new("adcs", Certificates, "PingCastle, Defender for Identity"),
        new("esc1", Certificates, "PingCastle A-CertTempCustomSubject, Defender for Identity"),
        new("anypurpose", Certificates, "PingCastle A-CertTempAnyPurpose"),

        new("trusts", "Trusts", "PingCastle T-*"),

        new("dnsupdate", "DNS", "PingCastle A-DnsZoneUpdate"),
        new("dnsaging", "DNS", "Microsoft DNS guidance"),
    ];

    private static readonly Dictionary<string, SettingEdit> Edits = new()
    {
        ["length"] = SettingEdit.Number(0, 14, "characters"),
        ["complex"] = SettingEdit.Switch,
        ["reversible"] = SettingEdit.Switch,
        ["history"] = SettingEdit.Number(0, 24, "passwords"),
        ["maxage"] = SettingEdit.Number(1, 999, "days"),
        ["minage"] = SettingEdit.Number(0, 998, "days"),
        ["lockout"] = SettingEdit.Number(0, 999, "invalid attempts"),
        ["duration"] = SettingEdit.Number(1, 99_999, "minutes"),
        ["quota"] = SettingEdit.Number(0, 100, "computers"),
        ["guest"] = SettingEdit.Switch,
        ["tombstone"] = SettingEdit.Number(60, 3650, "days"),
    };

    private static readonly Dictionary<string, string> How = new()
    {
        ["dfl"] = FunctionalLevelHow,
        ["ffl"] = FunctionalLevelHow,
        ["krbtgt"] = "Reset it with Microsoft's New-KrbtgtKeys script, twice and a day apart, so tickets signed with the old key expire first.",
        ["admins"] = "Open Domain Admins under Groups to review and remove members.",
        ["pso"] = "Create them in Active Directory Administrative Center, under System > Password Settings Container.",
        ["recycle"] = "Enable it from the Recycle Bin page. Once enabled, it cannot be disabled.",
        ["dcs"] = "Add a domain controller by promoting another Windows Server.",
        ["dcos"] = "Upgrade by promoting a newer Windows Server, then demoting the old one.",
        ["laps"] = "Configure it with Update-LapsADSchema and a Group Policy for Windows LAPS.",
    };

    /// <summary>null when it can't be changed here</summary>
    public static SettingEdit? EditOf(string key) => Edits.GetValueOrDefault(key);

    /// <summary>in page order, each with its area, source and how to change it</summary>
    public static List<AdSetting> Arrange(IEnumerable<AdSetting> settings) =>
        [.. settings.OrderBy(setting => IndexOf(setting.Key)).Select(Complete)];

    private static int IndexOf(string key) => Array.FindIndex(Entries, entry => entry.Key == key);

    private static AdSetting Complete(AdSetting setting)
    {
        var entry = Entries[IndexOf(setting.Key)];
        var placed = setting with { Area = entry.Area, Source = entry.Source };
        if (EditOf(setting.Key) is not { } edit)
        {
            return placed with { How = How.GetValueOrDefault(setting.Key) };
        }

        return placed with
        {
            Edit = edit.Kind,
            Min = edit.Min,
            Max = edit.Max,
            Unit = edit.Unit,
        };
    }

    private sealed record CatalogEntry(string Key, string Area, string Source);
}

/// <summary>what somebody may type for a setting</summary>
internal sealed record SettingEdit(string Kind, int Min, int Max, string Unit)
{
    public static readonly SettingEdit Switch = new("switch", 0, 1, "");

    public static SettingEdit Number(int min, int max, string unit) => new("number", min, max, unit);

    /// <summary>1 or 0 for a switch, throws when it's no good</summary>
    public long Read(string? typed)
    {
        var text = typed?.Trim().ToLowerInvariant() ?? "";
        if (this == Switch)
        {
            return text switch
            {
                "true" or "on" or "1" => 1,
                "false" or "off" or "0" => 0,
                _ => throw new ToolProblem("Enter on or off."),
            };
        }

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= Min && number <= Max
            ? number
            : throw new ToolProblem($"Enter a number from {Min} to {Max}.");
    }
}
