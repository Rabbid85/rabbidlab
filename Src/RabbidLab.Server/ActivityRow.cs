using System.Text.Json.Serialization;

namespace RabbidLab.Server;

/// <summary>a line of the Activity page that is no job, those are a QueueRow</summary>
public sealed record ActivityRow
{
    public required string Id { get; init; }
    public required DateTime At { get; init; }

    /// <summary>done, undone, warning, failed, down, up, offline or online</summary>
    public required string State { get; init; }

    public required string Name { get; init; }
    public required string Category { get; init; }
    public required string Type { get; init; }
    public required string By { get; init; }

    // left out when empty, there can be thousands of these
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Target { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Detail { get; init; }

    /// <summary>the address it came from</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? From { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChangeBrief? Change { get; init; }
}

/// <summary>Finished and Rows are null when nothing changed since the stamp they have. Older is how many didn't fit</summary>
public sealed record ActivityAnswer(
    string Stamp,
    IReadOnlyList<QueueRow> Open,
    IReadOnlyList<QueueRow>? Finished,
    IReadOnlyList<ActivityRow>? Rows,
    int Older);
