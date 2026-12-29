namespace RabbidLab.Server;

/// <summary>who came and who went, for the end of an activity log line</summary>
internal static class MembershipWords
{
    /// <summary>: added to Sales, IT; removed from HR</summary>
    public static string Groups(IReadOnlyList<string> added, IReadOnlyList<string> removed) =>
        Join(("added to", added), ("removed from", removed));

    /// <summary>: added Bob; removed Alice</summary>
    public static string Members(IReadOnlyList<string> added, IReadOnlyList<string> removed) =>
        Join(("added", added), ("removed", removed));

    private static string Join(params (string Verb, IReadOnlyList<string> Names)[] changes)
    {
        var parts = changes
            .Where(change => change.Names.Count > 0)
            .Select(change => $"{change.Verb} {string.Join(", ", change.Names)}")
            .ToList();
        return parts.Count == 0 ? "" : ": " + string.Join("; ", parts);
    }
}
