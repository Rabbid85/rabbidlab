namespace RabbidLab.Server;

/// <summary>Kind is one or more kinds with commas. Until is not included</summary>
public sealed record ActivityFilter(
    string? Kind = null,
    string? By = null,
    string? Find = null,
    DateTime? Since = null,
    bool Problems = false,
    DateTime? Until = null);

/// <summary>People is everyone in the time range, for the page's User list</summary>
public sealed record ActivityPage(
    IReadOnlyList<ActivityEntry> Entries,
    int Total,
    int Problems,
    IReadOnlyList<string> People,
    IReadOnlyDictionary<string, ChangeBrief>? Changes = null);

public sealed partial class ActivityLog
{
    private const string OtherAreas = "admin";

    /// <summary>the page's filters, and which areas each one has</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Kinds = new Dictionary<string, string[]>
    {
        ["signins"] = ["sign-in"],
        ["accounts"] = ["access", "users"],
        ["lab"] = ["links", "sensors"],
        ["seats"] = ["clients"],
        [OtherAreas] = ["admin"],
    };

    public static readonly IReadOnlyDictionary<string, string> KindNames = new Dictionary<string, string>
    {
        ["signins"] = "Sign-ins",
        ["accounts"] = "People and accounts",
        ["lab"] = "Links and sensors",
        ["seats"] = "Devices",
        [OtherAreas] = "Updates and settings",
    };

    public static string KindOf(string area) => Kinds.FirstOrDefault(kind => kind.Value.Contains(area)).Key ?? OtherAreas;

    /// <summary>one page, newest first, with the totals of everything that matches</summary>
    public ActivityPage Find(ActivityFilter filter, int count)
    {
        var inRange = ReadRange(filter);
        var matching = inRange.Where(Matches(filter)).ToList();
        var people = inRange.Select(entry => entry.By).Distinct().Order(StringComparer.OrdinalIgnoreCase);

        return new ActivityPage(
            [.. matching.Take(count)],
            matching.Count,
            matching.Count(entry => entry.IsProblem),
            [.. people]);
    }

    public List<ActivityEntry> FindAll(ActivityFilter filter) => [.. ReadRange(filter).Where(Matches(filter))];

    private List<ActivityEntry> ReadRange(ActivityFilter filter) =>
        [.. ReadSince(filter.Since).Where(entry =>
            (filter.Since is null || entry.At >= filter.Since) && (filter.Until is null || entry.At < filter.Until))];

    private static Func<ActivityEntry, bool> Matches(ActivityFilter filter)
    {
        var picked = (filter.Kind ?? "").Split(',', StringSplitOptions.TrimEntries).Where(Kinds.ContainsKey).ToHashSet();
        var words = filter.Find?.Trim() ?? "";

        return entry => (picked.Count == 0 || picked.Contains(KindOf(entry.Area)))
            && (filter.By is null || entry.By == filter.By)
            && (!filter.Problems || entry.IsProblem)
            && (words.Length == 0 || Has(entry, words));
    }

    private static bool Has(ActivityEntry entry, string words) =>
        $"{entry.Title} {entry.By} {entry.From} {entry.Detail}".Contains(words, StringComparison.OrdinalIgnoreCase);
}
