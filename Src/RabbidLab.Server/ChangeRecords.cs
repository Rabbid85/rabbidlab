namespace RabbidLab.Server;

/// <summary>what a change was made to, Kind is user, group, computer, ou, domain or other</summary>
public sealed record ChangedObject(string Dn, string? Guid, string Name, string Kind);

/// <summary>how to put one step back. Kind is set, bit, mustchange, cannotchange, groups, members, place or restore</summary>
public sealed record StepUndo(
    string Kind,
    string? Attribute = null,
    List<string>? Was = null,
    List<string>? Now = null,
    int Bit = 0,
    bool On = false,
    List<string>? Add = null,
    List<string>? Remove = null,
    string? Rdn = null,
    string? Parent = null);

/// <summary>one part of a change, no Undo means it can't be put back</summary>
public sealed record ChangeStep(
    string Label,
    List<string> Before,
    List<string> After,
    StepUndo? Undo = null);

/// <summary>one change we made in AD, a line in changes.jsonl</summary>
public sealed class Change
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public string By { get; set; } = "";
    public string? From { get; set; }
    public string Permission { get; set; } = "";

    /// <summary>making it asked for their password, so undoing it does too</summary>
    public bool Confirm { get; set; }

    public ChangedObject Object { get; set; } = new("", null, "", "other");
    public string Title { get; set; } = "";
    public List<ChangeStep> Steps { get; set; } = [];

    /// <summary>why it can't be undone, null when it can</summary>
    public string? Why { get; set; }

    /// <summary>for an undo, the change it put back</summary>
    public string? Of { get; set; }

    public string? UndoneBy { get; set; }
    public DateTime? UndoneAt { get; set; }

    /// <summary>the change the undo made</summary>
    public string? UndoneIn { get; set; }
}

public sealed record ChangeUndone(string By, DateTime At, string? Change);

/// <summary>for a list. Name and Kind are what it was made to, Undo is whether the person asking can undo it, Why is why not</summary>
public sealed record ChangeBrief(
    string Id,
    string Name,
    string Kind,
    bool Undo,
    string? Why,
    ChangeUndone? Undone,
    string Permission);

public sealed record StepView(string Label, IReadOnlyList<string> Before, IReadOnlyList<string> After);

/// <summary>for the side panel and the History tab</summary>
public sealed record ChangeView(
    string Id,
    DateTime At,
    string By,
    string? From,
    string Permission,
    string PermissionName,
    bool Confirm,
    ChangedObject Object,
    string Title,
    IReadOnlyList<StepView> Steps,
    bool Undo,
    string? Why,
    ChangeUndone? Undone,
    string? Of);

public sealed record UndoForm(List<string>? Ids);
