namespace RabbidLab.Server;

/// <summary>how far one DC or Microsoft 365 is, S is wait, run, ok, bad or idle and F goes from 0 to 1</summary>
internal sealed record SyncPart(string S, double F, string Label, string? Error = null, string? Advice = null)
{
    public static readonly SyncPart Waiting = new("wait", 0, "Waiting");

    public static SyncPart Bad(string label, string? error, string? advice) => new("bad", 0, label, error, advice);

    public bool IsBad => S == "bad";
    public bool IsOpen => S is "wait" or "run";
}

/// <summary>a sync that's going, or the last one</summary>
internal sealed class SyncRun(string what, bool full, string by)
{
    /// <summary>Microsoft 365's name among the parts</summary>
    public const string M365 = "M365";

    private readonly Lock gate = new();
    private readonly Dictionary<string, SyncPart> parts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> problems = [];

    public string What { get; } = what;
    public bool Full { get; } = full;
    public string By { get; } = by;
    public DateTime Started { get; } = DateTime.UtcNow;
    public DateTime? Finished { get; private set; }

    /// <summary>what stopped the whole thing</summary>
    public string? Problem { get; private set; }

    /// <summary>changes that got to a DC, 0 means there was nothing to do</summary>
    public int Copied { get; private set; }

    /// <summary>Sync all in a domain without Entra Connect</summary>
    public bool HasNoEntra { get; private set; }

    public bool SyncsDcs => What != "m365";
    public bool SyncsM365 => What != "dcs";

    public IReadOnlyList<string> Problems
    {
        get
        {
            lock (gate)
            {
                return [.. problems.Distinct()];
            }
        }
    }

    public void Add(string name)
    {
        lock (gate)
        {
            parts.TryAdd(name, SyncPart.Waiting);
        }
    }

    public SyncPart? Part(string name)
    {
        lock (gate)
        {
            return parts.GetValueOrDefault(name);
        }
    }

    public bool IsBad(string name) => Part(name)?.IsBad == true;

    public void Move(string name, double progress, string label) =>
        Change(name, part => part with { S = "run", F = Math.Clamp(progress, 0, 1), Label = label });

    public void Succeed(string name, string label) => Change(name, part => part with { S = "ok", F = 1, Label = label });

    /// <summary>keeps what went wrong, and carries on</summary>
    public void Note(string name, string error, string? advice) =>
        Change(name, part => part with { Error = part.Error ?? error, Advice = part.Advice ?? advice });

    public void Fail(string name, string label, string? error = null, string? advice = null) =>
        Change(name, part => part with { S = "bad", Label = label, Error = part.Error ?? error, Advice = part.Advice ?? advice });

    public void AddProblem(string problem)
    {
        lock (gate)
        {
            problems.Add(problem);
        }
    }

    public void AddCopied(int count) => Copied += count;

    /// <summary>nothing to sync with, that's no failure</summary>
    public void SkipM365()
    {
        HasNoEntra = true;
        lock (gate)
        {
            parts.Remove(M365);
        }
    }

    /// <summary>what was still going says so, or it would look busy forever</summary>
    public void Stop(string problem)
    {
        Problem = problem;
        lock (gate)
        {
            problems.Add(problem);
            foreach (var (name, _) in parts.Where(part => part.Value.IsOpen).ToList())
            {
                parts[name] = SyncPart.Bad("Stopped", problem, null);
            }
        }
    }

    public void Finish() => Finished = DateTime.UtcNow;

    // a part that failed stays failed
    private void Change(string name, Func<SyncPart, SyncPart> change)
    {
        lock (gate)
        {
            if (parts.GetValueOrDefault(name) is { IsBad: false } part)
            {
                parts[name] = change(part);
            }
        }
    }
}
