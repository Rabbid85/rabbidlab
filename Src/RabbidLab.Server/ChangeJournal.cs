using System.Text.Json;

namespace RabbidLab.Server;

/// <summary>changes.jsonl, every AD change we made in the last 30 days. An undone one is written again and the last line wins</summary>
public sealed class ChangeJournal(DataFolder folder, TimeProvider clock, ILogger<ChangeJournal> log)
{
    private const int SpareLines = 200;

    private static readonly TimeSpan UndoTime = TimeSpan.FromDays(30);

    // a day longer, so a page that's still open can say why it's too late
    private static readonly TimeSpan KeptTime = UndoTime + TimeSpan.FromDays(1);

    private readonly string file = Path.Combine(folder.Path, "changes.jsonl");
    private readonly Lock gate = new();
    private readonly HashSet<string> undoing = [];
    private Dictionary<string, Change>? loaded;
    private int lines;
    private DateTime newest;

    /// <summary>what each person was given listens here</summary>
    public event Action<Change>? Added;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Change Add(Change change)
    {
        lock (gate)
        {
            var changes = Load();

            // two in the same tick would end up in any order
            newest = Now > newest ? Now : newest.AddTicks(1);
            change.Id = Ids.New();
            change.At = newest;
            changes[change.Id] = change;
            if (!Prune(changes))
            {
                Append(change);
            }
        }

        Announce(change);
        return change;
    }

    private void Announce(Change change)
    {
        try
        {
            Added?.Invoke(change);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            log.LogWarning("A listener to the change journal failed: {Message}", e.Message);
        }
    }

    public Change? Find(string id)
    {
        lock (gate)
        {
            return LoadFresh().GetValueOrDefault(id);
        }
    }

    /// <summary>one object's changes, newest first, also from before it was moved or renamed</summary>
    public IReadOnlyList<Change> For(string? dn, string? guid)
    {
        lock (gate)
        {
            var changes = LoadFresh().Values;
            var guids = changes
                .Where(change => HasDn(change, dn))
                .Select(change => change.Object.Guid)
                .Append(guid)
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return
            [
                .. changes
                    .Where(change => HasDn(change, dn) || (change.Object.Guid is { } own && guids.Contains(own)))
                    .OrderByDescending(change => change.At),
            ];
        }
    }

    private static bool HasDn(Change change, string? dn) =>
        dn is not null && change.Object.Dn.Equals(dn, StringComparison.OrdinalIgnoreCase);

    /// <summary>false when somebody else is undoing it right now</summary>
    public bool Claim(string id)
    {
        lock (gate)
        {
            return undoing.Add(id);
        }
    }

    public void Release(string id)
    {
        lock (gate)
        {
            undoing.Remove(id);
        }
    }

    public void SetUndone(string id, string by, string? undoId)
    {
        lock (gate)
        {
            if (Load().GetValueOrDefault(id) is not { } change)
            {
                return;
            }

            change.UndoneBy = by;
            change.UndoneAt = Now;
            change.UndoneIn = undoId;
            Append(change);
        }
    }

    /// <summary>why nobody can undo it, null when somebody could</summary>
    public string? Blocked(Change change)
    {
        if (change.UndoneAt is not null)
        {
            var who = change.UndoneBy is null ? "someone" : PersonName.Shown(change.UndoneBy);
            return $"This change was already undone by {who}.";
        }

        if (change.Why is not null)
        {
            return change.Why;
        }

        return Now - change.At > UndoTime
            ? "This change is more than 30 days old. Changes can be undone for 30 days."
            : null;
    }

    // their OUs only get checked when they really try
    private string? WhyNot(HttpContext context, Change change)
    {
        if (change.UndoneAt is not null)
        {
            return null;
        }

        if (Blocked(change) is { } reason)
        {
            return reason;
        }

        return Access.Can(context, change.Permission)
            ? null
            : $"Undoing this change requires the {Permissions.NameOf(change.Permission)} permission.";
    }

    public ChangeBrief Brief(HttpContext context, Change change)
    {
        var whyNot = WhyNot(context, change);
        var canUndo = change.UndoneAt is null && whyNot is null;
        return new ChangeBrief(
            change.Id,
            change.Object.Name,
            change.Object.Kind,
            canUndo,
            whyNot,
            ToUndone(change),
            change.Permission);
    }

    /// <summary>the changes behind a page of the activity log</summary>
    public IReadOnlyDictionary<string, ChangeBrief> Briefs(HttpContext context, IEnumerable<ActivityEntry> entries)
    {
        var ids = entries.Select(entry => entry.Change).OfType<string>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<string, ChangeBrief>();
        }

        lock (gate)
        {
            return ids
                .Select(LoadFresh().GetValueOrDefault)
                .OfType<Change>()
                .ToDictionary(change => change.Id, change => Brief(context, change));
        }
    }

    public ChangeView View(HttpContext context, Change change)
    {
        var brief = Brief(context, change);
        return new ChangeView(
            change.Id,
            change.At,
            change.By,
            change.From,
            change.Permission,
            Permissions.NameOf(change.Permission),
            change.Confirm,
            change.Object,
            change.Title,
            [.. change.Steps.Select(step => new StepView(step.Label, step.Before, step.After))],
            brief.Undo,
            brief.Why,
            brief.Undone,
            change.Of);
    }

    private static ChangeUndone? ToUndone(Change change) =>
        change.UndoneAt is { } at ? new ChangeUndone(change.UndoneBy ?? "", at, change.UndoneIn) : null;

    private Dictionary<string, Change> LoadFresh()
    {
        var changes = Load();
        Prune(changes);
        return changes;
    }

    private Dictionary<string, Change> Load()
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
                foreach (var line in File.ReadLines(file))
                {
                    lines++;
                    if (ReadLine(line) is { } change)
                    {
                        loaded[change.Id] = change;
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The change journal could not be read");
        }

        newest = loaded.Values.Select(change => change.At).DefaultIfEmpty().Max();
        return loaded;
    }

    // a crash can leave half a line
    private static Change? ReadLine(string line)
    {
        try
        {
            return line.Length > 0 && JsonSerializer.Deserialize<Change>(line, JsonStyle.Compact) is { Id.Length: > 0 } change
                ? change
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // true when it wrote the whole file again
    private bool Prune(Dictionary<string, Change> changes)
    {
        var oldest = Now - KeptTime;
        var old = changes.Values.Where(change => change.At < oldest).Select(change => change.Id).ToList();
        old.ForEach(id => changes.Remove(id));
        if (old.Count == 0 && lines <= (2 * changes.Count) + SpareLines)
        {
            return false;
        }

        Try(() =>
        {
            var temp = file + ".tmp";
            File.WriteAllLines(temp, changes.Values.OrderBy(change => change.At).Select(ToLine));
            File.Move(temp, file, overwrite: true);
            lines = changes.Count;
        });
        return true;
    }

    private void Append(Change change) => Try(() =>
    {
        File.AppendAllText(file, ToLine(change) + "\n");
        lines++;
    });

    private void Try(Action write)
    {
        try
        {
            write();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(e, "The change journal could not be written");
        }
    }

    private static string ToLine(Change change) => JsonSerializer.Serialize(change, JsonStyle.Compact);
}
