using System.Xml;
using System.Xml.Linq;
using static RabbidLab.Server.GpoReportXml;

namespace RabbidLab.Server;

/// <summary>turns GPMC's XML report into rows of path, name and value, and who the GPO applies to</summary>
public static class GpoReports
{
    private const int MostRows = 600;
    private const string Templates = "Administrative Templates";

    private static readonly XName ExtensionType = XName.Get("type", "http://www.w3.org/2001/XMLSchema-instance");

    private static readonly string[] TemplateOptions = ["CheckBox", "DropDownList", "Numeric", "EditText", "ListBox", "MultiText"];

    private static readonly string[] PreferenceDetails = ["label", "value", "groupName", "userName", "newName", "startupType"];

    public static GpoDetail Parse(string id, string xml)
    {
        XElement root;
        try
        {
            root = XDocument.Parse(xml).Root!;
        }
        catch (XmlException)
        {
            return new GpoDetail(id, [], [], [], null, null, null);
        }

        var gpo = root.DescendantsAndSelf().FirstOrDefault(element => element.Name.LocalName == "GPO") ?? root;
        var security = gpo.Child("SecurityDescriptor");
        return new GpoDetail(
            id,
            ReadSettings(gpo.Child("Computer")),
            ReadSettings(gpo.Child("User")),
            ReadTrustees(security),
            security.ChildText("Owner", "Name") ?? security.ChildText("Owner", "SID"),
            ToNumber(gpo.ChildText("Computer", "VersionSysvol")),
            ToNumber(gpo.ChildText("User", "VersionSysvol")));
    }

    private static List<GpoTrustee> ReadTrustees(XElement? security)
    {
        var trustees = new List<GpoTrustee>();
        foreach (var permission in security.Child("Permissions").Children("TrusteePermissions"))
        {
            var sid = permission.ChildText("Trustee", "SID");
            if ((permission.ChildText("Trustee", "Name") ?? sid) is { } name)
            {
                trustees.Add(new GpoTrustee(
                    name,
                    sid,
                    AccessOf(permission.ChildText("Standard", "GPOGroupedAccessEnum")),
                    IsSame(permission.ChildText("Type", "PermissionType"), "Deny"),
                    IsSame(permission.ChildText("Inherited"), "true")));
            }
        }

        return trustees;
    }

    private static bool IsSame(string? text, string other) => string.Equals(text, other, StringComparison.OrdinalIgnoreCase);

    private static string AccessOf(string? access) => access switch
    {
        "Apply Group Policy" => "apply",
        "Read" => "read",
        "Edit settings" => "edit",
        "Edit, delete, modify security" => "full",
        _ => "custom",
    };

    private static List<GpoSetting> ReadSettings(XElement? side)
    {
        var rows = new List<GpoSetting>();
        foreach (var extension in side.Children("ExtensionData").SelectMany(data => data.Children("Extension")))
        {
            var area = AreaOf(extension);
            foreach (var setting in extension.Elements())
            {
                if (rows.Count >= MostRows)
                {
                    return rows;
                }

                rows.AddRange(ToRows(setting, area));
            }
        }

        return rows;
    }

    private static string AreaOf(XElement extension)
    {
        var type = (string?) extension.Attribute(ExtensionType) ?? "";
        type = type[(type.IndexOf(':') + 1)..];
        return type switch
        {
            "SecuritySettings" => GpoSecurityRows.Security,
            "RegistrySettings" => Templates,
            "PublicKeySettings" => "Public Key Policies",
            "WindowsFirewallSettings" => "Windows Firewall",
            "DriveMapSettings" => "Drive Maps",
            "Scripts" or "ScriptSettings" => "Scripts",
            "SoftwareInstallationSettings" => "Software Installation",
            "" => "Settings",
            _ => SplitWords(type.EndsWith("Settings", StringComparison.Ordinal) ? type[..^"Settings".Length] : type),
        };
    }

    private static List<GpoSetting> ToRows(XElement setting, string area)
    {
        if (GpoSecurityRows.ToRow(setting) is { } security)
        {
            return [security];
        }

        switch (setting.Name.LocalName)
        {
            case "Policy":
                return [Template(setting)];
            case "RegistrySetting":
                return [ExtraRegistry(setting)];
            case "InboundFirewallRules" or "OutboundFirewallRules":
                return [FirewallRule(setting)];
            case "DomainProfile" or "PrivateProfile" or "PublicProfile":
                return FirewallProfile(setting) is { } profile ? [profile] : [];
            case "GlobalSettings":
                return [];
            case "Script":
                var type = setting.ChildText("Type") ?? "Script";
                return [new($"Scripts › {type}", setting.ChildText("Command") ?? "Script", setting.ChildText("Parameters") ?? "No parameters")];
            case "MsiApplication":
                var deployment = setting.ChildText("DeploymentType") ?? "Assigned";
                return [new("Software Installation", setting.ChildText("Name") ?? "Package", $"{deployment}: {setting.ChildText("Path")}")];
            default:
                return Other(setting, area);
        }
    }

    private static GpoSetting Template(XElement policy)
    {
        var category = (policy.ChildText("Category") ?? "").Replace("/", " › ", StringComparison.Ordinal);
        var state = policy.ChildText("State") ?? "Set";
        var options = policy.Elements().Select(TemplateOption).OfType<string>().ToList();
        return new GpoSetting(
            $"{Templates} › {category}".TrimEnd(' ', '›'),
            policy.ChildText("Name") ?? "Policy",
            Shorten(options.Count > 0 ? $"{state}: {string.Join("; ", options)}" : state));
    }

