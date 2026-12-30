using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeSysvol : ISysvol
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Task<byte[]> Read(string path, string username, string password, CancellationToken stop) =>
        Files.TryGetValue(path, out var data) ? Task.FromResult(data) : Task.FromException<byte[]>(new ToolProblem($"No file at {path}"));

    public Task Write(string path, byte[] data, string username, string password, CancellationToken stop)
    {
        Files[path] = data;
        return Task.CompletedTask;
    }
}
