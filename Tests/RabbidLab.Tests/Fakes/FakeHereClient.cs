using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeHereClient : IHereClient
{
    public List<(string Server, string? Fingerprint)> Asked { get; } = [];

    public Task<int?> Install(string server, string? fingerprint, CancellationToken stop)
    {
        lock (Asked)
        {
            Asked.Add((server, fingerprint));
        }

        return Task.FromResult<int?>(0);
    }
}
