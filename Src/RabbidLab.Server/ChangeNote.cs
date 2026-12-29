namespace RabbidLab.Server;

/// <summary>collects what one request changes in AD, until the activity log writes its line</summary>
public sealed class ChangeNote(ChangeJournal journal, string permission, bool confirm)
{
    private static readonly AsyncLocal<ChangeNote?> Note = new();

    private readonly List<ChangeStep> steps = [];
    private ChangedObject? target;
    private string? whyNot;
    private string? undoneChange;

    public static ChangeNote? Current => Note.Value;

    /// <summary>null until the log line is written</summary>
    public Change? Kept { get; private set; }

    /// <summary>counts for the rest of this request</summary>
    public static void Set(ChangeNote? note) => Note.Value = note;

    /// <summary>only the first one counts</summary>
    public void On(ChangedObject changed) => target ??= changed;

    /// <summary>it got moved or renamed along the way</summary>
    public void At(string dn, string? name = null)
    {
        if (target is not null)
        {
            target = target with { Dn = dn, Name = name ?? target.Name };
        }
    }

    public void Step(ChangeStep step) => steps.Add(step);

    /// <summary>first reason wins</summary>
    public void Cannot(string reason) => whyNot ??= reason;

    /// <summary>this request undoes that change, and there's no undoing an undo</summary>
    public void Undoing(Change change)
    {
        undoneChange = change.Id;
        Cannot("This entry records an undo. To reverse it, make the change again.");
    }

    /// <summary>saves it under the log line's title, null when there's nothing to save</summary>
    public Change? Keep(string by, string? from, string title)
    {
        var isEmpty = target is null || (steps.Count == 0 && whyNot is null);
        if (Kept is not null || isEmpty)
        {
            return null;
        }

        var isStuck = steps.Exists(step => step.Undo is null);
        Kept = journal.Add(new Change
        {
            By = by,
            From = from,
            Permission = permission,
            Confirm = confirm,
            Object = target!,
            Title = title,
            Steps = [.. steps],
            Why = whyNot ?? (isStuck ? "This change cannot be undone." : null),
            Of = undoneChange,
        });
        return Kept;
    }
}
