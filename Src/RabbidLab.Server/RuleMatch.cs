using System.Globalization;
using System.Text.RegularExpressions;

namespace RabbidLab.Server;

/// <summary>does this alert care about what just happened</summary>
public static partial class RuleMatch
{
    public static bool Matches(EventRule rule, AlertFact fact)
    {
        if (!rule.On || AlertEvents.Get(rule.Event) is not { } wanted || (wanted.Of ?? wanted.Id) != fact.Event)
        {
            return false;
        }
        if (wanted.Flag is not null && fact.Flags?.Split(',').Contains(wanted.Flag) != true)
        {
            return false;
        }
        return IsAbout(rule, fact)
            && IsOnRightComputer(rule, fact)
            && rule.Conditions.All(condition => Test(condition, fact));
    }

    public static bool Test(RuleCondition condition, AlertFact fact)
    {
        var value = Value(condition.Field, fact) ?? "";
        var wanted = condition.Value.Trim();
        var list = wanted.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return condition.Op switch
        {
            "is" => IsSame(condition.Field, value, wanted),
            "isnot" => !IsSame(condition.Field, value, wanted),
            "oneof" => list.Any(one => IsSame(condition.Field, value, one)),
            "noneof" => !list.Any(one => IsSame(condition.Field, value, one)),
            "contains" => value.Contains(wanted, StringComparison.OrdinalIgnoreCase),
            "starts" => value.StartsWith(wanted, StringComparison.OrdinalIgnoreCase),
            "between" => IsBetween(value, wanted),
            _ => true,
        };
    }

    /// <summary>what a condition looks at. Hour and day go by this server's clock</summary>
    public static string? Value(string field, AlertFact fact)
    {
        var local = fact.At is { } at ? TimeZoneInfo.Local.ToLocal(at) : (DateTime?) null;
        return field switch
        {
            "account" => fact.Subject ?? fact.SubjectName,
            "address" => fact.Address,
            "computer" => fact.Computer,
            "group" => fact.Group,
            "object" => fact.SubjectName ?? fact.Subject,
            "kind" or "seen" or "session" => fact.What,
            "by" => fact.By,
            "reason" => fact.Reason,
            "program" => fact.Program,
            "hour" => local?.Hour.ToString(CultureInfo.InvariantCulture),
            "day" => local?.DayOfWeek.ToString(),
            _ => null,
        };
    }

    /// <summary>9-17 as two numbers. Null when it isn't hours</summary>
    public static (int From, int To)? Hours(string text)
    {
        var match = HourRange().Match(text);
        if (!match.Success)
        {
            return null;
        }
        var from = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var to = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return from <= 24 && to <= 24 ? (from, to) : null;
    }

    /// <summary>what "for each" and "different" count by</summary>
    public static string CountBy(string by, AlertFact fact) => by switch
    {
        "account" => (fact.Subject ?? fact.SubjectName ?? "").ToLowerInvariant(),
        "address" => fact.Address ?? "",
        "computer" => (fact.Computer ?? fact.Address ?? "").ToLowerInvariant(),
        "group" => (fact.Group ?? "").ToLowerInvariant(),
        _ => "",
    };

    private static bool IsAbout(EventRule rule, AlertFact fact) =>
        rule.About is null
        || IsSameName(rule.About, fact.Subject)
        || IsSameName(rule.About, fact.SubjectName)
        || IsSameName(rule.AboutName, fact.SubjectName);

    private static bool IsSameName(string? wanted, string? name) =>
        !string.IsNullOrEmpty(wanted) && string.Equals(wanted, name, StringComparison.OrdinalIgnoreCase);

    private static bool IsOnRightComputer(EventRule rule, AlertFact fact)
    {
        var isServer = fact.Os?.Contains("Server", StringComparison.OrdinalIgnoreCase) == true;
        return rule.Computers.Length == 0 || (rule.Computers == "servers") == isServer;
    }

    // mon is monday too
    private static bool IsSame(string field, string value, string wanted) =>
        value.Equals(wanted, StringComparison.OrdinalIgnoreCase)
        || (field == "day" && wanted.Length >= 3 && value.StartsWith(wanted, StringComparison.OrdinalIgnoreCase));

    private static bool IsBetween(string value, string wanted)
    {
        if (Hours(wanted) is not { } hours || !int.TryParse(value, out var hour))
        {
            return false;
        }

        // 22-6 goes over midnight
        return hours.From <= hours.To
            ? hour >= hours.From && hour < hours.To
            : hour >= hours.From || hour < hours.To;
    }

    [GeneratedRegex(@"^\s*(\d{1,2})\s*-\s*(\d{1,2})\s*$")]
    private static partial Regex HourRange();
}
