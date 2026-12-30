using System.Xml.Linq;
using static RabbidLab.Server.GpoReportXml;

namespace RabbidLab.Server;

/// <summary>the Security Settings part of a GPO report, named like the Group Policy editor does</summary>
internal static class GpoSecurityRows
{
    public const string Security = "Security Settings";

    /// <summary>null when it's something else than a security setting</summary>
    public static GpoSetting? ToRow(XElement setting) => setting.Name.LocalName switch
    {
        "Account" => Account(setting),
        "SecurityOptions" => new($"{Security} › Local Policies › Security Options", OptionName(setting), OptionValue(setting)),
        "UserRightsAssignment" => UserRight(setting),
        "Audit" => Audit(setting),
        "AuditSetting" => AdvancedAudit(setting),
        "RestrictedGroups" => RestrictedGroup(setting),
        "SystemServices" => Service(setting),
        "EventLog" => EventLog(setting),
        "File" => Permissions(setting, "File System"),
        "Registry" => Permissions(setting, "Registry"),
        _ => null,
    };

    private static GpoSetting Account(XElement setting)
    {
        var key = setting.ChildText("Name") ?? "";
        var (name, unit) = GpoSettingNames.Accounts.TryGetValue(key, out var known) ? known : (SplitWords(key), null);
        var type = setting.ChildText("Type");
        var area = type switch
        {
            "Password" => "Password Policy",
            "Account Lockout" => "Account Lockout Policy",
            "Kerberos" => "Kerberos Policy",
            _ => type ?? "Account Policies",
        };
        var value = setting.ChildText("SettingNumber") is { } number
            ? WithUnit(number, unit)
            : EnabledText(setting.ChildText("SettingBoolean"));
        return new GpoSetting($"{Security} › Account Policies › {area}", name, value);
    }

    private static string WithUnit(string number, string? unit) => unit is null ? number : $"{number} {unit}";

    private static string OptionName(XElement setting)
    {
        if (setting.ChildText("Display", "Name") is { } shown)
        {
            return shown;
        }

        if (setting.ChildText("SystemAccessPolicyName") is { } policy)
        {
            return GpoSettingNames.AccessPolicies.GetValueOrDefault(policy) ?? SplitWords(policy);
        }

        var key = setting.ChildText("KeyName") ?? "Security option";
        return key[(key.LastIndexOf('\\') + 1)..];
    }

    private static string OptionValue(XElement setting)
    {
        var display = setting.Child("Display");
        if (display.ChildText("DisplayBoolean") is { } isOn)
        {
            return EnabledText(isOn);
        }

        if (display.ChildText("DisplayNumber") is { } number)
        {
            return WithUnit(number, display.ChildText("Units"));
        }

        if (display.ChildText("DisplayString") is { } text)
        {
            return text;
        }

        if (display.Child("DisplayStrings") is { } lines)
        {
            return Shorten(JoinValues(lines.Elements()));
        }

        return setting.ChildText("SettingString") ?? NumberText(setting.ChildText("SettingNumber"));
    }

    private static string NumberText(string? number) => number switch
    {
        "1" => "Enabled",
        "0" => "Disabled",
        _ => number ?? "Set",
    };

    private static GpoSetting UserRight(XElement setting)
    {
        var key = setting.ChildText("Name") ?? "";
        var name = GpoSettingNames.Rights.GetValueOrDefault(key)
            ?? SplitWords(key.StartsWith("Se", StringComparison.Ordinal) ? key[2..] : key);
        var members = MembersOf(setting, "Member");
        return new GpoSetting(
            $"{Security} › Local Policies › User Rights Assignment",
            name,
            members.Length > 0 ? members : "No accounts");
    }

    private static string MembersOf(XElement setting, string kind) =>
        string.Join(", ", setting.Children(kind).Select(member => member.ChildText("Name") ?? member.ChildText("SID")).OfType<string>());

    private static GpoSetting Audit(XElement setting)
    {
        var isSuccess = setting.ChildText("SuccessAttempts") == "true";
        var isFailure = setting.ChildText("FailureAttempts") == "true";
        var name = SplitWords(setting.ChildText("Name") ?? "Audit");
        return new GpoSetting($"{Security} › Local Policies › Audit Policy", name, AuditText(isSuccess, isFailure));
    }

    private static GpoSetting AdvancedAudit(XElement setting)
    {
        var value = setting.ChildText("SettingValue");
        return new GpoSetting(
            $"{Security} › Advanced Audit Policy",
            setting.ChildText("SubcategoryName") ?? "Audit",
            AuditText(value is "1" or "3", value is "2" or "3"));
    }

    private static string AuditText(bool isSuccess, bool isFailure) => (isSuccess, isFailure) switch
    {
        (true, true) => "Success, Failure",
        (true, false) => "Success",
        (false, true) => "Failure",
        _ => "No auditing",
    };

    private static GpoSetting RestrictedGroup(XElement setting)
    {
        var members = MembersOf(setting, "Member");
        var memberOf = MembersOf(setting, "Memberof");
        var parts = new List<string>();
        if (members.Length > 0)
        {
            parts.Add($"Members: {members}");
        }

        if (memberOf.Length > 0)
        {
            parts.Add($"Member of: {memberOf}");
        }

        return new GpoSetting(
            $"{Security} › Restricted Groups",
            setting.ChildText("GroupName", "Name") ?? setting.ChildText("GroupName", "SID") ?? "Group",
            parts.Count > 0 ? string.Join("; ", parts) : "No members");
    }

    private static GpoSetting Service(XElement setting) =>
        new($"{Security} › System Services", setting.ChildText("Name") ?? "Service", setting.ChildText("StartupMode") ?? "Set");

    private static GpoSetting EventLog(XElement setting)
    {
        var name = SplitWords(setting.ChildText("Name") ?? "");
        return new GpoSetting(
            $"{Security} › Event Log",
            $"{setting.ChildText("Log")} log: {name}".Trim(),
            setting.ChildText("SettingNumber") ?? EnabledText(setting.ChildText("SettingBoolean")));
    }

    // Preferences have a Registry and a File too, without a Path
    private static GpoSetting? Permissions(XElement setting, string area) =>
        setting.ChildText("Path") is { } path ? new GpoSetting($"{Security} › {area}", path, "Permissions set") : null;
}
