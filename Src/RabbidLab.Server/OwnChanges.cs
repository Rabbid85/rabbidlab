namespace RabbidLab.Server;

/// <summary>finds who in Rabbid Lab made a change that AD only knows as the service account</summary>
internal sealed class OwnChanges(IEnumerable<ActivityEntry> activity)
{
    private static readonly TimeSpan Near = TimeSpan.FromMinutes(3);

    // by minute, so a change only looks at the few around it
    private readonly ILookup<long, ActivityEntry> byMinute = activity.ToLookup(entry => MinuteOf(entry.At));

    public ActivityEntry? Find(DateTime at, string name)
    {
        var minute = MinuteOf(at);
        return Enumerable
            .Range(-3, 7)
            .SelectMany(offset => byMinute[minute + offset])
            .Where(entry => (entry.At - at).Duration() < Near && Mentions(entry.Title, name))
            .MinBy(entry => (entry.At - at).Duration());
    }

    private static long MinuteOf(DateTime at) => at.Ticks / TimeSpan.TicksPerMinute;

    /// <summary>whole words only, or a group called IT is in every "edited"</summary>
    internal static bool Mentions(string title, string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        var at = title.IndexOf(name, StringComparison.OrdinalIgnoreCase);
        while (at >= 0)
        {
            var end = at + name.Length;
            var isStart = at == 0 || !char.IsLetterOrDigit(title[at - 1]);
            if (isStart && (end == title.Length || !char.IsLetterOrDigit(title[end])))
            {
                return true;
            }

            at = title.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
