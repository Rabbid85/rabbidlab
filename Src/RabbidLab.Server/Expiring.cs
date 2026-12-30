namespace RabbidLab.Server;

public static class Expiring
{
    /// <summary>drops what ran out, then the oldest until there's room for one more</summary>
    public static void DropOld<T>(this Dictionary<string, T> all, DateTimeOffset now, Func<T, DateTimeOffset> untilOf, int most)
    {
        foreach (var (key, value) in all)
        {
            if (untilOf(value) < now)
            {
                all.Remove(key);
            }
        }

        var extra = all.Count - most + 1;
        if (extra <= 0)
        {
            return;
        }

        foreach (var key in all.OrderBy(entry => untilOf(entry.Value)).Take(extra).Select(entry => entry.Key).ToList())
        {
            all.Remove(key);
        }
    }
}
