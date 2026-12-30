namespace RabbidLab.Server;

/// <summary>too many sign-in requests from one address in a minute and they're turned away unread</summary>
public sealed class SignInFlood(TimeProvider clock)
{
    public const int PerMinute = 120;

    /// <summary>somebody who gets here isn't mistyping, their address is out for 15 minutes</summary>
    public const int Stubborn = PerMinute * 10;

    private const int MostAddresses = 20000;
    private static readonly TimeSpan OutFor = TimeSpan.FromMinutes(15);

    private readonly Lock gate = new();
    private readonly Dictionary<string, Entry> seen = [];
    private long swept;

    /// <summary>isJustOut is true for the one request that got its address turned away</summary>
    public bool Let(string? address, out bool isJustOut)
    {
        isJustOut = false;
        var now = clock.GetUtcNow();
        var minute = now.ToUnixTimeSeconds() / 60;
        lock (gate)
        {
            if (Find(Addresses.Network(address), now, minute) is not { } entry)
            {
                return true;
            }

            if (now < entry.Until)
            {
                return false;
            }

            if (entry.Minute != minute)
            {
                entry.Minute = minute;
                entry.Count = 0;
            }

            entry.Count++;
            if (entry.Count <= PerMinute)
            {
                return true;
            }

            if (entry.Count == Stubborn)
            {
                entry.Until = now + OutFor;
                isJustOut = true;
            }

            return false;
        }
    }

    // null when we're keeping too many already, better not counted than locked out
    private Entry? Find(string address, DateTimeOffset now, long minute)
    {
        if (seen.TryGetValue(address, out var known))
        {
            return known;
        }

        Sweep(now, minute);
        if (seen.Count >= MostAddresses)
        {
            return null;
        }

        var entry = new Entry();
        seen[address] = entry;
        return entry;
    }

    private void Sweep(DateTimeOffset now, long minute)
    {
        if (swept == minute)
        {
            return;
        }

        swept = minute;
        foreach (var (address, entry) in seen)
        {
            if (entry.Minute < minute && now >= entry.Until)
            {
                seen.Remove(address);
            }
        }
    }

    private sealed class Entry
    {
        public long Minute { get; set; }

        public int Count { get; set; }

        /// <summary>out until then</summary>
        public DateTimeOffset Until { get; set; }
    }
}
