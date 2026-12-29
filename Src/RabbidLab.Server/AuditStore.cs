using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>ad-audit.jsonl, a change per line and all of it in memory, oldest first</summary>
public sealed class AuditStore(DataFolder folder, TimeProvider clock, ILogger<AuditStore> log)
{
    private const int MostKept = 250_000;

    private readonly string file = Path.Combine(folder.Path, "ad-audit.jsonl");
    private readonly Lock gate = new();
    private readonly HashSet<string> ids = new(StringComparer.Ordinal);
    private List<AuditEntry>? loaded;
    private DateTime pruned;

    /// <summary>skips the ones we have, answers how many were new</summary>
    public int Add(IEnumerable<AuditEntry> entries)
    {
        lock (gate)
        {
            var kept = Load();
            var added = entries.Where(entry => ids.Add(entry.Id)).ToList();
            if (added.Count == 0)
            {
                return 0;
            }

            Append(added);
            var before = kept.Count;
            kept.AddRange(added);

            // two domain controllers can hand in the same hour one after the other
            if (!IsInOrder(kept, Math.Max(before, 1)))
            {
                Sort(kept);
            }

            return added.Count;
        }
    }

    private void Append(List<AuditEntry> entries)
    {
        try
        {
            File.AppendAllLines(file, entries.Select(ToLine));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The AD audit could not be written");
        }
    }

    private static bool IsInOrder(List<AuditEntry> entries, int from)
    {
        for (var i = from; i < entries.Count; i++)
        {
            if (entries[i].At < entries[i - 1].At)
            {
                return false;
            }
        }

        return true;
    }

    private static void Sort(List<AuditEntry> entries) => entries.Sort((a, b) => a.At.CompareTo(b.At));

    /// <summary>only really looks once a day, unless now</summary>
    public void Prune(int days, bool now = false)
    {
        lock (gate)
        {
            var time = clock.GetUtcNow().UtcDateTime;
            if (!now && time - pruned < TimeSpan.FromDays(1))
            {
                return;
            }

            pruned = time;
            var kept = Load();
            var tooOld = FindFirst(kept, time.AddDays(-days));
            var drop = Math.Max(tooOld, kept.Count - MostKept);
            if (drop <= 0)
            {
                return;
            }

            foreach (var entry in kept.Take(drop))
            {
                ids.Remove(entry.Id);
            }

            kept.RemoveRange(0, drop);
            Rewrite(kept);
        }
    }

    private void Rewrite(List<AuditEntry> entries)
    {
        try
        {
            var temp = file + ".tmp";
            File.WriteAllLines(temp, entries.Select(ToLine));
            File.Move(temp, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The AD audit could not be pruned");
        }
    }

    private static string ToLine(AuditEntry entry) => JsonSerializer.Serialize(entry, JsonStyle.Compact);

    /// <summary>oldest first</summary>
    public List<AuditEntry> Since(DateTime time)
    {
        lock (gate)
        {
            var kept = Load();
            var first = FindFirst(kept, time);
            return kept.GetRange(first, kept.Count - first);
        }
    }

    /// <summary>one object's changes, also from before it was moved or renamed</summary>
    public List<AuditEntry> Of(string dn, string? guid, DateTime since)
    {
        lock (gate)
        {
            var kept = Load();
            var first = FindFirst(kept, since);
            var recent = kept.GetRange(first, kept.Count - first);
            var guids = recent
                .Where(entry => HasDn(entry, dn))
                .Select(entry => entry.Guid)
                .Append(guid)
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [.. recent.Where(entry => entry.Guid is null ? HasDn(entry, dn) : guids.Contains(entry.Guid))];
        }
    }

    private static bool HasDn(AuditEntry entry, string dn) => entry.Dn.Equals(dn, StringComparison.OrdinalIgnoreCase);

    // halving it, there can be 250,000
    private static int FindFirst(List<AuditEntry> entries, DateTime time)
    {
        var low = 0;
        var high = entries.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (entries[middle].At < time)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private List<AuditEntry> Load()
    {
        if (loaded is not null)
        {
            return loaded;
        }

        loaded = [];
        try
        {
            if (File.Exists(file))
            {
                loaded.AddRange(File.ReadLines(file).Select(ReadLine).OfType<AuditEntry>().Where(entry => ids.Add(entry.Id)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The AD audit could not be read");
        }

        Sort(loaded);
        return loaded;
    }

    // a crash can leave half a line, or one full of zeros
    private static AuditEntry? ReadLine(string line)
    {
        var text = line.Trim('\0', ' ', '\r');
        if (text.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AuditEntry>(text, JsonStyle.Compact) is { Id: not null } entry ? entry : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
