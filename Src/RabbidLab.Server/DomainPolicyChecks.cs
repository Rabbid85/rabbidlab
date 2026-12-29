using System.Globalization;

namespace RabbidLab.Server;

/// <summary>passwords, lockout and levels, all read off the domain itself</summary>
internal static class DomainPolicyChecks
{
    private const int ComplexityBit = 1;
    private const int ReversibleBit = 16;
    private const int DefaultQuota = 10;

    private static readonly Dictionary<long, string> Levels = new()
    {
        [2] = "2003",
        [3] = "2008",
        [4] = "2008 R2",
        [5] = "2012",
        [6] = "2012 R2",
        [7] = "2016",
        [10] = "2025",
    };

    public static readonly string[] Attributes =
    [
        "minPwdLength",
        "pwdHistoryLength",
        "maxPwdAge",
        "minPwdAge",
        "pwdProperties",
        "lockoutThreshold",
        "lockoutDuration",
        "lockOutObservationWindow",
        "ms-DS-MachineAccountQuota",
        "objectSid",
    ];

    public static async Task Run(DomainReport report)
    {
        CheckLength(report);
        CheckProperties(report);
        CheckHistory(report);
        CheckAges(report);
        CheckLockout(report);
        CheckQuota(report);
        CheckLevels(report);
        await CheckFineGrained(report);
    }

    private static void CheckLength(DomainReport report)
    {
        var length = report.Domain.Number("minPwdLength") ?? 0;
        report.Add(new AdSetting
        {
            Key = "length",
            Name = "Minimum password length",
            Now = $"{length} characters",
            Recommended = "14 or more characters",
            Tone = Grade(length, good: 14, fair: 8),
            About = "Longer passwords are the best defense against password guessing. Set in Default Domain Policy > Account Policies > Password Policy.",
            Value = length,
        });
    }

    private static void CheckProperties(DomainReport report)
    {
        var properties = report.Domain.Number("pwdProperties") ?? 0;
        var isComplex = (properties & ComplexityBit) != 0;
        report.Add(new AdSetting
        {
            Key = "complex",
            Name = "Password must meet complexity requirements",
            Now = OnOrOff(isComplex),
            Recommended = "Enabled",
            Tone = isComplex ? "good" : "bad",
            About = "Requires three of: uppercase letters, lowercase letters, numbers and symbols.",
            Value = isComplex ? 1 : 0,
        });

        var isReversible = (properties & ReversibleBit) != 0;
        report.Add(new AdSetting
        {
            Key = "reversible",
            Name = "Store passwords using reversible encryption",
            Now = OnOrOff(isReversible),
            Recommended = "Disabled",
            Tone = isReversible ? "bad" : "good",
            About = "When enabled, passwords can be recovered as plain text. Only legacy applications require it.",
            Value = isReversible ? 1 : 0,
        });
    }

    private static void CheckHistory(DomainReport report)
    {
        var history = report.Domain.Number("pwdHistoryLength") ?? 0;
        report.Add(new AdSetting
        {
            Key = "history",
            Name = "Enforce password history",
            Now = ToText(history),
            Recommended = "24",
            Tone = Grade(history, good: 24, fair: 12),
            About = "Prevents users from reusing recent passwords.",
            Value = history,
        });
    }

    private static void CheckAges(DomainReport report)
    {
        var most = AdInterval.ToDays(report.Domain.Number("maxPwdAge"));
        report.Add(new AdSetting
        {
            Key = "maxage",
            Name = "Maximum password age",
            Now = most is null ? "Never expires" : PlainText.Count(most.Value, "day", "days"),
            Recommended = "365 days, or never with long passwords",
            Tone = most is null or >= 60 ? "good" : "warn",
            About = "Requiring frequent changes leads users to choose weaker passwords.",
            Value = most,
        });

        var least = AdInterval.ToDays(report.Domain.Number("minPwdAge")) ?? 0;
        report.Add(new AdSetting
        {
            Key = "minage",
            Name = "Minimum password age",
            Now = PlainText.Count(least, "day", "days"),
            Recommended = "1 day",
            Tone = least >= 1 ? "good" : "warn",
            About = "Without a minimum age, users can change their password repeatedly to reuse an old one.",
            Value = least,
        });
    }

