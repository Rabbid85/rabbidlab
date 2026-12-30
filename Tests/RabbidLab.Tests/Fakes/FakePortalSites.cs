using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakePortalSites : IPortalSites
{
    private int asked;

    public List<PortalSite> Catalogue { get; } = [];

    public Dictionary<string, string?> Gives { get; } = [];

    public int Asked => asked;

    public IReadOnlyList<PortalSite> Sites() => [.. Catalogue];

    public Task<string?> Icon(string url, CancellationToken stop)
    {
        Interlocked.Increment(ref asked);
        return Task.FromResult(Gives.GetValueOrDefault(url));
    }
}
