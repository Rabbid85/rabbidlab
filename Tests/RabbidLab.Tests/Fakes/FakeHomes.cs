using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeHomes : IHomeFolders
{
    public List<(string From, string Into)> Moved { get; } = [];
    public List<string> Deleted { get; } = [];
    public bool Slow { get; set; }

    public Task<string> Create(string path, string sid, CancellationToken stop) => Task.FromResult(path);

    public Task<string> Move(string path, string intoFolder, CancellationToken stop)
    {
        if (Slow)
        {
            throw new TaskCanceledException();
        }

        Moved.Add((path, intoFolder));
        return Task.FromResult($@"{intoFolder}\{path.Split('\\')[^1]}");
    }

    public Task Delete(string path, CancellationToken stop)
    {
        Deleted.Add(path);
        return Task.CompletedTask;
    }
}