    private static void CheckLockout(DomainReport report)
    {
        var threshold = report.Domain.Number("lockoutThreshold") ?? 0;
        report.Add(new AdSetting
        {
            Key = "lockout",
            Name = "Account lockout threshold",
            Now = threshold == 0 ? "Never locks out" : $"{threshold} invalid sign-in attempts",
            Recommended = "5 to 10 invalid attempts",
            Tone = threshold switch
            {
                0 => "bad",
                <= 10 => "good",
                _ => "warn",
            },
            About = "Without a lockout threshold, passwords can be guessed without limit.",
            Value = threshold,
        });

        var minutes = AdInterval.ToMinutes(report.Domain.Number("lockoutDuration"));
        report.Add(new AdSetting
        {
            Key = "duration",
            Name = "Account lockout duration",
            Now = DescribeDuration(threshold, minutes),
            Recommended = "15 minutes or more",
            Tone = threshold == 0 || minutes is null or >= 15 ? "good" : "warn",
            About = "How long a locked-out account stays locked.",
            Value = minutes,
        });
    }

    private static string DescribeDuration(long threshold, int? minutes)
    {
        if (threshold == 0)
        {
            return "Not applicable";
        }

        return minutes is null ? "Until an admin unlocks it" : PlainText.Count(minutes.Value, "minute", "minutes");
    }

    private static void CheckQuota(DomainReport report)
    {
        var quota = report.Domain.Number("ms-DS-MachineAccountQuota") ?? DefaultQuota;
        report.Add(new AdSetting
        {
            Key = "quota",
            Name = "Computers each user can join to the domain",
            Now = ToText(quota),
            Recommended = "0",
            Tone = quota == 0 ? "good" : "warn",
            About = "By default, any user can join up to 10 computers to the domain. Set ms-DS-MachineAccountQuota to 0 so only admins can join computers.",
            Value = quota,
        });
    }

    private static void CheckLevels(DomainReport report)
    {
        AddLevel(
            report,
            "dfl",
            "Domain functional level",
            report.Root?.Number("domainFunctionality"),
            "Newer functional levels enable newer security features.");
        AddLevel(
            report,
            "ffl",
            "Forest functional level",
            report.Root?.Number("forestFunctionality"),
            "The AD Recycle Bin requires Windows Server 2008 R2 or later.");
    }

    private static void AddLevel(
        DomainReport report,
        string key,
        string name,
        long? level,
        string about)
    {
        report.Add(new AdSetting
        {
            Key = key,
            Name = name,
            Now = level is { } known ? $"Windows Server {Levels.GetValueOrDefault(known, ToText(known))}" : "Unknown",
            Recommended = "Windows Server 2016 or later",
            Tone = level switch
            {
                null => "unknown",
                >= 7 => "good",
                _ => "warn",
            },
            About = about,
        });
    }

    private static async Task CheckFineGrained(DomainReport report)
    {
        var setting = new AdSetting
        {
            Key = "pso",
            Name = "Fine-grained password policies",
            Now = "None",
            Recommended = "As needed",
            Tone = "good",
            About = "Stricter password policies for specific groups, such as admins.",
        };
        try
        {
            var container = $"CN=Password Settings Container,CN=System,{report.Ad.BaseDn}";
            var policies = await report.Ad.Connection.FindChildren(container, ["name"], 100, report.Ad.Stop);
            var names = policies.Select(policy => policy.Text("name") ?? Ldap.Name(policy.Dn));
            report.Add(policies.Count == 0 ? setting : setting with { Now = string.Join(", ", names) });
        }
        catch (LdapRefused)
        {
            // only domain admins may read these, so it's no reason to worry
            report.Add(setting with
            {
                Now = "Could not be read",
                Tone = "unknown",
                About = $"{report.Ad.Account} does not have permission to read them. This is expected.",
            });
        }
    }

    private static string Grade(long value, int good, int fair)
    {
        if (value >= good)
        {
            return "good";
        }

        return value >= fair ? "warn" : "bad";
    }

    private static string OnOrOff(bool isOn) => isOn ? "Enabled" : "Disabled";

    private static string ToText(long number) => number.ToString(CultureInfo.InvariantCulture);
}
