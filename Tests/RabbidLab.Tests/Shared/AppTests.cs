namespace RabbidLab.Tests;

/// <summary>tests that start Rabbid Lab on a folder of their own</summary>
public abstract class AppTests : FolderTests
{
    protected AppTests() => App = new TestApp(Data);

    protected TestApp App { get; private set; }

    public override void Dispose()
    {
        App.Dispose();
        base.Dispose();
    }

    /// <summary>stop it and start it again on the same folder</summary>
    protected void Restart()
    {
        App.Dispose();
        App = new TestApp(Data);
    }
}