    private static string? TemplateOption(XElement option)
    {
        if (!TemplateOptions.Contains(option.Name.LocalName))
        {
            return null;
        }

        var value = option.Name.LocalName switch
        {
            "CheckBox" => option.ChildText("State"),
            "DropDownList" => option.ChildText("Value", "Name") ?? option.ChildText("Value"),
            "ListBox" => ListedData(option.Child("Value")),
            "MultiText" => string.Join(", ", option.Children("Value").Select(line => line.Value.Trim())),
            _ => option.ChildText("Value"),
        };
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var label = (option.ChildText("Name") ?? "").TrimEnd(':', ' ');
        return label.Length > 0 ? $"{label} {value}" : value;
    }

    private static string ListedData(XElement? list) =>
        string.Join(", ", list?.Descendants().Where(item => item.Name.LocalName == "Data").Select(item => item.Value.Trim()) ?? []);

    private static GpoSetting ExtraRegistry(XElement setting)
    {
        var data = setting.ChildText("Value", "Number") ?? setting.ChildText("Value", "String");
        return new GpoSetting(
            $"{Templates} › Extra registry settings",
            setting.ChildText("KeyPath") ?? "Key",
            setting.ChildText("Value", "Name") is { } name ? $"{name} = {data}" : "Set");
    }

    private static GpoSetting? FirewallProfile(XElement profile)
    {
        if (profile.ChildText("EnableFirewall", "Value") is not { } isOn)
        {
            return null;
        }

        var name = profile.Name.LocalName.Replace("Profile", "", StringComparison.Ordinal);
        return new GpoSetting("Windows Firewall › Profiles", $"{name} profile: Firewall state", isOn == "true" ? "On" : "Off");
    }

    private static GpoSetting FirewallRule(XElement rule)
    {
        var direction = rule.Name.LocalName == "InboundFirewallRules" ? "Inbound" : "Outbound";
        string?[] parts =
        [
            rule.ChildText("Action") ?? "Allow",
            ProtocolOf(rule.ChildText("Protocol")),
            rule.ChildText("LPort"),
            rule.ChildText("RA4") is { } addresses ? $"from {addresses}" : null,
        ];
        var value = string.Join(" ", parts.OfType<string>());

        var profiles = JoinValues(rule.Children("Profile"));
        if (profiles.Length > 0)
        {
            value += $" ({profiles})";
        }

        if (rule.ChildText("Active") == "false")
        {
            value += ", disabled";
        }

        return new GpoSetting($"Windows Firewall › {direction} rules", FirewallRuleName(rule), value);
    }

    // Windows' own rules only have a name like @FirewallAPI.dll,-32801
    private static string FirewallRuleName(XElement rule)
    {
        var name = rule.ChildText("Name") ?? "Rule";
        if (!name.StartsWith('@'))
        {
            return name;
        }

        var program = PlainText.Trimmed(Path.GetFileName(rule.ChildText("App")));
        return $"Built-in rule ({rule.ChildText("Svc") ?? program ?? "Windows"})";
    }

    private static string? ProtocolOf(string? number) => number switch
    {
        null => null,
        "1" => "ICMP",
        "6" => "TCP",
        "17" => "UDP",
        "58" => "ICMPv6",
        _ => $"protocol {number}",
    };

    // a preference, a folder of them, or something we don't know
    private static List<GpoSetting> Other(XElement setting, string area)
    {
        if (setting.Child("Properties") is { } properties)
        {
            return [Preference(setting, properties, area)];
        }

        if (setting.Elements().Any(child => child.Child("Properties") is not null))
        {
            return [.. setting.Elements().SelectMany(child => Other(child, area))];
        }

        if (setting.Name.LocalName is "GPOSettingOrder" or "Filters" or "Blocked")
        {
            return [];
        }

        const int MostValues = 4;
        var name = setting.ChildText("Name") ?? SplitWords(setting.Name.LocalName);
        var own = setting.Elements().Where(child => child.Name.LocalName != "Name" && !child.HasElements);
        var value = JoinValues(own, MostValues);
        if (value.Length == 0)
        {
            value = JoinValues(setting.Descendants().Where(child => !child.HasElements), MostValues);
        }

        return [new(area, name, Shorten(value.Length > 0 ? value : "Set"))];
    }

    private static GpoSetting Preference(XElement setting, XElement properties, string area)
    {
        string? Property(string name) => (string?) properties.Attribute(name);

        var name = (string?) setting.Attribute("name") ?? (string?) setting.Attribute("status") ?? SplitWords(setting.Name.LocalName);
        var path = Property("path") ?? Property("targetPath") ?? Property("key");
        var isDrive = setting.Name.LocalName == "Drive";
        if (isDrive && path is not null)
        {
            name = $"{name} {path}";
        }

        var details = new List<string?> { ActionOf(Property("action")) };
        if (!isDrive && path is not null && !name.Contains(path, StringComparison.OrdinalIgnoreCase))
        {
            details.Add(path);
        }

        foreach (var detail in PreferenceDetails)
        {
            var value = Property(detail);
            details.Add(detail == "label" && !string.IsNullOrEmpty(value) ? $"label {value}" : value);
        }

        var shown = details.Where(detail => !string.IsNullOrEmpty(detail)).Distinct();
        return new GpoSetting($"Preferences › {area}", name, string.Join(", ", shown));
    }

    private static string? ActionOf(string? letter) => letter switch
    {
        "C" => "Create",
        "R" => "Replace",
        "U" => "Update",
        "D" => "Delete",
        _ => null,
    };
}
