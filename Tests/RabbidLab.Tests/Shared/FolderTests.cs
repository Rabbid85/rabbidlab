using System.Text.Json;
using System.Text.Json.Nodes;

namespace RabbidLab.Tests;

/// <summary>tests with a folder of their own, gone when they are over</summary>
public abstract class FolderTests : IDisposable
{
    protected string Data { get; } = Directory.CreateTempSubdirectory("rabbidlab-tests-").FullName;

    protected string At(params string[] parts) => Path.Combine([Data, .. parts]);

    /// <summary>what a file in the folder says</summary>
    protected JsonNode Saved(string file) => JsonNode.Parse(File.ReadAllText(At(file)))!;

    /// <summary>makes a saved file what an older version wrote</summary>
    protected void Rewrite(string file, Action<JsonNode> change)
    {
        var saved = Saved(file);
        change(saved);
        File.WriteAllText(At(file), saved.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Delete(At(file + ".bak"));
    }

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
