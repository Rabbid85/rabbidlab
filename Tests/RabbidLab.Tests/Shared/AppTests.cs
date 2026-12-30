namespace RabbidLab.Tests;

/// <summary>tests that start Rabbid Lab on a folder of their own</summary>
public abstract class AppTests : FolderTests
{
    private readonly Stack<IDisposable> owned = [];

    protected AppTests() => App = new TestApp(Data);

    protected TestApp App { get; private set; }

    public override void Dispose()
    {
        foreach (var made in owned)
        {
            made.Dispose();
        }

        App.Dispose();
        base.Dispose();
    }

    /// <summary>something a test made on top of the app, it goes before the app does</summary>
    protected T Own<T>(T made)
        where T : IDisposable
    {
        owned.Push(made);
        return made;
    }

    /// <summary>stop it and start it again on the same folder</summary>
    protected void Restart()
    {
        App.Dispose();
        App = new TestApp(Data);
    }
}
