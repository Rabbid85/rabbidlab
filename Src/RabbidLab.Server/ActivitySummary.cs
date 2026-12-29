namespace RabbidLab.Server;

public sealed record ActivityUserCount(string Name, int Entries, int SignIns, int Changes, int Problems);

public sealed record ActivityKindCount(string Kind, string Name, int Entries, int Problems);

/// <summary>the log counted by user and by area, busiest first. Anything that isn't a sign-in is a change</summary>
public sealed record ActivitySummary(
    int Total,
    int SignIns,
    int Changes,
    int Problems,
    IReadOnlyList<ActivityUserCount> Users,
    IReadOnlyList<ActivityKindCount> Areas)
{
    public static ActivitySummary Of(IReadOnlyCollection<ActivityEntry> entries)
    {
        var users = entries
            .GroupBy(entry => entry.By)
            .Select(CountUser)
            .OrderByDescending(user => user.Entries)
            .ThenBy(user => user.Name, StringComparer.OrdinalIgnoreCase);

        var kinds = entries.ToLookup(entry => ActivityLog.KindOf(entry.Area));
        var areas = ActivityLog.KindNames
            .Where(kind => kinds.Contains(kind.Key))
            .Select(kind => CountKind(kind.Key, kind.Value, [.. kinds[kind.Key]]))
            .OrderByDescending(area => area.Entries);

        var signIns = entries.Count(entry => entry.IsSignIn);
        var problems = entries.Count(entry => entry.IsProblem);
        return new ActivitySummary(entries.Count, signIns, entries.Count - signIns, problems, [.. users], [.. areas]);
    }

    private static ActivityUserCount CountUser(IGrouping<string, ActivityEntry> user)
    {
        var total = user.Count();
        var signIns = user.Count(entry => entry.IsSignIn);
        return new ActivityUserCount(user.Key, total, signIns, total - signIns, user.Count(entry => entry.IsProblem));
    }

    private static ActivityKindCount CountKind(string kind, string name, List<ActivityEntry> entries) =>
        new(kind, name, entries.Count, entries.Count(entry => entry.IsProblem));
}
