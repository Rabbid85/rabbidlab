using RabbidLab.Server;

namespace RabbidLab.Tests;

public sealed class FakeDcProbe : IDcProbe
{
    public Dictionary<string, Dictionary<string, DcValue>> Said { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Fails { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Asked { get; } = [];

    public Task<Dictionary<string, DcValue>> Read(SyncDc dc, AuditLogin login, CancellationToken stop)
    {
        lock (Asked)
        {
            Asked.Add(dc.Name);
        }

        if (Fails.Contains(dc.Name))
        {
            throw new IOException("The network path was not found.");
        }

        return Task.FromResult(new Dictionary<string, DcValue>(Said.GetValueOrDefault(dc.Name) ?? []));
    }
}
