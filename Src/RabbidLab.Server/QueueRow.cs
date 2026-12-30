namespace RabbidLab.Server;

/// <summary>a line of the Queue</summary>
public sealed record QueueRow
{
    /// <summary>where it's from and its id there, like run:12ab</summary>
    public required string Id { get; init; }

    public required string State { get; init; }
    public required string Name { get; init; }

    /// <summary>what its first step does, picks the icon</summary>
    public required string Kind { get; init; }

    public required string On { get; init; }
    public required string By { get; init; }

    /// <summary>when it started, ended or is due</summary>
    public required DateTime At { get; init; }

    public DateTime? Started { get; init; }
    public string Detail { get; init; } = "";

    /// <summary>how many runs of that day share this line</summary>
    public int Times { get; init; } = 1;

    /// <summary>true when it's about a person, User is their logon name if they have one</summary>
    public bool Person { get; init; }

    public string? User { get; init; }
    public string? Job { get; init; }
    public string? Workflow { get; init; }

    public List<QueueError> Errors { get; init; } = [];
    public int MoreErrors { get; init; }

    public object? Schedule { get; init; }

    /// <summary>how many computers it wipes when it runs</summary>
    public int Erases { get; init; }

    /// <summary>when it gets another try by itself</summary>
    public DateTime? Again { get; init; }

    /// <summary>the buttons this person gets</summary>
    public List<string> Can { get; init; } = [];
}

/// <summary>Name is the computer, or null when it's about the whole job</summary>
public sealed record QueueError(string? Name, string Text);

/// <summary>a running job on Overview, in computers</summary>
public sealed record QueueNow
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int Done { get; init; }
    public int Running { get; init; }
    public int Queued { get; init; }
    public int Failed { get; init; }
}

/// <summary>what an open job does, so Overview's buttons know it's already on the way</summary>
public sealed record QueueWork
{
    public required string Kind { get; init; }

    /// <summary>the script, when it's one</summary>
    public string? Pick { get; init; }

    public int Done { get; init; }
    public int Of { get; init; }
    public bool Running { get; init; }

    /// <summary>the computers that aren't done yet</summary>
    public required List<string> Left { get; init; }
}
