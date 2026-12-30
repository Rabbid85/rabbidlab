namespace RabbidLab.Server;

/// <summary>so many tries in ten minutes, one that turns out fine is given back</summary>
public class Limiter(int most, TimeProvider clock, bool byAddress = false)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly Lock gate = new();
    private readonly Dictionary<string, List<DateTimeOffset>> tries = [];
    private DateTimeOffset swept;

    /// <summary>how many it keeps count for</summary>
    public int Tracked
    {
        get
        {
            lock (gate)
            {
                return tries.Count;
            }
        }
    }

    /// <summary>false when there are none left</summary>
    public bool Take(string? from)
    {
        var now = clock.GetUtcNow();
        lock (gate)
        {
            Sweep(now);
            var key = KeyOf(from);
            if (!tries.TryGetValue(key, out var taken))
            {
                taken = [];
                tries[key] = taken;
            }

            taken.RemoveAll(at => now - at > Window);
            if (taken.Count >= most)
            {
                return false;
            }

            taken.Add(now);
            return true;
        }
    }

    public void GiveBack(string? from)
    {
        lock (gate)
        {
            var key = KeyOf(from);
            if (!tries.TryGetValue(key, out var taken) || taken.Count == 0)
            {
                return;
            }

            taken.RemoveAt(taken.Count - 1);
            if (taken.Count == 0)
            {
                tries.Remove(key);
            }
        }
    }

    private string KeyOf(string? from) => byAddress ? Addresses.Network(from) : from ?? "";

    private void Sweep(DateTimeOffset now)
    {
        if (now - swept < TimeSpan.FromMinutes(1))
        {
            return;
        }

        swept = now;
        foreach (var (key, taken) in tries)
        {
            taken.RemoveAll(at => now - at > Window);
            if (taken.Count == 0)
            {
                tries.Remove(key);
            }
        }
    }
}
