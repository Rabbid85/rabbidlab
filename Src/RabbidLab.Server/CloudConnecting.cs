namespace RabbidLab.Server;

/// <summary>a connect under way and how far it got</summary>
public sealed class CloudConnecting
{
    private readonly List<string> done = [];

    /// <summary>Microsoft's sign-in page, empty for an app made by hand because nobody signs in here</summary>
    public string Url { get; init; } = "";
    public DateTime Expires { get; init; }
    public string By { get; init; } = "";
    public bool Manual { get; init; }

    /// <summary>how many steps there are, for "Step 2 of 5"</summary>
    public int Of { get; init; }
    public string Step { get; private set; } = "Waiting for you to sign in at Microsoft";

    /// <summary>counts from 1, 0 is still waiting for the sign-in</summary>
    public int At { get; private set; }
    public string? Problem { get; private set; }
    public bool Finished { get; private set; }
    internal CancellationTokenSource Stop { get; } = new();

    public IReadOnlyList<string> Done()
    {
        lock (done)
        {
            return [.. done];
        }
    }

    internal void Start(string step)
    {
        Step = step;
        At++;
    }

    internal void Finish(string what)
    {
        lock (done)
        {
            done.Add(what);
        }
    }

    internal void Succeed()
    {
        Step = "Connected";
        Finished = true;
    }

    internal void Fail(string problem)
    {
        Problem = problem;
        Finished = true;
    }
}
