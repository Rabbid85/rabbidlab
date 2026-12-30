namespace RabbidLab.Tests;

/// <summary>tests with a folder of their own, gone when they are over</summary>
public abstract class FolderTests : IDisposable
{
    protected string Data { get; } = Directory.CreateTempSubdirectory("rabbidlab-tests-").FullName;

    public virtual void Dispose()
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                Directory.Delete(Data, recursive: true);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a log or a script may hold on to a file for a moment
                if (tries == 40)
                {
                    return;
                }

                Thread.Sleep(25);
            }
        }
    }
}
