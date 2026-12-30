using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeRemoteFiles : IRemoteFiles
{
    public Dictionary<string, RemoteFileEnd> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string Path, string User, string Password)> Asked { get; } = [];
    public bool Denied { get; set; }
    public bool Unreachable { get; set; }

    public Task<RemoteFileEnd?> ReadEnd(string path, int most, string username, string password, CancellationToken stop)
    {
        Asked.Add((path, username, password));
        if (Denied)
        {
            throw new UnauthorizedAccessException();
        }

        return Unreachable
            ? throw new IOException("The network path was not found.")
            : Task.FromResult(Files.GetValueOrDefault(path));
    }
}
